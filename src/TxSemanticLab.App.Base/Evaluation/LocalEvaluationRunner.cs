using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Evaluation;

public sealed class LocalEvaluationRunner(QueryOrchestrator queries, IDocumentSearchService search,
    EvidenceExplorerService explorer, IDocumentRegistry documents, DocumentSearchIndex indexes, RdfApprovalWorkflow workflow)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public async Task<EvaluationReport> RunAsync(string suitePath, string outputDirectory, QueryScope scope,
        EvaluationConfiguration[] configurations, int repetitions = 1, Action<string>? progress = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var output = Path.GetFullPath(outputDirectory);
        if (output.StartsWith(@"\\", StringComparison.Ordinal) || !output.Split(Path.DirectorySeparatorChar).Contains("Data", StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Evaluation output must be in a local ignored Data directory.");
        if (Directory.Exists(output)) throw new IOException("Use a new output directory to preserve prior runs.");
        if (configurations.Length == 0 || configurations.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != configurations.Length ||
            configurations.Any(c => string.IsNullOrWhiteSpace(c.Id)) || repetitions is < 1 or > 10) throw new ArgumentException("Invalid evaluation matrix.");
        var suiteBytes = await File.ReadAllBytesAsync(suitePath, token);
        var suite = JsonSerializer.Deserialize<EvaluationSuite>(suiteBytes, Json) ?? throw new ArgumentException("Missing suite.");
        EvaluationScoring.Validate(suite);
        var snapshot = await documents.LoadCurrentAsync(scope.DocumentId, token) ?? throw new ArgumentException("Register the local PDF first.");
        if (!string.Equals(suite.FileSha256, snapshot.FileSha256, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Evaluation PDF hash differs from reviewed source.");
        var index = await indexes.GetInfoAsync(token);
        if (!index.Documents.Any(d => d.DocumentId == snapshot.DocumentId && d.SnapshotId == snapshot.SnapshotId && d.FileSha256 == snapshot.FileSha256))
            throw new ArgumentException("The shared index does not contain the pinned document snapshot.");
        var readScope=queries.ApprovedReadScope;
        var fingerprint=await readScope.FingerprintAsync(scope,token);
        var states=await readScope.StatesAsync(scope,token);
        var observations = new List<EvaluationObservation>();
        Directory.CreateDirectory(output);
        foreach (var configuration in configurations)
        for (var repeat = 1; repeat <= repetitions; repeat++)
        foreach (var c in suite.Cases)
        {
            token.ThrowIfCancellationRequested();
            var current = await documents.LoadCurrentAsync(scope.DocumentId, token);
            if (current?.SnapshotId != snapshot.SnapshotId || (await indexes.GetInfoAsync(token)).GenerationId != index.GenerationId ||
                await readScope.FingerprintAsync(scope,token) != fingerprint)
                throw new InvalidOperationException("Evaluation inputs changed; the checkpoint remains available.");
            var started = DateTimeOffset.UtcNow; var sw = Stopwatch.StartNew();
            QueryExecution? result = null; string? error = null; var searchTime = 0d; double? recall = null; string[] hits = [];
            try
            {
                // Fixed independent lexical query, not the LLM's generated terms. Both engines share the pinned generation.
                var searchWatch = Stopwatch.StartNew();
                var retrieved = (await search.SearchAsync(new(c.SearchQuery, configuration.Options), token)).Take(5).ToArray();
                searchTime = searchWatch.Elapsed.TotalMilliseconds;
                hits = retrieved.Select(e => e.Source.ProvisionId).Distinct().ToArray();
                if (c.RelevantArticles.Length > 0)
                    recall = (double)c.RelevantArticles.Distinct().Count(n => hits.Any(id => Regex.IsMatch(id, $@"(?:^|/)main/article/{n}(?:/|$)"))) / c.RelevantArticles.Distinct().Count();
                sw.Restart();
                result = await queries.ExecuteAsync(new(c.Question, configuration.Options), scope, token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { error = "QueryTimeout"; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { error = ex.GetType().Name; }
            var elapsed = sw.Elapsed.TotalMilliseconds;
            var validIds = new HashSet<string>(StringComparer.Ordinal);
            var sourceFailures = new Dictionary<string, string>(StringComparer.Ordinal);
            if (result is not null)
                foreach (var id in result.Integrated.Claims.Select(claim => claim.EvidenceId).Distinct())
                {
                    try { await explorer.InspectAsync(result, id, token); validIds.Add(id); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { sourceFailures[id] = ex.GetType().Name; }
                }
            var answers = result is null ? Enum.GetValues<AnswerKind>().Select(k => new QueryAnswer(k, EvidenceStatus.Error, "Evaluation execution failed", [], [], [])).ToArray()
                : new[] { result.Pdf, result.Rdf, result.DocumentIntegrated ?? result.Integrated };
            if ((await documents.LoadCurrentAsync(scope.DocumentId, token))?.SnapshotId != snapshot.SnapshotId ||
                (await indexes.GetInfoAsync(token)).GenerationId != index.GenerationId ||
                await readScope.FingerprintAsync(scope,token) != fingerprint)
                throw new InvalidOperationException("Evaluation inputs changed during the query; prior observations remain checkpointed.");
            observations.Add(new(c.Id, configuration.Id, repeat, started, elapsed, searchTime, recall, hits,
                answers.Select(a => EvaluationScoring.Measure(c, a, validIds)).ToArray(), result, error)
                { SourceValidationFailures = sourceFailures });
            await Save(); // checkpoint every observation; no private text in console progress
            progress?.Invoke($"{configuration.Id}/{c.Id}/{repeat}: saved");
        }
        return Build();

        EvaluationReport Build() => new(1, DateTimeOffset.UtcNow, DocumentHash.Bytes(suiteBytes), suite, configurations,
            snapshot.DocumentId, snapshot.SnapshotId, snapshot.FileSha256, index.GenerationId, index.CorpusFingerprint, fingerprint,
            "Only currently approved workflow facts; pending candidates excluded; no automatic approval by evaluation.",
            System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription + " / " + System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            repetitions, "Serial fixed-order runs; every inference includes backend model load; no warmup excluded. Per-card results share whole three-answer wall time, not independent PdfOnly/RdfOnly latency. Fixed-query search timed separately. p95=nearest rank. Single repeats are descriptive, not a performance claim.",
            observations.ToArray(), EvaluationScoring.Summarize(observations))
            {ApprovedSources=states.Select(s=>new ApprovedDatasetBinding(s.DatasetId,s.GenerationId,s.Candidates.Count(c=>c.Status==RuleReviewStatus.Approved))).ToArray(), FederatedApprovedRead=readScope.IsGroup(scope)};
        async Task Save()
        {
            var json = JsonSerializer.Serialize(Build(), Json);
            var temporary = Path.Combine(output, "results.tmp");
            await File.WriteAllTextAsync(temporary, json, new UTF8Encoding(false), token);
            File.Move(temporary, Path.Combine(output, "results.json"), true);
            var csv = new StringBuilder("configuration,kind,runs,errors,confirmedFactCorrect,confirmedFactTotal,citationValid,citationTotal,answers,meanWholeQueryMs,p95WholeQueryMs,articleRecallAt5\n");
            foreach (var s in EvaluationScoring.Summarize(observations))
                csv.AppendLine(FormattableString.Invariant($"\"{s.ConfigurationId.Replace("\"", "\"\"")}\",{s.Kind},{s.Runs},{s.Errors},{s.ConfirmedFactAccuracy.Numerator},{s.ConfirmedFactAccuracy.Denominator},{s.CitationIntegrity.Numerator},{s.CitationIntegrity.Denominator},{s.AnswerRate.Numerator},{s.MeanMilliseconds},{s.P95Milliseconds},{s.MeanArticleRecallAt5}"));
            await File.WriteAllTextAsync(Path.Combine(output, "summary.csv"), csv.ToString(), new UTF8Encoding(false), token);
        }
    }
}

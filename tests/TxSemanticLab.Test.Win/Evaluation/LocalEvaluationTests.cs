using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using TxSemanticLab.Test.Win.Knowledge;

namespace TxSemanticLab.Test.Win.Evaluation;

[TestClass]
[TestCategory("LocalEvaluation")]
[TestCategory("LocalPdf")]
[TestCategory("LocalLlm")]
[DoNotParallelize]
public sealed class LocalEvaluationTests
{
    [TestMethod]
    public async Task Q01ToQ15_RealLocalModelsAndSameChunkIndexes_SaveSourceAuditAndComparison()
    {
        var suitePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_EVALUATION_SUITE");
        if (string.IsNullOrWhiteSpace(suitePath)) Assert.Inconclusive("Opt-in local Q01-Q15 suite is required; this is a potentially long run.");
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var models = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        Assert.IsFalse(string.IsNullOrWhiteSpace(pdf)); Assert.IsFalse(string.IsNullOrWhiteSpace(models));
        var root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(suitePath))!, "run-" + Guid.NewGuid().ToString("N"));
        using var services = ApplicationServices.CreateDefault(Path.Combine(root, "Config", "settings.json"), Path.Combine(root, "Data", "Documents"),
            Path.Combine(root, "Data", "Index"), Path.Combine(root, "Data", "RDF"), models);
        var snapshot = (await services.Documents!.RegisterAsync(new("stage11-local-document", "Rev.7", pdf!, 10))).Snapshot;
        await services.SearchIndexes!.RebuildAsync([snapshot]);
        const string dataset = "stage11-pending-human-review";
        // Source-binding candidates only. Evaluation never impersonates a person or approves private regulation facts.
        var candidates = new CandidateJson(1, new[] { 45, 50, 58 }.Select(n => RdfWorkflowTests.Draft(snapshot, "pending-" + n, n,
            "Pending human review; no entitlement facts approved by evaluation")).ToArray());
        var candidatePath = Path.Combine(root, "Data", "pending-candidates.json");
        await File.WriteAllTextAsync(candidatePath, JsonSerializer.Serialize(candidates));
        var state = await services.RdfWorkflow!.ImportCandidatesAsync(dataset, candidatePath, "evaluation-candidate-preparation", "Pending human review only");
        Assert.IsTrue(state.Candidates.All(c => c.Status == RuleReviewStatus.Pending));

        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        var suite = JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(suitePath), json)!;
        var audit = suite.Cases.Select(c =>
        {
            var chunks = snapshot.Chunks.Where(p => p.Kind == DocumentChunkKind.Article && p.ProvisionId.Contains("/main/article/", StringComparison.Ordinal) && c.RelevantArticles.Contains(p.ArticleNo ?? -1)).ToArray();
            var extracted = string.Join("\n", chunks.Select(p => p.Content));
            string Normalize(string s) => Regex.Replace(s, @"\s+", "");
            return new { c.Id, c.ReviewStatus, c.PhysicalPages, ProductionPages = chunks.SelectMany(p => Enumerable.Range(p.PageStart, p.PageEnd - p.PageStart + 1)).Distinct().Order().ToArray(),
                IndependentSourceText = c.IndependentSourceText, ProductionText = extracted,
                ExtractionExactAfterWhitespace = Normalize(extracted) == Normalize(c.IndependentSourceText),
                HumanSemanticConfirmation = false };
        }).ToArray();
        await File.WriteAllTextAsync(Path.Combine(root, "Data", "source-audit.json"), JsonSerializer.Serialize(audit, json));
        Assert.IsTrue(audit.All(a => a.PhysicalPages.SequenceEqual(a.ProductionPages)), "Independent physical-page locations must match before evaluation.");
        var configs = new List<EvaluationConfiguration>();
        foreach (var model in Enum.GetValues<LlmModel>())
        foreach (var engine in Enum.GetValues<SearchEngine>())
        {
            if (Environment.GetEnvironmentVariable("TXSEMANTICLAB_EVALUATION_COMPACT") == "1" && model == LlmModel.Phi4Mini && engine == SearchEngine.Lucene) continue;
            configs.Add(new($"{model}-Cpu-{engine}", new(model, DevicePolicy.Cpu, engine)));
        }
        if (Environment.GetEnvironmentVariable("TXSEMANTICLAB_REQUIRE_CUDA") == "1")
            configs.Add(new("Qwen3-GpuPreferred-SQLite", new(LlmModel.Qwen3, DevicePolicy.GpuPreferred, SearchEngine.SQLite)));
        var runner = new LocalEvaluationRunner(services.Queries!, services.DocumentSearch!, services.Explorer!, services.Documents,
            services.SearchIndexes, services.RdfWorkflow);
        var report = await runner.RunAsync(suitePath, Path.Combine(root, "Data", "Results"), new(dataset, snapshot.DocumentId), configs.ToArray(),
            progress: text => File.AppendAllText(Path.Combine(root, "Data", "progress.log"), DateTimeOffset.UtcNow.ToString("O") + " " + text + "\n"));
        Assert.HasCount(configs.Count * 15, report.Observations);
        Assert.IsTrue(report.Observations.All(o => o.Execution is not null || o.ErrorCode is not null), "Actual query exceptions must be recorded in results.json.");
        Assert.IsTrue(report.Summaries.All(s => s.ConfirmedFactAccuracy.Denominator == suite.Cases.Count(c => c.ReviewStatus == ExpectedReviewStatus.Confirmed && c.AccuracyEligible)), "Only eligible reviewed cases belong in the accuracy denominator.");
        Assert.IsTrue((await services.RdfWorkflow.GetStateAsync(dataset)).Candidates.All(c => c.Status == RuleReviewStatus.Pending));
        Assert.IsTrue(report.Observations.Where(o => o.Execution is not null).SelectMany(o => o.Execution!.GenerationSteps).Any(s => s.Execution is not null));
        Assert.AreEqual(snapshot.FileSha256, await DocumentHash.FileAsync(pdf!));
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(suitePath)!, "latest-run.json"), JsonSerializer.Serialize(new
        { Directory = root, Observations = report.Observations.Length, OriginalPdfUnchanged = true,
            PendingExpectedAnswers = suite.Cases.Count(c => c.ReviewStatus == ExpectedReviewStatus.PendingHumanReview),
            AccuracyEligible = suite.Cases.Count(c => c.ReviewStatus == ExpectedReviewStatus.Confirmed && c.AccuracyEligible), PrivateDataLocalOnly = true }, json));
    }
}

using System.Text;
using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using VDS.RDF.Writing;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed partial class RdfApprovalWorkflow
{
    // A bounded, process-local validation proof, never a shared mutable snapshot or graph.
    // All four commit files are read and hashed on every access; source reconciliation still runs.
    private sealed record VerifiedCommit(string DatasetId, string GenerationId, string ManifestHash, string StateHash, string OntologyHash, string FactsHash);
    private VerifiedCommit? verifiedCommit;

    private string DatasetDirectory(string datasetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetId);
        return Path.Combine(root, DocumentHash.Bytes(Encoding.UTF8.GetBytes(datasetId)));
    }
    private static FileStream Lock(string directory)
    {
        try { return new FileStream(Path.Combine(directory, ".workflow.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new RdfDataException("WorkflowBusy", "다른 검토 또는 조회 갱신이 진행 중입니다.", ex); }
    }

    private static RdfWorkflowSnapshot Append(RdfWorkflowSnapshot state, RuleCandidate? before, RuleCandidate after,
        string action, string actor, string reason)
    {
        var entry = new RuleHistoryEvent(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, action, actor, reason,
            before, after, state.History.LastOrDefault()?.Hash, "");
        entry = entry with { Hash = Hash(entry) };
        return state with { Candidates = state.Candidates.Where(c => c.Draft.RuleId != after.Draft.RuleId).Append(after)
            .OrderBy(c => c.Draft.RuleId, StringComparer.Ordinal).ToArray(), History = state.History.Append(entry).ToArray() };
    }

    private RdfWorkflowSnapshot Read(string directory, string datasetId)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Approval.ReadAndValidate");
        var pointer = Path.Combine(directory, "current.json");
        if (!File.Exists(pointer))
        {
            Volatile.Write(ref verifiedCommit, null);
            return new RdfWorkflowSnapshot(1, datasetId, "", null, [], []);
        }
        try
        {
            string? id;
            using (var file = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                id = JsonSerializer.Deserialize<string>(file);
            if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("Invalid generation ID.");
            var version = Path.Combine(directory, "versions", id!);
            var manifestBytes = File.ReadAllBytes(Path.Combine(version, "manifest.json"));
            var manifest = JsonSerializer.Deserialize<WorkflowCommit>(manifestBytes, Json)!;
            var stateBytes = File.ReadAllBytes(Path.Combine(version, "state.json"));
            var ontologyBytes = File.ReadAllBytes(Path.Combine(version, "ontology.ttl"));
            var factsBytes = File.ReadAllBytes(Path.Combine(version, "approved.ttl"));
            var proof = new VerifiedCommit(datasetId, id!, DocumentHash.Bytes(manifestBytes), DocumentHash.Bytes(stateBytes), DocumentHash.Bytes(ontologyBytes), DocumentHash.Bytes(factsBytes));
            if (manifest.DatasetId != datasetId || manifest.GenerationId != id ||
                manifest.StateHash != proof.StateHash || manifest.OntologyHash != proof.OntologyHash ||
                manifest.FactsHash != proof.FactsHash) throw new InvalidDataException("Commit hash mismatch.");
            var state = JsonSerializer.Deserialize<RdfWorkflowSnapshot>(stateBytes, Json)!;
            if (state.SchemaVersion != 1 || state.DatasetId != datasetId || state.GenerationId != id)
                throw new InvalidDataException("State identity mismatch.");
            // Deserialize a fresh snapshot on every call: callers cannot mutate a cached object.
            if (proof == Volatile.Read(ref verifiedCommit))
            {
                using var reused = Query.QueryPerformanceTrace.Start("Approval.GraphValidationReuse");
                return state;
            }
            using var full = Query.QueryPerformanceTrace.Start("Approval.GraphValidationFull");
            var replay = new Dictionary<string, RuleCandidate>(StringComparer.Ordinal);
            string? previousHash = null;
            foreach (var entry in state.History)
            {
                replay.TryGetValue(entry.After.Draft.RuleId, out var previous);
                if (entry.PreviousHash != previousHash || entry.Hash != Hash(entry with { Hash = "" }) ||
                    Hash(previous) != Hash(entry.Before) || entry.After.Version != (previous?.Version ?? 0) + 1)
                    throw new InvalidDataException("Review history mismatch.");
                replay[entry.After.Draft.RuleId] = entry.After;
                previousHash = entry.Hash;
            }
            if (replay.Count != state.Candidates.Count || state.Candidates.Any(c => !replay.TryGetValue(c.Draft.RuleId, out var last) || Hash(last) != Hash(c)))
                throw new InvalidDataException("Candidates differ from history.");
            foreach (var candidate in state.Candidates.Where(c => c.Status == RuleReviewStatus.Approved))
                if (candidate.NeedsSourceRefresh || candidate.ApprovalDigest != RdfRuleMaterializer.Digest(candidate) ||
                    candidate.ReviewDigest != candidate.ApprovalDigest) throw new InvalidDataException("Approval digest mismatch.");
            using var expected = RdfRuleMaterializer.Build(datasetId, state.Candidates);
            using var expectedOntology = RdfRuleMaterializer.BuildOntology(state.Candidates);
            using var storedOntology = RdfVocabulary.Parse(ontologyBytes, "ontology", RdfVocabulary.OntologyGraph);
            if (expectedOntology.Triples.Count != storedOntology.Triples.Count || expectedOntology.Triples.Any(t => !storedOntology.ContainsTriple(t)))
                throw new InvalidDataException("Approved schema differs from reviewed state.");
            using var stored = RdfVocabulary.Parse(factsBytes, "approved", RdfVocabulary.FactsGraph);
            if (stored.Triples.Count != expected.Triples.Count || expected.Triples.Any(triple => !stored.ContainsTriple(triple)))
                throw new InvalidDataException("Approved TTL differs from reviewed state.");
            Volatile.Write(ref verifiedCommit, proof);
            return state;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            Volatile.Write(ref verifiedCommit, null);
            throw new RdfDataException("WorkflowIntegrityFailed", "검토 상태·이력·승인 TTL의 무결성을 확인하지 못했습니다.", ex);
        }
    }

    private RdfWorkflowSnapshot Commit(string directory, RdfWorkflowSnapshot proposed, CancellationToken token)
    {
        Volatile.Write(ref verifiedCommit, null);
        var id = Guid.NewGuid().ToString("N");
        var state = proposed with { GenerationId = id, PreviousGenerationId = string.IsNullOrEmpty(proposed.GenerationId) ? null : proposed.GenerationId };
        var staging = Path.Combine(directory, ".staging-" + id);
        var pointerTemp = Path.Combine(directory, "current." + id + ".tmp");
        try
        {
            token.ThrowIfCancellationRequested();
            using var ontology = RdfRuleMaterializer.BuildOntology(state.Candidates);
            using var facts = RdfRuleMaterializer.Build(state.DatasetId,
                state.Candidates);
            RdfSourceValidator.Validate(ontology, facts, documents, token, out _, diagnosticsOnly: false, allowEmpty: true);
            Directory.CreateDirectory(staging);
            Write(Path.Combine(staging, "state.json"), JsonSerializer.SerializeToUtf8Bytes(state, Json));
            Write(Path.Combine(staging, "ontology.ttl"), Encoding.UTF8.GetBytes(StructuredRuleGraph.Save(ontology)));
            using (var text = new System.IO.StringWriter(System.Globalization.CultureInfo.InvariantCulture))
            {
                new CompressingTurtleWriter().Save(facts, text);
                Write(Path.Combine(staging, "approved.ttl"), Encoding.UTF8.GetBytes(text.ToString()));
            }
            var manifest = new WorkflowCommit(state.DatasetId, id,
                DocumentHash.Bytes(File.ReadAllBytes(Path.Combine(staging, "state.json"))),
                DocumentHash.Bytes(File.ReadAllBytes(Path.Combine(staging, "ontology.ttl"))),
                DocumentHash.Bytes(File.ReadAllBytes(Path.Combine(staging, "approved.ttl"))));
            Write(Path.Combine(staging, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(directory, "versions"));
            Directory.Move(staging, Path.Combine(directory, "versions", id));
            Write(pointerTemp, JsonSerializer.SerializeToUtf8Bytes(id));
            token.ThrowIfCancellationRequested();
            var pointer = Path.Combine(directory, "current.json");
            if (File.Exists(pointer)) File.Replace(pointerTemp, pointer, null);
            else File.Move(pointerTemp, pointer);
            return state;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { throw new RdfDataException("WorkflowCommitFailed", "검토 상태와 승인 TTL을 함께 저장하지 못했습니다. 이전 커밋을 유지합니다.", ex); }
        finally
        {
            try { File.Delete(pointerTemp); if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public Task<RdfDatasetExport> ExportApprovedAsync(string datasetId, string outputDirectory, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var state = Run(datasetId, s => s, cancellationToken);
            if (state.GenerationId.Length == 0) throw Error("WorkflowNotCreated", "후보 데이터셋이 없습니다.");
            var target = Path.GetFullPath(outputDirectory);
            if (target.StartsWith(@"\\", StringComparison.Ordinal) || Directory.Exists(target))
                throw Error("InvalidExportPath", "새 로컬 폴더를 지정하세요.");
            Directory.CreateDirectory(target);
            var source = Path.Combine(DatasetDirectory(datasetId), "versions", state.GenerationId);
            foreach (var file in new[] { "approved.ttl", "ontology.ttl", "state.json", "manifest.json" })
            {
                cancellationToken.ThrowIfCancellationRequested();
                File.Copy(Path.Combine(source, file), Path.Combine(target, file));
            }
            return new RdfDatasetExport(Path.Combine(target, "ontology.ttl"), Path.Combine(target, "approved.ttl"), state.GenerationId);
        }, cancellationToken);

    internal IReadOnlyList<Evidence> QueryApproved(RdfQueryRequest request, CancellationToken token)
    {
        var (id, query) = DiagnosticRdfQueryService.CreateQuery(request);
        var state = Run(id, s => s, token);
        if (state.GenerationId.Length == 0) throw Error("WorkflowNotCreated", "후보 데이터셋이 없습니다.");
        var version = Path.Combine(DatasetDirectory(id), "versions", state.GenerationId);
        var ontology = RdfVocabulary.Parse(File.ReadAllBytes(Path.Combine(version, "ontology.ttl")), "ontology", RdfVocabulary.OntologyGraph);
        var facts = RdfVocabulary.Parse(File.ReadAllBytes(Path.Combine(version, "approved.ttl")), "approved", RdfVocabulary.FactsGraph);
        try
        {
            var rules = RdfSourceValidator.Validate(ontology, facts, documents, token, out var warnings, diagnosticsOnly: false, allowEmpty: true);
            warnings = warnings.Append($"ApprovalCoverage: {state.Candidates.Count(c => c.Status == RuleReviewStatus.Approved)}/{state.Candidates.Count} candidates; unapproved and outdated candidates excluded.").ToArray();
            warnings = warnings.Append($"PublicationCoverage: {RdfRuleMaterializer.Publishable(state.Candidates).Length}/{state.Candidates.Count}; structured reference closure must be approved in the same package.").ToArray();
            var manifest = new RdfDatasetManifest(1, id, state.GenerationId, state.PreviousGenerationId, state.History[^1].At,
                "LocallyReviewed", "ontology.ttl", "approved.ttl", "", "", ontology.Triples.Count, facts.Triples.Count,
                rules.Count, rules.SelectMany(r => r.Sources).Select(s => s.Uri).Distinct().Count(), warnings);
            using var data = new OpenRdfDataset(manifest, ontology, facts, rules);
            var result = DiagnosticRdfQueryService.Execute(data, query, token);
            if (Run(id, s => s, token).GenerationId != state.GenerationId)
                throw Error("StaleEvidence", "조회 도중 검토 파일 또는 승인 세대가 바뀌었습니다.");
            return result;
        }
        catch { ontology.Dispose(); facts.Dispose(); throw; }
    }

    private static string Hash<T>(T value) => DocumentHash.Bytes(JsonSerializer.SerializeToUtf8Bytes(value, Json));
    private static void Write(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes); file.Flush(true);
    }
}

public sealed class ApprovedRdfQueryService : IRdfQueryService
{
    private readonly RdfApprovalWorkflow workflow;
    public ApprovedRdfQueryService(RdfApprovalWorkflow workflow) => this.workflow = workflow ?? throw new ArgumentNullException(nameof(workflow));
    public Task<IReadOnlyList<Evidence>> QueryAsync(RdfQueryRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => workflow.QueryApproved(request, cancellationToken), cancellationToken);
}

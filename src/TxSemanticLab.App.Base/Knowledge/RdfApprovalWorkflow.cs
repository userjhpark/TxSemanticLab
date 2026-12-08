using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Writing;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed partial class RdfApprovalWorkflow
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private readonly string root;
    private readonly IDocumentRegistry documents;
    public RdfApprovalWorkflow(string root, IDocumentRegistry documents)
    {
        this.root = Path.GetFullPath(root);
        if (this.root.StartsWith(@"\\", StringComparison.Ordinal)) throw Error("LocalFilesOnly", "로컬 승인 저장소만 지원합니다.");
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
    }

    public async Task<RdfWorkflowSnapshot> GetStateAsync(string datasetId, CancellationToken cancellationToken = default)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Approval.GetState");
        return await Task.Run(() => Run(datasetId, state => state, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public Task<RdfWorkflowSnapshot> ImportCandidatesAsync(string datasetId, string jsonPath, string actor, string reason,
        CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        Actor(actor, reason);
        var path = Path.GetFullPath(jsonPath);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw Error("LocalFilesOnly", "로컬 후보 JSON 파일을 지정하세요.");
        if (File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "structured-candidates.json")))
            throw Error("StructuredImportRequired", "상세 후보가 있는 묶음은 ImportStructuredCandidatesAsync로 가져오세요. 요약 전용 계약으로 낮출 수 없습니다.");
        CandidateJson input;
        try
        {
            input = JsonSerializer.Deserialize<CandidateJson>(File.ReadAllText(path), Json)
                ?? throw new JsonException("Empty JSON.");
            if (input.SchemaVersion != 1 || input.Rules is null || input.Rules.Count == 0 || input.Rules.Any(r => r is null) ||
                input.Rules.Select(r => r.RuleId).Distinct(StringComparer.Ordinal).Count() != input.Rules.Count)
                throw new JsonException("Invalid candidate schema or duplicate IDs.");
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        { throw new RdfDataException("InvalidCandidateJson", "후보 JSON 형식이 올바르지 않습니다. 상태·승인 정보는 입력할 수 없습니다.", ex); }
        return Run(datasetId, state =>
        {
            foreach (var draft in input.Rules)
            {
                if (state.Candidates.Any(c => c.Draft.RuleId == draft.RuleId)) throw Error("CandidateExists", "기존 Rule은 버전을 지정해 수정하세요.");
                ValidateDraft(datasetId, draft, cancellationToken);
            }
            foreach (var draft in input.Rules)
                state = Append(state, null, new RuleCandidate(draft, 1, RuleReviewStatus.Pending, null, null, false), "Imported", actor, reason);
            return state;
        }, cancellationToken);
    }, cancellationToken);

    public Task<RdfWorkflowSnapshot> BeginReviewAsync(string datasetId, string ruleId, int expectedVersion,
        string actor, string reason, CancellationToken cancellationToken = default) => Change(datasetId, ruleId, expectedVersion,
        actor, reason, candidate =>
        {
            if (candidate.Status is not (RuleReviewStatus.Pending or RuleReviewStatus.NeedsRevision or RuleReviewStatus.Rejected))
                throw Error("InvalidTransition", "현재 상태에서 검토를 시작할 수 없습니다.");
            if (candidate.NeedsSourceRefresh) throw Error("SourceRefreshRequired", "변경된 원문 출처를 먼저 수정하세요.");
            ValidateDraft(datasetId, candidate.Draft, cancellationToken);
            return candidate with { Version = candidate.Version + 1, Status = RuleReviewStatus.InReview,
                ReviewDigest = RdfRuleMaterializer.Digest(candidate), ApprovalDigest = null };
        }, "ReviewStarted", cancellationToken);

    public Task<RdfWorkflowSnapshot> DecideAsync(string datasetId, string ruleId, int expectedVersion, string reviewedDigest,
        RuleReviewDecision decision, string actor, string reason, CancellationToken cancellationToken = default) =>
        Change(datasetId, ruleId, expectedVersion, actor, reason, candidate =>
        {
            if (!Enum.IsDefined(decision) || candidate.Status != RuleReviewStatus.InReview)
                throw Error("InvalidTransition", "검토 중인 Rule에만 승인·반려·수정 요청을 적용할 수 있습니다.");
            var digest = RdfRuleMaterializer.Digest(candidate);
            if (candidate.ReviewDigest != digest || reviewedDigest != digest)
                throw Error("ReviewMismatch", "검토한 후보 내용과 현재 후보가 다릅니다.");
            if (decision == RuleReviewDecision.Approve)
            {
                ValidateDraft(datasetId, candidate.Draft, cancellationToken);
                if (candidate.Structured is not null) StructuredReviewContract.ValidateLive(candidate.Structured, documents, cancellationToken);
            }
            return candidate with
            {
                Version = candidate.Version + 1,
                Status = decision switch { RuleReviewDecision.Approve => RuleReviewStatus.Approved,
                    RuleReviewDecision.Reject => RuleReviewStatus.Rejected, _ => RuleReviewStatus.NeedsRevision },
                ApprovalDigest = decision == RuleReviewDecision.Approve ? digest : null,
                ReviewDigest = decision == RuleReviewDecision.Approve ? digest : null
            };
        }, decision.ToString(), cancellationToken);

    public Task<RdfWorkflowSnapshot> EditAsync(string datasetId, string ruleId, int expectedVersion, RdfRuleDraft replacement,
        string actor, string reason, CancellationToken cancellationToken = default) => Change(datasetId, ruleId, expectedVersion,
        actor, reason, candidate =>
        {
            if (candidate.Structured is not null) throw Error("StructuredEditRequired", "상세 후보는 전체 검토 묶음으로 갱신하세요.");
            if (replacement.RuleId != ruleId) throw Error("RuleIdChanged", "수정으로 RuleId를 바꿀 수 없습니다.");
            ValidateDraft(datasetId, replacement, cancellationToken);
            return new RuleCandidate(replacement, candidate.Version + 1, RuleReviewStatus.Pending, null, null, false);
        }, "Edited", cancellationToken);

    public Task<RdfWorkflowSnapshot> InvalidateAsync(string datasetId, string ruleId, int expectedVersion, string actor, string reason,
        CancellationToken cancellationToken = default) => Change(datasetId, ruleId, expectedVersion, actor, reason, candidate =>
        {
            if (candidate.Status != RuleReviewStatus.Approved) throw Error("InvalidTransition", "승인된 Rule만 명시적으로 승인을 철회할 수 있습니다.");
            return candidate with { Version = candidate.Version + 1, Status = RuleReviewStatus.NeedsRevision,
                ApprovalDigest = null, ReviewDigest = null };
        }, "ApprovalInvalidated", cancellationToken);

    public async Task<IReadOnlyList<RuleHistoryEvent>> GetHistoryAsync(string datasetId, string? ruleId = null, CancellationToken cancellationToken = default)
    {
        var state = await GetStateAsync(datasetId, cancellationToken).ConfigureAwait(false);
        return state.History.Where(e => ruleId is null || e.After.Draft.RuleId == ruleId).ToArray();
    }

    public async Task<RuleReviewContext> GetReviewContextAsync(string datasetId, string ruleId, CancellationToken cancellationToken = default)
    {
        var state = await GetStateAsync(datasetId, cancellationToken).ConfigureAwait(false);
        var candidate = Find(state, ruleId);
        var chunks = new List<DocumentChunk>();
        var warnings = new HashSet<string>();
        foreach (var source in candidate.Draft.Sources)
        {
            var current = await documents.LoadCurrentAsync(source.DocumentId, cancellationToken).ConfigureAwait(false);
            if (current is null) { warnings.Add("SourceUnavailable"); continue; }
            foreach (var warning in current.Warnings) warnings.Add(warning);
            var chunk = current.Chunks.SingleOrDefault(c => c.ProvisionId == source.ProvisionId);
            if (chunk is not null)
            {
                chunks.Add(chunk);
                var ancestor = chunk;
                while (ancestor.ParentChunkId is not null)
                {
                    ancestor = current.Chunks.Single(c => c.ChunkId == ancestor.ParentChunkId);
                    if (ancestor.Kind is DocumentChunkKind.Paragraph or DocumentChunkKind.Article) chunks.Add(ancestor);
                }
            }
            if (current.SnapshotId != source.SnapshotId) warnings.Add("SourceChanged: displayed source is the current registration, not the old binding.");
        }
        return new RuleReviewContext(candidate, RdfRuleMaterializer.Digest(candidate),
            chunks.DistinctBy(c => c.ChunkId).ToList().AsReadOnly(), warnings.ToArray());
    }

    private Task<RdfWorkflowSnapshot> Change(string datasetId, string ruleId, int expectedVersion, string actor, string reason,
        Func<RuleCandidate, RuleCandidate> change, string action, CancellationToken token) => Task.Run(() =>
        {
            Actor(actor, reason);
            return Run(datasetId, state =>
            {
                var before = Find(state, ruleId);
                if (before.Version != expectedVersion) throw Error("VersionConflict", "후보가 변경되었습니다. 최신 버전을 다시 검토하세요.");
                return Append(state, before, change(before), action, actor, reason);
            }, token);
        }, token);

    private RdfWorkflowSnapshot Run(string datasetId, Func<RdfWorkflowSnapshot, RdfWorkflowSnapshot> operation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var directory = DatasetDirectory(datasetId);
        Directory.CreateDirectory(directory);
        using var held = Lock(directory);
        var state = Read(directory, datasetId);
        var refreshed = Reconcile(state, token);
        if (!ReferenceEquals(refreshed, state)) state = Commit(directory, refreshed, token);
        var updated = operation(state);
        return ReferenceEquals(updated, state) ? state : Commit(directory, updated, token);
    }

    private RdfWorkflowSnapshot Reconcile(RdfWorkflowSnapshot state, CancellationToken token)
    {
        var batch = new DocumentValidationBatch(documents);
        foreach (var candidate in state.Candidates.ToArray())
        {
            token.ThrowIfCancellationRequested();
            if (candidate.NeedsSourceRefresh) continue;
            try
            {
                ValidateDraft(state.DatasetId, candidate.Draft, token, batch);
                if (candidate.Structured is not null) StructuredReviewContract.ValidateLive(candidate.Structured, batch, token);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                var after = candidate with { Version = candidate.Version + 1, Status = RuleReviewStatus.NeedsRevision,
                    NeedsSourceRefresh = true, ApprovalDigest = null, ReviewDigest = null };
                state = Append(state, candidate, after, "SourceInvalidated", "system:source-version-check",
                    ex is RdfDataException rdf ? rdf.Code : "SourceUnavailable");
            }
        }
        // Outside the per-Rule catch: a source race must fail the entire operation, not publish a mixed view.
        batch.VerifyUnchanged(token);
        return state;
    }

    private void ValidateDraft(string datasetId, RdfRuleDraft draft, CancellationToken token, IDocumentRegistry? validationDocuments = null)
    {
        if (draft.RuleId.Length > 256 || draft.Summary.Length > 16000 || draft.Sources.Count > 32 ||
            draft.Sources.Select(s => (s.DocumentId, s.ProvisionId)).Distinct().Count() != draft.Sources.Count)
            throw Error("InvalidCandidate", "후보 크기 또는 중복 출처를 확인하세요.");
        using var ontology = RdfVocabulary.Parse(Encoding.UTF8.GetBytes(RdfVocabulary.OntologyTurtle), "ontology", RdfVocabulary.OntologyGraph);
        using var facts = RdfRuleMaterializer.Build(datasetId, [draft]);
        RdfSourceValidator.Validate(ontology, facts, validationDocuments ?? documents, token, out _, diagnosticsOnly: false);
    }

    private static RuleCandidate Find(RdfWorkflowSnapshot state, string ruleId) =>
        state.Candidates.SingleOrDefault(c => c.Draft.RuleId == ruleId) ?? throw Error("UnknownRule", "후보 Rule이 없습니다.");
    private static void Actor(string actor, string reason)
    {
        if (string.IsNullOrWhiteSpace(actor) || actor.StartsWith("system:", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(reason))
            throw Error("ReviewIdentityRequired", "검토자 식별자와 사유를 입력하세요. system:은 시스템 이력용입니다.");
    }
    private static RdfDataException Error(string code, string message) => new(code, message);
}

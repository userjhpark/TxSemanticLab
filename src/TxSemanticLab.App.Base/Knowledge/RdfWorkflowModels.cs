using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed record CandidateJson(int SchemaVersion, IReadOnlyList<RdfRuleDraft> Rules);
public sealed record RuleCandidate(RdfRuleDraft Draft, int Version, RuleReviewStatus Status,
    string? ReviewDigest, string? ApprovalDigest, bool NeedsSourceRefresh,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StructuredReviewBinding? Structured = null);
public enum RuleReviewDecision { Approve, Reject, RequestChanges }
public sealed record RuleHistoryEvent(string EventId, DateTimeOffset At, string Action, string Actor, string Reason,
    RuleCandidate? Before, RuleCandidate After, string? PreviousHash, string Hash);
public sealed record RdfWorkflowSnapshot(int SchemaVersion, string DatasetId, string GenerationId,
    string? PreviousGenerationId, IReadOnlyList<RuleCandidate> Candidates, IReadOnlyList<RuleHistoryEvent> History)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public DatasetStatus Status => Candidates.Count == 0 ? DatasetStatus.NotBuilt :
        Candidates.Any(c => c.NeedsSourceRefresh) ? DatasetStatus.Outdated :
        Candidates.All(c => c.Status == RuleReviewStatus.Approved) ? DatasetStatus.Ready :
        Candidates.Any(c => c.Status == RuleReviewStatus.Approved) ? DatasetStatus.Partial : DatasetStatus.Draft;
}
public sealed record RuleReviewContext(RuleCandidate Candidate, string DraftDigest,
    IReadOnlyList<DocumentChunk> CurrentSourceChunks, IReadOnlyList<string> Warnings);
internal sealed record WorkflowCommit(string DatasetId, string GenerationId, string StateHash, string OntologyHash, string FactsHash);

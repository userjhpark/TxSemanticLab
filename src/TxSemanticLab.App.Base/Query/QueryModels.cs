using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Query;

public sealed class QueryValidationException : Exception
{
    public QueryValidationException(string code) : base("통합 질의의 근거 또는 모델 출력 검증에 실패했습니다.") => Code = code;
    public string Code { get; }
}

public sealed record QueryLlmExecution(LlmModel Model, string Repository, string Revision, string ConfigurationHash,
    LlmExecutionDevice Device, string ExecutionProvider, bool CpuFallback, string? FallbackReason,
    int InputTokens, int GeneratedTokens, string StopReason, TimeSpan TotalTime)
{
    public string ResponseFormat { get; init; } = "Unconstrained";
    public TimeSpan CatalogTime { get; init; }
    public TimeSpan ModelLoadTime { get; init; }
    public TimeSpan GenerationTime { get; init; }
    public TimeSpan BackendWallTime { get; init; }
    public LlmBackendTiming? BackendTiming { get; init; }
}
public sealed record QueryGenerationStep(string Purpose, QueryLlmExecution? Execution);
public sealed record QueryAnswerTimings(TimeSpan? Pdf, TimeSpan? Rdf, TimeSpan? Integrated);
public sealed record QueryExecution(QueryRequest Request, QueryScope Scope, QueryAnswer Pdf, QueryAnswer Rdf,
    QueryAnswer Integrated, EvidenceAgreement Agreement, DatasetStatus RdfDatasetStatus, TimeSpan Elapsed,
    IReadOnlyList<QueryGenerationStep> GenerationSteps, IReadOnlyList<string> PdfSearchTerms, string PdfSearchStrategy)
{
    public QueryAnswerTimings? AnswerTimings { get; init; }
    public QueryAnswer? DocumentIntegrated { get; init; }
    public StructuredDateVerification? StructuredDate { get; init; }
    public AnnualLeaveCalculation? AnnualLeave { get; init; }
    public IReadOnlyList<SourceConditionRetentionRecord> SourceConditionRetentions { get; init; } = [];
    public GeneralConversationRecord? Conversation { get; init; }
    public IReadOnlyList<EvidenceBinding> EvidenceBindings { get; init; } = [];
    public string RdfIntentStrategy { get; init; } = "NotRun";
    public RdfQueryTrace? RdfTrace { get; init; }
    public IReadOnlyList<string> RdfSelectionDiagnostics { get; init; } = [];
    public IReadOnlyList<string> PdfRetrievalDiagnostics { get; init; } = [];
    public IReadOnlyList<SourceReference> PdfRetrievedSources { get; init; } = [];
}
public sealed record GeneralConversationRecord(string Trigger, string Text, bool ModelGenerated, bool CompanySourceRequired, int ContextTurns);
public sealed record EvidenceBinding(string EvidenceId, string DocumentId, string SnapshotId, string FileSha256, string? ApprovalGeneration);
public sealed record RdfQueryTrace(string TemplateId, IReadOnlyDictionary<string, string> Slots, string Sparql, bool Executed)
{
    public IReadOnlyList<RdfQueryTrace> SourceQueries { get; init; } = [];
}

public sealed record VerifiedEvidence(Evidence Evidence, string SnapshotId, string FileSha256, string? ApprovalGeneration);
public sealed record ContextEvidence(VerifiedEvidence Verified, string Excerpt)
{
    public IReadOnlyList<SourcePassage> Passages { get; init; } = [];
}
public sealed record SourcePassage(string Id, int Start, string Text);
public sealed record RagContext(AnswerKind Kind, IReadOnlyList<ContextEvidence> Items, bool Truncated)
{
    public bool AllowHeadingOnly { get; init; }
}

public sealed record StructuredDateVerification(string? RawOutput, bool Validated, string? ErrorCode);

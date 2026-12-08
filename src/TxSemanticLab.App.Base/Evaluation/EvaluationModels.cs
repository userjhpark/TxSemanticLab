using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Evaluation;

public enum ExpectedReviewStatus { PendingHumanReview, Confirmed }
public sealed record ExpectedFact(string[] Alternatives);
public sealed record EvaluationCase(string Id, string Question, string SearchQuery, int[] RelevantArticles,
    bool ExpectedAnswerable, ExpectedReviewStatus ReviewStatus, string Reviewer, string ReviewNote,
    ExpectedFact[] Facts, string IndependentSourceText, int[] PhysicalPages)
{
    public bool AccuracyEligible { get; init; } = true;
    public string AccuracyExclusionReason { get; init; } = "";
    public string SuppliedExpectedAnswer { get; init; } = "";
    public string SuppliedRequiredElements { get; init; } = "";
    public string SuppliedReviewStatus { get; init; } = "";
    public string SecondarySourceNote { get; init; } = "";
}
public sealed record EvaluationSuite(int SchemaVersion, string FileSha256, string QuestionSetOrigin,
    string SourceAuditMethod, EvaluationCase[] Cases);
public sealed record EvaluationConfiguration(string Id, AppSettings Options);
public sealed record Fraction(int Numerator, int Denominator)
{
    public double? Value => Denominator == 0 ? null : (double)Numerator / Denominator;
}
public sealed record AnswerMeasurement(AnswerKind Kind, EvidenceStatus Status, bool Answered,
    Fraction CitationIntegrity, Fraction QuoteIntegrity, bool? ExpectedFactMatch,
    bool? ExpectedAnswerabilityMatch, bool RelevantArticleCited, string ReviewStatus);
public sealed record EvaluationObservation(string CaseId, string ConfigurationId, int Repetition,
    DateTimeOffset StartedAt, double EndToEndMilliseconds, double SearchMilliseconds,
    double? ArticleRecallAt5, string[] RetrievedProvisionIds, AnswerMeasurement[] Answers,
    QueryExecution? Execution, string? ErrorCode)
{
    public IReadOnlyDictionary<string, string> SourceValidationFailures { get; init; } = new Dictionary<string, string>();
}
public sealed record EvaluationSummary(string ConfigurationId, AnswerKind Kind, int Runs, int Errors,
    Fraction ConfirmedFactAccuracy, Fraction ConfirmedAnswerability, Fraction CitationIntegrity,
    Fraction QuoteIntegrity, Fraction AnswerRate, Fraction RelevantArticleCitationRate,
    int ConflictCount, int NotFoundCount, double? MeanArticleRecallAt5, double? MeanMilliseconds,
    double? MedianMilliseconds, double? P95Milliseconds);
public sealed record EvaluationReport(int SchemaVersion, DateTimeOffset CreatedAt, string SuiteSha256,
    EvaluationSuite Suite, EvaluationConfiguration[] Configurations, string DocumentId, string SnapshotId,
    string FileSha256, string IndexGeneration, string CorpusFingerprint, string ApprovalGeneration,
    string RdfApprovalPolicy, string Runtime, int Repetitions, string TimingProtocol,
    EvaluationObservation[] Observations, EvaluationSummary[] Summaries)
{
    public IReadOnlyList<ApprovedDatasetBinding> ApprovedSources { get; init; } = [];
    public bool FederatedApprovedRead { get; init; }
}

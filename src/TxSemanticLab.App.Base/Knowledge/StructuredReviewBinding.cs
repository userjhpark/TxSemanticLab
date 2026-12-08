using System.Text.Json.Serialization;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed record ApprovalFileBinding(string FileName, string Sha256);

/// <summary>Versioned, immutable review payload. File hashes cover the whole package, not just a summary.</summary>
public sealed record StructuredReviewBinding(int ContractVersion, string DatasetId, int CandidateRevision,
    string PackageDirectory, IReadOnlyList<ApprovalFileBinding> Files, string PackageDigest,
    string DocumentId, string RegisteredSnapshotDigest, string RuleUri, string RuleJson,
    string RuleTurtle, string SchemaTurtle, IReadOnlyList<string> ReferencedRuleIds);

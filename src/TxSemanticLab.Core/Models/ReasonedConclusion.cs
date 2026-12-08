using System;
using System.Collections.Generic;
using System.Linq;

namespace TxSemanticLab.Core.Models
{
    public enum ReasoningStatus { GeneralRuleSupported, NeedsInformation, Withheld }
    // Derived explanation and its proof references. Never an extractive claim or a personal eligibility decision.
    public sealed class ReasonedConclusion
    {
        public ReasonedConclusion(ReasoningStatus status, string conclusion, int? totalMonths,
            IReadOnlyList<string> commonConditions, IReadOnlyList<ReasoningBranch> alternatives,
            IReadOnlyList<string> additionalChecks, IReadOnlyList<string> evidenceIds, string protocol, IReadOnlyList<string> diagnostics = null)
        {
            Status = status; Conclusion = SourceReference.Required(conclusion, nameof(conclusion)); TotalMonths = totalMonths;
            CommonConditions = commonConditions.ToList().AsReadOnly(); Alternatives = alternatives.ToList().AsReadOnly();
            AdditionalChecks = additionalChecks.ToList().AsReadOnly(); EvidenceIds = evidenceIds.ToList().AsReadOnly();
            Protocol = SourceReference.Required(protocol, nameof(protocol));
            Diagnostics = (diagnostics ?? Array.Empty<string>()).ToList().AsReadOnly();
        }
        public ReasoningStatus Status { get; }
        public string Conclusion { get; }
        public int? TotalMonths { get; }
        public IReadOnlyList<string> CommonConditions { get; }
        public IReadOnlyList<ReasoningBranch> Alternatives { get; }
        public IReadOnlyList<string> AdditionalChecks { get; }
        public IReadOnlyList<string> EvidenceIds { get; }
        public string Protocol { get; }
        public IReadOnlyList<string> Diagnostics { get; }
        public bool PersonalEligibilityDecided => false;
    }
    public sealed class ReasoningBranch
    {
        public ReasoningBranch(string ruleId, string datasetId, string generationId, string evidenceId,
            IReadOnlyList<string> conditions, string effect)
        {
            RuleId = ruleId; DatasetId = datasetId; GenerationId = generationId; EvidenceId = evidenceId;
            Conditions = conditions.ToList().AsReadOnly(); Effect = effect;
        }
        public string RuleId { get; }
        public string DatasetId { get; }
        public string GenerationId { get; }
        public string EvidenceId { get; }
        public IReadOnlyList<string> Conditions { get; }
        public string Effect { get; }
    }
}

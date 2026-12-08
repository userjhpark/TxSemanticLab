using System;
using System.Collections.Generic;
using System.Linq;

namespace TxSemanticLab.Core.Models
{
    // Reviewed text projection, not a generated paraphrase or an eligibility decision.
    public sealed class RdfFactSummary
    {
        public RdfFactSummary(string evidenceId, string ruleId, string approvalGeneration, string text,
            IReadOnlyList<string> qualifications, IReadOnlyList<string> conditions,
            IReadOnlyList<string> unconfirmedItems, IReadOnlyList<OriginalSourceQuote> originalQuotes, int projectionVersion = 1, OriginalSourceQuote subjectContext = null)
        {
            if (projectionVersion != 1 && projectionVersion != 2 && projectionVersion != 3) throw new ArgumentOutOfRangeException(nameof(projectionVersion));
            if ((projectionVersion == 3) != (subjectContext != null)) throw new ArgumentException("Subject context requires projection version 3.", nameof(subjectContext));
            SubjectContext = subjectContext;
            ProjectionVersion = projectionVersion;
            EvidenceId = SourceReference.Required(evidenceId, nameof(evidenceId));
            RuleId = SourceReference.Required(ruleId, nameof(ruleId));
            ApprovalGeneration = SourceReference.Required(approvalGeneration, nameof(approvalGeneration));
            Text = SourceReference.Required(text, nameof(text));
            Qualifications = qualifications.ToList().AsReadOnly(); Conditions = conditions.ToList().AsReadOnly();
            UnconfirmedItems = unconfirmedItems.ToList().AsReadOnly(); OriginalQuotes = originalQuotes.ToList().AsReadOnly();
        }
        public OriginalSourceQuote SubjectContext { get; }
        public int ProjectionVersion { get; }
        public string EvidenceId { get; }
        public string RuleId { get; }
        public string ApprovalGeneration { get; }
        public string Text { get; }
        public IReadOnlyList<string> Qualifications { get; }
        public IReadOnlyList<string> Conditions { get; }
        public IReadOnlyList<string> UnconfirmedItems { get; }
        public IReadOnlyList<OriginalSourceQuote> OriginalQuotes { get; }
    }

    // A separate literal PDF-snapshot excerpt. Never substituted for an RDF claim.
    public sealed class OriginalSourceQuote
    {
        public OriginalSourceQuote(string bindingId, SourceReference source, string snapshotId, string fileSha256, int start, string text)
        {
            BindingId = SourceReference.Required(bindingId, nameof(bindingId));
            Source = source ?? throw new ArgumentNullException(nameof(source));
            SnapshotId = SourceReference.Required(snapshotId, nameof(snapshotId));
            FileSha256 = SourceReference.Required(fileSha256, nameof(fileSha256));
            if (start < 0) throw new ArgumentOutOfRangeException(nameof(start));
            Start = start; Text = SourceReference.Required(text, nameof(text));
        }
        public string BindingId { get; }
        public SourceReference Source { get; }
        public string SnapshotId { get; }
        public string FileSha256 { get; }
        public int Start { get; }
        public string Text { get; }
    }
}

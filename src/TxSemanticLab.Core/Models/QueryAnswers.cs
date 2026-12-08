using System;
using System.Collections.Generic;
using System.Linq;

namespace TxSemanticLab.Core.Models
{
    public enum AnswerKind { Pdf, Rdf, Integrated }
    public enum EvidenceAgreement { NotCompared, ExactTextMatch, Unverified, Conflict }

    public sealed class QueryScope
    {
        public QueryScope(string datasetId, string documentId)
        {
            DatasetId = SourceReference.Required(datasetId, nameof(datasetId));
            DocumentId = SourceReference.Required(documentId, nameof(documentId));
        }
        public string DatasetId { get; }
        public string DocumentId { get; }
    }

    // Text is a validated verbatim excerpt, never an unchecked model paraphrase.
    public sealed class AnswerClaim
    {
        public AnswerClaim(string evidenceId, string quote)
        {
            EvidenceId = SourceReference.Required(evidenceId, nameof(evidenceId));
            Quote = SourceReference.Required(quote, nameof(quote));
        }
        public string EvidenceId { get; }
        public string Quote { get; }
    }

    public sealed class QueryAnswer
    {
        public QueryAnswer(AnswerKind kind, EvidenceStatus status, string message,
            IReadOnlyList<AnswerClaim> claims, IReadOnlyList<Evidence> evidence, IReadOnlyList<string> warnings,
            IReadOnlyList<RdfFactSummary> facts = null, ReasonedConclusion reasoning = null)
        {
            if (reasoning != null && kind != AnswerKind.Integrated) throw new ArgumentException("Derived conclusions belong to integrated answers only.", nameof(reasoning));
            Reasoning = reasoning;
            Kind = kind; Status = status; Message = message ?? throw new ArgumentNullException(nameof(message));
            Claims = (claims ?? throw new ArgumentNullException(nameof(claims))).ToList().AsReadOnly();
            Evidence = (evidence ?? throw new ArgumentNullException(nameof(evidence))).ToList().AsReadOnly();
            Warnings = (warnings ?? throw new ArgumentNullException(nameof(warnings))).ToList().AsReadOnly();
            Facts = (facts ?? Array.Empty<RdfFactSummary>()).ToList().AsReadOnly();
        }
        public ReasonedConclusion Reasoning { get; }
        public AnswerKind Kind { get; }
        public EvidenceStatus Status { get; }
        public string Message { get; }
        public IReadOnlyList<AnswerClaim> Claims { get; }
        public IReadOnlyList<Evidence> Evidence { get; }
        public IReadOnlyList<string> Warnings { get; }
        public IReadOnlyList<RdfFactSummary> Facts { get; }
    }
}

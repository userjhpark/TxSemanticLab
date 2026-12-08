using System;
using System.Collections.Generic;

namespace TxSemanticLab.Core.Models
{
    public enum EvidenceStatus { Supported = 0, Partial = 1, NotFound = 2, Conflict = 3, Error = 4 }
    public enum RuleReviewStatus { Pending = 0, InReview = 1, Approved = 2, Rejected = 3, NeedsRevision = 4 }
    public enum DatasetStatus { NotBuilt = 0, Draft = 1, Partial = 2, Ready = 3, Outdated = 4, Error = 5 }

    // Source metadata is a contract only; no PDF access or extraction takes place here.
    public sealed class SourceReference
    {
        public SourceReference(string documentId, string revision, string provisionId,
            string fileName, int pageStart, int pageEnd)
        {
            DocumentId = Required(documentId, nameof(documentId));
            Revision = Required(revision, nameof(revision));
            ProvisionId = Required(provisionId, nameof(provisionId));
            FileName = Required(fileName, nameof(fileName));
            if (pageStart < 1) throw new ArgumentOutOfRangeException(nameof(pageStart));
            if (pageEnd < pageStart) throw new ArgumentOutOfRangeException(nameof(pageEnd));
            PageStart = pageStart;
            PageEnd = pageEnd;
        }

        public string DocumentId { get; }
        public string Revision { get; }
        public string ProvisionId { get; }
        public string FileName { get; }
        public int PageStart { get; }
        public int PageEnd { get; }

        internal static string Required(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("값이 필요합니다.", name);
            return value;
        }
    }

    public sealed class Evidence
    {
        public Evidence(string id, string content, SourceReference source) : this(id, content, source, null) { }

        public Evidence(string id, string content, SourceReference source, IReadOnlyList<string> warnings)
            : this(id, content, source, warnings, null) { }

        public Evidence(string id, string content, SourceReference source, IReadOnlyList<string> warnings, RdfEvidenceSource rdfSource)
        {
            Id = SourceReference.Required(id, nameof(id));
            Content = SourceReference.Required(content, nameof(content));
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Warnings = new List<string>(warnings ?? new string[0]).AsReadOnly();
            RdfSource = rdfSource;
        }

        public string Id { get; }
        public string Content { get; }
        public SourceReference Source { get; }
        public IReadOnlyList<string> Warnings { get; }
        public RdfEvidenceSource RdfSource { get; }
    }
}

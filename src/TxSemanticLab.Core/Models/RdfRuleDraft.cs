using System;
using System.Collections.Generic;
using System.Linq;

namespace TxSemanticLab.Core.Models
{
    public sealed class RdfRuleSource
    {
        public RdfRuleSource(string documentId, string snapshotId, string revision, string provisionId,
            string fileName, int pageStart, int pageEnd, string fileSha256, string contentHash)
        {
            DocumentId = SourceReference.Required(documentId, nameof(documentId));
            SnapshotId = SourceReference.Required(snapshotId, nameof(snapshotId));
            Revision = SourceReference.Required(revision, nameof(revision));
            ProvisionId = SourceReference.Required(provisionId, nameof(provisionId));
            FileName = SourceReference.Required(fileName, nameof(fileName));
            if (pageStart < 1 || pageEnd < pageStart) throw new ArgumentOutOfRangeException(nameof(pageStart));
            PageStart = pageStart; PageEnd = pageEnd;
            FileSha256 = SourceReference.Required(fileSha256, nameof(fileSha256));
            ContentHash = SourceReference.Required(contentHash, nameof(contentHash));
        }
        public string DocumentId { get; }
        public string SnapshotId { get; }
        public string Revision { get; }
        public string ProvisionId { get; }
        public string FileName { get; }
        public int PageStart { get; }
        public int PageEnd { get; }
        public string FileSha256 { get; }
        public string ContentHash { get; }
    }

    public sealed class RdfRuleDraft
    {
        public RdfRuleDraft(string ruleId, string summary, IReadOnlyList<RdfRuleSource> sources)
        {
            RuleId = SourceReference.Required(ruleId, nameof(ruleId));
            Summary = SourceReference.Required(summary, nameof(summary));
            if (sources == null || sources.Count == 0 || sources.Any(source => source == null))
                throw new ArgumentException("원문 출처가 필요합니다.", nameof(sources));
            Sources = sources.ToList().AsReadOnly();
        }
        public string RuleId { get; }
        public string Summary { get; }
        public IReadOnlyList<RdfRuleSource> Sources { get; }
    }
}

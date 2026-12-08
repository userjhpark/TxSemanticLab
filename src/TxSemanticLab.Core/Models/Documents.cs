using System;
using System.Collections.Generic;
using System.Linq;

namespace TxSemanticLab.Core.Models
{
    public enum DocumentChunkKind { Document, FrontMatter, Chapter, Article, Paragraph, Item, Supplement }

    public sealed class PdfPageText
    {
        public PdfPageText(int pageNumber, string text)
        {
            if (pageNumber < 1) throw new ArgumentOutOfRangeException(nameof(pageNumber));
            PageNumber = pageNumber;
            Text = text ?? throw new ArgumentNullException(nameof(text));
        }
        public int PageNumber { get; }
        public string Text { get; }
    }

    public sealed class DocumentChunk
    {
        public DocumentChunk(string documentId, string revision, string fileName, string chunkId,
            string provisionId, string parentChunkId, DocumentChunkKind kind, int? articleNo,
            string articleTitle, int pageStart, int pageEnd, string content, string contentHash)
        {
            DocumentId = SourceReference.Required(documentId, nameof(documentId));
            Revision = SourceReference.Required(revision, nameof(revision));
            FileName = SourceReference.Required(fileName, nameof(fileName));
            ChunkId = SourceReference.Required(chunkId, nameof(chunkId));
            ProvisionId = SourceReference.Required(provisionId, nameof(provisionId));
            ParentChunkId = parentChunkId;
            Kind = kind;
            ArticleNo = articleNo;
            ArticleTitle = articleTitle;
            if (pageStart < 1 || pageEnd < pageStart) throw new ArgumentOutOfRangeException(nameof(pageStart));
            PageStart = pageStart;
            PageEnd = pageEnd;
            Content = content ?? throw new ArgumentNullException(nameof(content));
            ContentHash = SourceReference.Required(contentHash, nameof(contentHash));
        }
        public string DocumentId { get; }
        public string Revision { get; }
        public string FileName { get; }
        public string ChunkId { get; }
        public string ProvisionId { get; }
        public string ParentChunkId { get; }
        public DocumentChunkKind Kind { get; }
        public int? ArticleNo { get; }
        public string ArticleTitle { get; }
        public int PageStart { get; }
        public int PageEnd { get; }
        public string Content { get; }
        public string ContentHash { get; }
    }

    public sealed class DocumentSnapshot
    {
        public DocumentSnapshot(string documentId, string revision, string fileName, string snapshotId,
            string previousSnapshotId, DateTimeOffset importedAt, string fileSha256, string parserVersion,
            int bodyStartPage, IReadOnlyList<PdfPageText> pages, IReadOnlyList<DocumentChunk> chunks,
            IReadOnlyList<string> warnings)
        {
            DocumentId = SourceReference.Required(documentId, nameof(documentId));
            Revision = SourceReference.Required(revision, nameof(revision));
            FileName = SourceReference.Required(fileName, nameof(fileName));
            SnapshotId = SourceReference.Required(snapshotId, nameof(snapshotId));
            PreviousSnapshotId = previousSnapshotId;
            ImportedAt = importedAt;
            FileSha256 = SourceReference.Required(fileSha256, nameof(fileSha256));
            ParserVersion = SourceReference.Required(parserVersion, nameof(parserVersion));
            BodyStartPage = bodyStartPage;
            Pages = (pages ?? throw new ArgumentNullException(nameof(pages))).ToList().AsReadOnly();
            Chunks = (chunks ?? throw new ArgumentNullException(nameof(chunks))).ToList().AsReadOnly();
            Warnings = (warnings ?? throw new ArgumentNullException(nameof(warnings))).ToList().AsReadOnly();
        }
        public string DocumentId { get; }
        public string Revision { get; }
        public string FileName { get; }
        public string SnapshotId { get; }
        public string PreviousSnapshotId { get; }
        public DateTimeOffset ImportedAt { get; }
        public string FileSha256 { get; }
        public string ParserVersion { get; }
        public int BodyStartPage { get; }
        public IReadOnlyList<PdfPageText> Pages { get; }
        public IReadOnlyList<DocumentChunk> Chunks { get; }
        public IReadOnlyList<string> Warnings { get; }
    }
}

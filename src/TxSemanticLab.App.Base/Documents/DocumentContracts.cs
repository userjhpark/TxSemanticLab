using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Documents;

public interface IPdfTextExtractor
{
    string Version { get; }
    IReadOnlyList<PdfPageText> Extract(Stream pdf, CancellationToken cancellationToken = default);
}

public interface IDocumentRegistry
{
    Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default);
    Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default);
}

public interface IRegisteredPdfSource
{
    Task<RegisteredPdf> ReadSnapshotPdfAsync(string documentId, string snapshotId, string expectedFileHash, CancellationToken cancellationToken = default);
}
public sealed record RegisteredPdf(DocumentSnapshot Snapshot, byte[] Bytes);

public sealed record DocumentRegistrationRequest(string DocumentId, string Revision, string PdfPath, int? BodyStartPage = null);

public sealed record DocumentChangeSummary(bool FileChanged, bool RevisionChanged, bool ParserChanged,
    IReadOnlyList<string> Added, IReadOnlyList<string> Changed, IReadOnlyList<string> Removed)
{
    // A signal for future index/review stages. No index or RDF is modified in stage 3.
    public bool RequiresRebuild => FileChanged || RevisionChanged || ParserChanged || Added.Count + Changed.Count + Removed.Count > 0;

    public static DocumentChangeSummary Compare(DocumentSnapshot? previous, DocumentSnapshot current)
    {
        var before = previous?.Chunks.ToDictionary(c => c.ProvisionId) ?? [];
        var after = current.Chunks.ToDictionary(c => c.ProvisionId);
        return new(previous?.FileSha256 != current.FileSha256, previous?.Revision != current.Revision,
            previous?.ParserVersion != current.ParserVersion,
            after.Keys.Except(before.Keys).Order().ToArray(),
            after.Keys.Intersect(before.Keys).Where(id => after[id].ContentHash != before[id].ContentHash).Order().ToArray(),
            before.Keys.Except(after.Keys).Order().ToArray());
    }
}

public sealed record DocumentRegistrationResult(DocumentSnapshot Snapshot, bool Reused, DocumentChangeSummary Changes);

public sealed class DocumentImportException : Exception
{
    public DocumentImportException(string code, string message, Exception? innerException = null) : base(message, innerException) => Code = code;
    public string Code { get; }
}

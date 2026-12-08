using System.Text.Json;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Documents;

public sealed class FileDocumentRegistry : IDocumentRegistry, IRegisteredPdfSource
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string root;
    private readonly IPdfTextExtractor extractor;
    private readonly ProvisionChunker chunker;

    public FileDocumentRegistry(string root, IPdfTextExtractor extractor, ProvisionChunker chunker)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        this.root = Path.GetFullPath(root);
        this.extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
        this.chunker = chunker ?? throw new ArgumentNullException(nameof(chunker));
    }

    public async Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DocumentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PdfPath);
        if (!string.Equals(Path.GetExtension(request.PdfPath), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("PDF 파일을 지정하세요.", nameof(request));
        cancellationToken.ThrowIfCancellationRequested();
        var directory = DocumentDirectory(request.DocumentId);
        Directory.CreateDirectory(directory);
        // Fail explicitly if another process is importing this document; never race the current pointer.
        await using var importLock = new FileStream(Path.Combine(directory, ".registration.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var snapshotId = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(directory, ".staging-" + snapshotId);
        string? pointerTemp = null;
        try
        {
            Directory.CreateDirectory(staging);
            var pdfPath = Path.Combine(staging, "source.pdf");
            await using (var source = new FileStream(request.PdfPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var destination = new FileStream(pdfPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
                destination.Flush(true);
            }
            var hash = await DocumentHash.FileAsync(pdfPath, cancellationToken).ConfigureAwait(false);
            var previous = await LoadCurrentAsync(request.DocumentId, cancellationToken).ConfigureAwait(false);
            var parserPrefix = extractor.Version + ";" + ProvisionChunker.Version + ";policy=" +
                (request.BodyStartPage is null ? "auto" : "explicit:" + request.BodyStartPage) + ";body=";
            if (previous is not null && previous.FileSha256 == hash && previous.Revision == request.Revision &&
                previous.FileName == Path.GetFileName(request.PdfPath) &&
                previous.ParserVersion == parserPrefix + (request.BodyStartPage ?? previous.BodyStartPage))
            {
                return new DocumentRegistrationResult(previous, true, DocumentChangeSummary.Compare(previous, previous));
            }

            IReadOnlyList<PdfPageText> pages;
            IReadOnlyList<FontRecoveryDiagnostic> fontDiagnostics = [];
            using (var pdf = File.OpenRead(pdfPath))
            {
                if (extractor is PdfPigTextExtractor detailed)
                {
                    var extraction = detailed.ExtractDetailed(pdf, cancellationToken);
                    pages = extraction.Pages; fontDiagnostics = extraction.FontDiagnostics;
                }
                else pages = extractor.Extract(pdf, cancellationToken);
            }
            var snapshot = chunker.Build(request.DocumentId, request.Revision, Path.GetFileName(request.PdfPath), snapshotId,
                previous?.SnapshotId, hash, extractor.Version, pages, request.BodyStartPage, cancellationToken);
            if (fontDiagnostics.Count > 0)
            {
                await WriteJsonAsync(Path.Combine(staging, "font-recovery.json"), fontDiagnostics, cancellationToken).ConfigureAwait(false);
                snapshot = new(snapshot.DocumentId, snapshot.Revision, snapshot.FileName, snapshot.SnapshotId, snapshot.PreviousSnapshotId,
                    snapshot.ImportedAt, snapshot.FileSha256, snapshot.ParserVersion, snapshot.BodyStartPage, snapshot.Pages, snapshot.Chunks,
                    snapshot.Warnings.Concat(fontDiagnostics.Select(d => $"FontMapping:{d.Status}; embedded={d.EmbeddedSha256}; reference={d.ReferenceSha256}; verified={d.VerifiedGlyphs}; replacements={d.ReplacedMappings}")).ToArray());
            }
            var changes = DocumentChangeSummary.Compare(previous, snapshot);
            await WriteJsonAsync(Path.Combine(staging, "manifest.json"), snapshot, cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(Path.Combine(staging, "changes.json"), changes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(directory, "versions"));
            Directory.Move(staging, Path.Combine(directory, "versions", snapshotId));
            var pointer = Path.Combine(directory, "current.json");
            pointerTemp = pointer + "." + snapshotId + ".tmp";
            await WriteJsonAsync(pointerTemp, snapshotId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(pointer)) File.Replace(pointerTemp, pointer, null);
            else File.Move(pointerTemp, pointer);
            pointerTemp = null;
            return new DocumentRegistrationResult(snapshot, false, changes);
        }
        catch (OperationCanceledException)
        {
            RecordFailure(directory, request, "Cancelled");
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var code = ex is DocumentImportException import ? import.Code : "RegistrationFailed";
            RecordFailure(directory, request, code);
            if (ex is DocumentImportException) throw;
            throw new DocumentImportException(code, "PDF 등록에 실패했습니다. 마지막 정상 등록본은 유지됩니다.", ex);
        }
        finally
        {
            TryDeleteFile(pointerTemp);
            // Staging is a generated absolute child of this document's hashed directory.
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public async Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Document.LoadCurrent");
        var directory = DocumentDirectory(documentId);
        var pointer = Path.Combine(directory, "current.json");
        string? id;
        try { id = JsonSerializer.Deserialize<string>(await File.ReadAllTextAsync(pointer, cancellationToken).ConfigureAwait(false)); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        return await ReadSnapshotAsync(directory, documentId, id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default)
    {
        var versions = new List<DocumentSnapshot>();
        var current = await LoadCurrentAsync(documentId, cancellationToken).ConfigureAwait(false);
        var visited = new HashSet<string>();
        while (current is not null)
        {
            if (!visited.Add(current.SnapshotId)) throw new DocumentImportException("InvalidHistory", "버전 이력이 순환합니다.");
            versions.Add(current);
            current = current.PreviousSnapshotId is null ? null : await ReadSnapshotAsync(DocumentDirectory(documentId),
                documentId, current.PreviousSnapshotId, cancellationToken).ConfigureAwait(false);
        }
        return versions.AsReadOnly();
    }

    public async Task<RegisteredPdf> ReadSnapshotPdfAsync(string documentId, string snapshotId, string expectedFileHash, CancellationToken cancellationToken = default)
    {
        var directory = DocumentDirectory(documentId);
        var snapshot = await ReadSnapshotAsync(directory, documentId, snapshotId, cancellationToken).ConfigureAwait(false);
        if (snapshot.FileSha256 != expectedFileHash) throw new DocumentImportException("SourceHashMismatch", "질문 당시 PDF 해시와 등록본이 다릅니다.");
        var path = Path.Combine(directory, "versions", snapshot.SnapshotId, "source.pdf");
        if (new FileInfo(path).Length > 128L * 1024 * 1024) throw new DocumentImportException("PdfTooLarge", "뷰어는 128MiB 이하 PDF를 지원합니다.");
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        if (DocumentHash.Bytes(bytes) != expectedFileHash) throw new DocumentImportException("SourceHashMismatch", "PDF를 읽는 동안 내용이 바뀌었습니다.");
        return new(snapshot, bytes);
    }

    private async Task<DocumentSnapshot> ReadSnapshotAsync(string directory, string documentId, string? id, CancellationToken token)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new DocumentImportException("InvalidSnapshot", "저장된 버전 ID가 올바르지 않습니다.");
        var versionDirectory = Path.Combine(directory, "versions", id!);
        var json = await File.ReadAllTextAsync(Path.Combine(versionDirectory, "manifest.json"), token).ConfigureAwait(false);
        var snapshot = JsonSerializer.Deserialize<DocumentSnapshot>(json, JsonOptions);
        if (snapshot is null || snapshot.DocumentId != documentId || snapshot.SnapshotId != id ||
            await DocumentHash.FileAsync(Path.Combine(versionDirectory, "source.pdf"), token).ConfigureAwait(false) != snapshot.FileSha256)
            throw new DocumentImportException("SnapshotIntegrityFailed", "등록된 PDF 또는 메타데이터 무결성 검증에 실패했습니다.");
        return snapshot;
    }

    private string DocumentDirectory(string documentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        // Hash raw ID bytes: identities differing only in whitespace must remain distinct.
        return Path.Combine(root, DocumentHash.Bytes(System.Text.Encoding.UTF8.GetBytes(documentId)));
    }

    private static async Task WriteJsonAsync<T>(string path, T value, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        await JsonSerializer.SerializeAsync(stream, value, JsonOptions, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
        stream.Flush(true);
    }

    private static void RecordFailure(string directory, DocumentRegistrationRequest request, string code)
    {
        try
        {
            // No source text, full source path or exception message goes into the journal.
            File.AppendAllText(Path.Combine(directory, "failures.jsonl"), JsonSerializer.Serialize(new
            {
                At = DateTimeOffset.UtcNow, request.DocumentId, request.Revision, Code = code
            }) + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

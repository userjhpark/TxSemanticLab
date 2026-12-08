using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Search;

/// <summary>Both engines are built into a new immutable generation before a shared pointer is replaced.</summary>
public sealed class DocumentSearchIndex
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string root;

    public DocumentSearchIndex(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        this.root = Path.GetFullPath(root);
    }

    public Task<SearchIndexBuildResult> RebuildAsync(IReadOnlyList<DocumentSnapshot> snapshots, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var copy = snapshots.ToArray();
        return Task.Run(() => Build(copy, cancellationToken), cancellationToken);
    }

    public Task<SearchIndexManifest> GetInfoAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Open(cancellationToken).Manifest, cancellationToken);

    private SearchIndexBuildResult Build(IReadOnlyList<DocumentSnapshot> snapshots, CancellationToken token)
    {
        var records = Prepare(snapshots, token);
        var fingerprint = Fingerprint(records);
        Directory.CreateDirectory(root);
        FileStream buildLock;
        try { buildLock = new FileStream(Path.Combine(root, ".build.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new SearchIndexException("IndexBusy", "다른 색인 갱신 작업이 진행 중입니다.", ex); }
        using var heldLock = buildLock;
        var id = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(root, ".staging-" + id);
        var pointerTemp = Path.Combine(root, "current." + id + ".tmp");
        try
        {
            Directory.CreateDirectory(staging);
            var watch = Stopwatch.StartNew();
            var sqliteVersion = SqliteSearchBackend.Build(staging, records, fingerprint, token);
            var sqliteTime = watch.Elapsed;
            watch.Restart();
            LuceneSearchBackend.Build(staging, records, fingerprint, token);
            var luceneTime = watch.Elapsed;
            var manifest = new SearchIndexManifest(1, id, DateTimeOffset.UtcNow, KoreanSearchText.Profile, fingerprint,
                records.Count, records.Count(r => r.Searchable), sqliteVersion, "4.8.0-beta00017",
                snapshots.Select(s => new IndexedDocument(s.DocumentId, s.SnapshotId, s.Revision, s.FileSha256, s.ParserVersion)).ToArray(),
                snapshots.SelectMany(s => s.Warnings).Distinct().ToArray());
            WriteJson(Path.Combine(staging, "corpus.json"), records);
            WriteJson(Path.Combine(staging, "manifest.json"), manifest);
            token.ThrowIfCancellationRequested();
            // Reopen both native indexes before publishing them.
            SqliteSearchBackend.Validate(staging, fingerprint, records.Count);
            LuceneSearchBackend.Validate(staging, fingerprint, records.Count);
            Directory.CreateDirectory(Path.Combine(root, "generations"));
            Directory.Move(staging, Path.Combine(root, "generations", id));
            WriteJson(pointerTemp, id);
            token.ThrowIfCancellationRequested();
            var pointer = Path.Combine(root, "current.json");
            if (File.Exists(pointer)) File.Replace(pointerTemp, pointer, null);
            else File.Move(pointerTemp, pointer);
            return new SearchIndexBuildResult(manifest, sqliteTime, luceneTime);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new SearchIndexException("IndexBuildFailed", "검색 색인 갱신에 실패했습니다. 마지막 정상 색인을 유지합니다.", ex);
        }
        finally
        {
            try
            {
                File.Delete(pointerTemp);
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal IndexGeneration Open(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var pointer = Path.Combine(root, "current.json");
        try
        {
            string? id;
            // Readers allow the writer to atomically replace this small pointer.
            using (var file = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                id = JsonSerializer.Deserialize<string>(file);
            if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("Invalid index generation identifier.");
            var directory = Path.Combine(root, "generations", id!);
            var manifest = JsonSerializer.Deserialize<SearchIndexManifest>(File.ReadAllText(Path.Combine(directory, "manifest.json")))!;
            var records = JsonSerializer.Deserialize<IndexRecord[]>(File.ReadAllText(Path.Combine(directory, "corpus.json")))!;
            if (manifest is null || records is null || manifest.SchemaVersion != 1 || manifest.GenerationId != id ||
                manifest.Profile != KoreanSearchText.Profile || records.Length != manifest.ChunkCount ||
                Fingerprint(records) != manifest.CorpusFingerprint)
                throw new InvalidDataException("Index metadata or corpus mismatch.");
            token.ThrowIfCancellationRequested();
            return new IndexGeneration(directory, manifest, records);
        }
        catch (FileNotFoundException ex) when (ex.FileName == pointer) { throw new SearchIndexException("IndexNotBuilt", "먼저 PDF 검색 색인을 생성하세요.", ex); }
        catch (DirectoryNotFoundException ex) when (!Directory.Exists(root)) { throw new SearchIndexException("IndexNotBuilt", "먼저 PDF 검색 색인을 생성하세요.", ex); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or SearchIndexException))
        {
            throw new SearchIndexException("IndexReadFailed", "검색 색인 메타데이터를 읽거나 검증하지 못했습니다.", ex);
        }
    }

    private static List<IndexRecord> Prepare(IReadOnlyList<DocumentSnapshot> snapshots, CancellationToken token)
    {
        if (snapshots.Count == 0 || snapshots.Select(s => s.DocumentId).Distinct().Count() != snapshots.Count)
            throw new SearchIndexException("InvalidCorpus", "문서별 현재 등록본을 하나씩 지정하세요.");
        var records = new List<IndexRecord>();
        foreach (var snapshot in snapshots)
        {
            var chunks = snapshot.Chunks.ToDictionary(c => c.ChunkId);
            foreach (var chunk in snapshot.Chunks)
            {
                token.ThrowIfCancellationRequested();
                if (chunk.DocumentId != snapshot.DocumentId || chunk.Revision != snapshot.Revision ||
                    chunk.FileName != snapshot.FileName || chunk.ContentHash != DocumentHash.Text(chunk.Content) ||
                    chunk.PageEnd > snapshot.Pages.Count || chunk.ParentChunkId is not null && !chunks.ContainsKey(chunk.ParentChunkId))
                    throw new SearchIndexException("InvalidCorpus", "청크의 출처·해시·부모 연결이 올바르지 않습니다.");
                var headings = new List<string>();
                var ancestor = chunk;
                var visited = new HashSet<string> { chunk.ChunkId };
                while (ancestor.ParentChunkId is not null)
                {
                    ancestor = chunks[ancestor.ParentChunkId];
                    if (!visited.Add(ancestor.ChunkId)) throw new SearchIndexException("InvalidCorpus", "청크 부모 연결이 순환합니다.");
                    if (ancestor.Kind is DocumentChunkKind.Chapter or DocumentChunkKind.Supplement)
                        headings.Add(ancestor.Content.Split('\n')[0]);
                }
                // All original chunks are indexed identically. Results use full articles/front matter
                // to avoid duplicated child hits and retain conditions, exceptions and page-spanning context.
                records.Add(new IndexRecord(DocumentHash.Bytes(Encoding.UTF8.GetBytes(chunk.ChunkId)), chunk,
                    chunk.Kind is DocumentChunkKind.Article or DocumentChunkKind.FrontMatter,
                    KoreanSearchText.IndexTokens(string.Join("\n", headings.Append(chunk.Content)))));
            }
        }
        if (!records.Any(r => r.Searchable)) throw new SearchIndexException("InvalidCorpus", "검색 가능한 조항 청크가 없습니다.");
        return records.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
    }

    private static string Fingerprint(IReadOnlyList<IndexRecord> records) => DocumentHash.Bytes(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(records)));
    private static void WriteJson<T>(string path, T value)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, value, JsonOptions);
        file.Flush(flushToDisk: true);
    }
}

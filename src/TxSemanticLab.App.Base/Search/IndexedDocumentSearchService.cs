using System.Diagnostics;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Search;

public abstract class IndexedDocumentSearchService : IDocumentSearchService
{
    private readonly DocumentSearchIndex index;
    private readonly IDocumentRegistry? registry;
    protected IndexedDocumentSearchService(DocumentSearchIndex index, IDocumentRegistry? registry)
    {
        this.index = index ?? throw new ArgumentNullException(nameof(index));
        this.registry = registry;
    }

    public abstract SearchEngine Engine { get; }

    public async Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default) =>
        (await SearchDetailedAsync(request, cancellationToken).ConfigureAwait(false)).Results;

    public Task<SearchExecution> SearchDetailedAsync(QueryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var watch = Stopwatch.StartNew();
        return Task.Run(() =>
        {
            var terms = KoreanSearchText.QueryTokens(request.Question);
            var generation = index.Open(cancellationToken);
            if (registry is not null)
            {
                foreach (var document in generation.Manifest.Documents)
                {
                    var current = registry.LoadCurrentAsync(document.DocumentId, cancellationToken).GetAwaiter().GetResult();
                    if (current?.SnapshotId != document.SnapshotId)
                        throw new SearchIndexException("StaleIndex", "문서 등록본이 변경되었습니다. 검색 색인을 갱신하세요.");
                }
            }
            try
            {
                var nativeWatch = Stopwatch.StartNew();
                var matches = Engine == SearchEngine.SQLite
                    ? SqliteSearchBackend.Search(generation, terms, cancellationToken)
                    : LuceneSearchBackend.Search(generation, terms, cancellationToken);
                var nativeTime = nativeWatch.Elapsed;
                cancellationToken.ThrowIfCancellationRequested();
                var records = generation.Records.ToDictionary(r => r.Id, StringComparer.Ordinal);
                var evidence = matches.Select((match, i) =>
                {
                    if (!records.TryGetValue(match.RecordId, out var record) || !record.Searchable)
                        throw new InvalidDataException("Search result provenance mismatch.");
                    var chunk = record.Chunk;
                    return new Evidence("P" + (i + 1).ToString("D2"), chunk.Content,
                        new SourceReference(chunk.DocumentId, chunk.Revision, chunk.ProvisionId, chunk.FileName, chunk.PageStart, chunk.PageEnd),
                        generation.Manifest.Warnings);
                }).ToArray();
                return new SearchExecution(Engine, generation.Manifest, evidence, watch.Elapsed, nativeTime);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is not (OutOfMemoryException or SearchIndexException))
            {
                throw new SearchIndexException("NativeSearchFailed", "선택한 검색 엔진에서 조회하지 못했습니다. 다른 엔진으로 자동 대체하지 않습니다.", ex);
            }
        }, cancellationToken);
    }
}

public sealed class SqliteDocumentSearchService : IndexedDocumentSearchService
{
    public SqliteDocumentSearchService(DocumentSearchIndex index, IDocumentRegistry? registry = null) : base(index, registry) { }
    public override SearchEngine Engine => SearchEngine.SQLite;
}

public sealed class LuceneDocumentSearchService : IndexedDocumentSearchService
{
    public LuceneDocumentSearchService(DocumentSearchIndex index, IDocumentRegistry? registry = null) : base(index, registry) { }
    public override SearchEngine Engine => SearchEngine.Lucene;
}

public sealed class ConfiguredDocumentSearchService : IDocumentSearchService
{
    private readonly IDocumentSearchService sqlite;
    private readonly IDocumentSearchService lucene;
    public ConfiguredDocumentSearchService(IDocumentSearchService sqlite, IDocumentSearchService lucene)
    {
        this.sqlite = sqlite ?? throw new ArgumentNullException(nameof(sqlite));
        this.lucene = lucene ?? throw new ArgumentNullException(nameof(lucene));
    }

    public Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return (request.Options.Search == SearchEngine.SQLite ? sqlite : lucene).SearchAsync(request, cancellationToken);
    }
}

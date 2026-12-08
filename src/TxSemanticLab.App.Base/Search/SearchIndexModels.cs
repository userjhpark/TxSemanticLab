using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Search;

public sealed class SearchIndexException : Exception
{
    public SearchIndexException(string code, string message, Exception? innerException = null) : base(message, innerException) => Code = code;
    public string Code { get; }
}

public sealed record IndexedDocument(string DocumentId, string SnapshotId, string Revision, string FileSha256, string ParserVersion);
public sealed record SearchIndexManifest(int SchemaVersion, string GenerationId, DateTimeOffset CreatedAt,
    string Profile, string CorpusFingerprint, int ChunkCount, int ResultUnitCount, string SqliteVersion,
    string LuceneVersion, IReadOnlyList<IndexedDocument> Documents, IReadOnlyList<string> Warnings);
public sealed record SearchIndexBuildResult(SearchIndexManifest Manifest, TimeSpan SqliteBuildTime, TimeSpan LuceneBuildTime);
public sealed record SearchExecution(SearchEngine Engine, SearchIndexManifest Index, IReadOnlyList<Evidence> Results,
    TimeSpan TotalTime, TimeSpan NativeSearchTime);

internal sealed record IndexRecord(string Id, DocumentChunk Chunk, bool Searchable, string Tokens);
internal sealed record IndexGeneration(string Directory, SearchIndexManifest Manifest, IReadOnlyList<IndexRecord> Records);
internal sealed record NativeMatch(string RecordId, double Score);

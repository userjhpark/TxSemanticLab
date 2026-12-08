using Microsoft.Data.Sqlite;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Search;

[TestClass]
public sealed class SearchEngineTests
{
    private string directory = null!;
    private DocumentSearchIndex index = null!;

    [TestInitialize]
    public void Initialize()
    {
        directory = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        index = new DocumentSearchIndex(directory);
    }

    [TestCleanup]
    public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

    private IndexedDocumentSearchService Engine(SearchEngine engine, IDocumentRegistry? registry = null) =>
        engine == SearchEngine.SQLite ? new SqliteDocumentSearchService(index, registry) : new LuceneDocumentSearchService(index, registry);

    internal static DocumentSnapshot Snapshot(string documentId = "synthetic-a", string revision = "Rev.1", string? text = null) =>
        new ProvisionChunker().Build(documentId, revision, "synthetic.pdf", Guid.NewGuid().ToString("N"), null, "synthetic-file-hash", "synthetic-extractor",
            [new(1, text ?? "제1장 가상 규정\n제1조 (청록 휴가)\n① 신청한 경우에만 유급이다.\n1. 청록 사건은 4일이다."),
             new(2, "사전에 승인을 받아야 한다.\n② 예외는 별도 검토한다.\n제2조 (보라 보상)\n보라색 보상은 별도다.\n제3조 (Alpha)\nalpha beta gamma.")]);

    private static QueryRequest Request(string text, SearchEngine engine = SearchEngine.SQLite) => new(text, new AppSettings(search: engine));

    [TestMethod]
    [DataRow(SearchEngine.SQLite)]
    [DataRow(SearchEngine.Lucene)]
    public async Task RealEngine_SearchesShortAndSpacingVariants_AndReturnsFullArticleAndPages(SearchEngine engine)
    {
        var snapshot = Snapshot();
        var built = await index.RebuildAsync([snapshot]);
        Assert.AreEqual(snapshot.Chunks.Count, built.Manifest.ChunkCount);
        var service = Engine(engine);
        foreach (var query in new[] { "청록", "청록 사건", "청록사건", "청록 휴가", "청록휴가" })
        {
            var result = await service.SearchDetailedAsync(Request(query, engine));
            Assert.HasCount(1, result.Results);
            Assert.AreEqual(built.Manifest.CorpusFingerprint, result.Index.CorpusFingerprint);
            var hit = result.Results[0];
            Assert.AreEqual("P01", hit.Id);
            Assert.AreEqual("synthetic-a/main/article/1", hit.Source.ProvisionId);
            Assert.AreEqual("Rev.1", hit.Source.Revision);
            Assert.AreEqual("synthetic.pdf", hit.Source.FileName);
            Assert.AreEqual(1, hit.Source.PageStart);
            Assert.AreEqual(2, hit.Source.PageEnd);
            StringAssert.Contains(hit.Content, "신청한 경우에만 유급");
            StringAssert.Contains(hit.Content, "예외는 별도 검토");
            StringAssert.Contains(hit.Content, "사전에 승인을");
            CollectionAssert.AreEquivalent(snapshot.Warnings.ToArray(), hit.Warnings.ToArray());
        }
        Assert.IsEmpty(await service.SearchAsync(Request("검색불가능단어", engine)));
        Assert.HasCount(1, await service.SearchAsync(Request("alpha", engine)));
    }

    [TestMethod]
    [DataRow(SearchEngine.SQLite)]
    [DataRow(SearchEngine.Lucene)]
    public async Task MissingIndex_IsAnError_AndQuerySyntaxIsTreatedAsLiteralText(SearchEngine engine)
    {
        var service = Engine(engine);
        var missing = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => service.SearchAsync(Request("청록", engine)));
        Assert.AreEqual("IndexNotBuilt", missing.Code);
        await index.RebuildAsync([Snapshot()]);
        Assert.IsEmpty(await service.SearchAsync(Request("청록\" OR \"impossible", engine)));
        Assert.IsEmpty(await service.SearchAsync(Request("alpha OR beta", engine)));
        var shortQuery = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => service.SearchAsync(Request("가", engine)));
        Assert.AreEqual("NoQueryTokens", shortQuery.Code);
        var tooLong = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => service.SearchAsync(Request(new string('가', 257), engine)));
        Assert.AreEqual("QueryTooLong", tooLong.Code);
    }

    [TestMethod]
    public async Task ReopenedEngines_UseSamePersistedCorpus_AndExcludeRemovedDocumentsAfterRebuild()
    {
        var first = Snapshot();
        var second = Snapshot("synthetic-b", text: "제1조 (마젠타)\n마젠타는 다른 문서다.");
        var built = await index.RebuildAsync([first, second]);
        index = new DocumentSearchIndex(directory);
        Assert.AreEqual(built.Manifest.CorpusFingerprint, (await index.GetInfoAsync()).CorpusFingerprint);
        foreach (var engine in Enum.GetValues<SearchEngine>())
        {
            var hits = await Engine(engine).SearchAsync(Request("마젠타", engine));
            Assert.HasCount(1, hits);
            Assert.AreEqual("synthetic-b", hits[0].Source.DocumentId);
        }
        var changed = Snapshot(revision: "Rev.2", text: "제1조 (주황 보상)\n주황 보상은 새로운 규정이다.");
        await index.RebuildAsync([changed]);
        foreach (var engine in Enum.GetValues<SearchEngine>())
        {
            Assert.IsEmpty(await Engine(engine).SearchAsync(Request("청록", engine)));
            Assert.IsEmpty(await Engine(engine).SearchAsync(Request("마젠타", engine)));
            Assert.AreEqual("Rev.2", (await Engine(engine).SearchAsync(Request("주황", engine)))[0].Source.Revision);
        }
    }

    [TestMethod]
    public async Task FailedPointerCommit_AndInvalidCorpus_LeaveBothPreviousIndexesUsable()
    {
        var original = Snapshot();
        var first = await index.RebuildAsync([original]);
        var changed = Snapshot(revision: "Rev.2", text: "제1조 (주황)\n새로운 규정");
        using (var pointerLock = new FileStream(Path.Combine(directory, "current.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => index.RebuildAsync([changed]));
            Assert.AreEqual("IndexBuildFailed", failure.Code);
        }
        var invalid = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => index.RebuildAsync([original, changed]));
        Assert.AreEqual("InvalidCorpus", invalid.Code);
        Assert.AreEqual(first.Manifest.GenerationId, (await index.GetInfoAsync()).GenerationId);
        foreach (var engine in Enum.GetValues<SearchEngine>()) Assert.HasCount(1, await Engine(engine).SearchAsync(Request("청록", engine)));
        Assert.IsEmpty(Directory.GetDirectories(directory, ".staging-*"));
        Assert.IsEmpty(Directory.GetFiles(directory, "*.tmp"));
    }

    [TestMethod]
    public async Task Cancellation_IsPropagated_ForBothEnginesAndIndexBuild()
    {
        await index.RebuildAsync([Snapshot()]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => index.RebuildAsync([Snapshot()], cancellation.Token));
        foreach (var engine in Enum.GetValues<SearchEngine>())
            await Assert.ThrowsAsync<OperationCanceledException>(() => Engine(engine).SearchAsync(Request("청록", engine), cancellation.Token));
    }

    [TestMethod]
    public async Task NativeIndexMismatch_IsReported_WithoutFallbackToTheOtherEngine()
    {
        var built = await index.RebuildAsync([Snapshot()]);
        var database = Path.Combine(directory, "generations", built.Manifest.GenerationId, "sqlite.db");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE metadata SET fingerprint='wrong';";
            command.ExecuteNonQuery();
        }
        var failure = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => Engine(SearchEngine.SQLite).SearchAsync(Request("청록")));
        Assert.AreEqual("NativeSearchFailed", failure.Code);
        Assert.HasCount(1, await Engine(SearchEngine.Lucene).SearchAsync(Request("청록")));
    }

    [TestMethod]
    public async Task StaleRegisteredVersion_IsRejected_UntilIndexesAreRebuilt()
    {
        var registry = new SnapshotRegistry { Current = Snapshot() };
        await index.RebuildAsync([registry.Current]);
        registry.Current = Snapshot(revision: "Rev.2");
        foreach (var engine in Enum.GetValues<SearchEngine>())
        {
            var failure = await Assert.ThrowsExactlyAsync<SearchIndexException>(() => Engine(engine, registry).SearchAsync(Request("청록", engine)));
            Assert.AreEqual("StaleIndex", failure.Code);
        }
        await index.RebuildAsync([registry.Current]);
        Assert.AreEqual("Rev.2", (await Engine(SearchEngine.SQLite, registry).SearchAsync(Request("청록")))[0].Source.Revision);
    }

    [TestMethod]
    public async Task SettingsSnapshot_SelectsExactlyOneEngine_AndPassesCancellation()
    {
        var sqlite = new RecordingSearch();
        var lucene = new RecordingSearch();
        var router = new ConfiguredDocumentSearchService(sqlite, lucene);
        using var cancellation = new CancellationTokenSource();
        await router.SearchAsync(Request("청록", SearchEngine.Lucene), cancellation.Token);
        Assert.AreEqual(0, sqlite.Calls);
        Assert.AreEqual(1, lucene.Calls);
        Assert.AreEqual(cancellation.Token, lucene.LastToken);
        await router.SearchAsync(Request("청록"));
        Assert.AreEqual(1, sqlite.Calls);
        Assert.AreEqual(1, lucene.Calls);
        var services = ApplicationServices.CreateDefault(Path.Combine(directory, "Config", "settings.json"),
            Path.Combine(directory, "Data", "Documents"), Path.Combine(directory, "Data", "Index"));
        Assert.IsNotNull(services.DocumentSearch);
        Assert.IsNotNull(services.SearchIndexes);
    }

    [TestMethod]
    public void SharedTokens_NormalizeUnicode_AndKeepMatchingPolicyIdentical()
    {
        Assert.AreEqual(KoreanSearchText.IndexTokens("청록 휴가"), KoreanSearchText.IndexTokens("청록휴가"));
        Assert.AreEqual(KoreanSearchText.IndexTokens("가나다"), KoreanSearchText.IndexTokens("가나다"));
        var indexTokens = KoreanSearchText.IndexTokens("청록 휴가는 신청이 필요하다.").Split(' ').ToHashSet();
        Assert.IsTrue(KoreanSearchText.QueryTokens("청록 휴가").All(indexTokens.Contains));
        Assert.IsFalse(KoreanSearchText.IndexTokens("신청").Equals(KoreanSearchText.IndexTokens("솟청"), StringComparison.Ordinal));
    }

    private sealed class RecordingSearch : IDocumentSearchService
    {
        public int Calls { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastToken = cancellationToken;
            return Task.FromResult<IReadOnlyList<Evidence>>([]);
        }
    }

    private sealed class SnapshotRegistry : IDocumentRegistry
    {
        public DocumentSnapshot Current { get; set; } = null!;
        public Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default) => Task.FromResult<DocumentSnapshot?>(Current);
        public Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

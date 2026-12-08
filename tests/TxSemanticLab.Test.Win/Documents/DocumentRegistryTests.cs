using System.Text;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Documents;

[TestClass]
public sealed class DocumentRegistryTests
{
    private string directory = null!;
    private string pdf = null!;
    private string data = null!;
    private StubExtractor extractor = null!;
    private FileDocumentRegistry registry = null!;

    [TestInitialize]
    public void Initialize()
    {
        directory = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        pdf = Path.Combine(directory, "synthetic.pdf");
        data = Path.Combine(directory, "Data");
        File.WriteAllText(pdf, "synthetic input bytes, not a real PDF; the extractor is injected");
        extractor = new StubExtractor();
        registry = new FileDocumentRegistry(data, extractor, new ProvisionChunker());
    }

    [TestCleanup]
    public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

    private Task<DocumentRegistrationResult> Register(string revision = "Rev.1", CancellationToken token = default) =>
        registry.RegisterAsync(new("synthetic-document", revision, pdf), token);

    [TestMethod]
    public async Task Registration_ReloadsAcrossInstances_AndReusesUnchangedVersion()
    {
        var first = await Register();
        var nextRegistry = new FileDocumentRegistry(data, extractor, new ProvisionChunker());
        var loaded = await nextRegistry.LoadCurrentAsync("synthetic-document");
        Assert.IsNotNull(loaded);
        Assert.AreEqual(first.Snapshot.SnapshotId, loaded.SnapshotId);
        Assert.AreEqual(await DocumentHash.FileAsync(pdf), loaded.FileSha256);
        Assert.IsFalse(first.Reused);
        var repeat = await Register();
        Assert.IsTrue(repeat.Reused);
        Assert.IsFalse(repeat.Changes.RequiresRebuild);
        Assert.AreEqual(1, extractor.Calls);
        Assert.HasCount(1, await registry.ListVersionsAsync("synthetic-document"));
        Assert.IsNull(await registry.LoadCurrentAsync("unregistered"));
    }

    [TestMethod]
    public async Task ChangedFileBytes_WithoutChangedContent_AreDistinctFromContentAndRevisionChanges()
    {
        var first = await Register();
        await File.AppendAllTextAsync(pdf, " different PDF metadata");
        var metadata = await Register();
        Assert.IsTrue(metadata.Changes.FileChanged);
        Assert.IsFalse(metadata.Changes.RevisionChanged);
        Assert.IsEmpty(metadata.Changes.Changed);
        Assert.IsEmpty(metadata.Changes.Added);
        Assert.IsEmpty(metadata.Changes.Removed);
        Assert.AreNotEqual(first.Snapshot.FileSha256, metadata.Snapshot.FileSha256);
        var revision = await Register("Rev.2");
        Assert.IsTrue(revision.Changes.RevisionChanged);
        Assert.IsFalse(revision.Changes.FileChanged);
        Assert.IsEmpty(revision.Changes.Changed);
        Assert.HasCount(3, await registry.ListVersionsAsync("synthetic-document"));
    }

    [TestMethod]
    public async Task ChangedRemovedAndAddedProvisions_AreDetected_WithStableIdentityAndRetainedHistory()
    {
        var first = await Register();
        extractor.Text = "제1장 일반\n제1조 (가상 규정)\n① 가상 휴가는 5일이다.\n제3조 (신규 가상)\n새로운 규정";
        await File.AppendAllTextAsync(pdf, " revised text bytes");
        var changed = await Register("Rev.2");
        Assert.Contains("synthetic-document/main/article/1", changed.Changes.Changed);
        Assert.Contains("synthetic-document/main/article/2", changed.Changes.Removed);
        Assert.Contains("synthetic-document/main/article/3", changed.Changes.Added);
        Assert.AreEqual(first.Snapshot.SnapshotId, changed.Snapshot.PreviousSnapshotId);
        var versions = await registry.ListVersionsAsync("synthetic-document");
        Assert.HasCount(2, versions);
        Assert.AreEqual(first.Snapshot.FileSha256, versions[1].FileSha256);
        var before = versions[1].Chunks.Single(c => c.ProvisionId.EndsWith("/main/article/1", StringComparison.Ordinal));
        var after = versions[0].Chunks.Single(c => c.ProvisionId == before.ProvisionId);
        Assert.AreNotEqual(before.ChunkId, after.ChunkId);
        StringAssert.Contains(before.Content, "4일");
        StringAssert.Contains(after.Content, "5일");
    }

    [TestMethod]
    public async Task ParserVersionChange_ReprocessesUnchangedPdf_AndSignalsRebuild()
    {
        await Register();
        extractor.Version = "synthetic-v2";
        var reprocessed = await Register();
        Assert.IsFalse(reprocessed.Reused);
        Assert.IsTrue(reprocessed.Changes.ParserChanged);
        Assert.IsTrue(reprocessed.Changes.RequiresRebuild);
        Assert.IsFalse(reprocessed.Changes.FileChanged);
        Assert.IsEmpty(reprocessed.Changes.Changed);
        Assert.AreEqual(2, extractor.Calls);
    }

    [TestMethod]
    public async Task ChangedBodySelectionPolicy_ForcesReparse_EvenWhenResolvedPageIsTheSame()
    {
        await Register();
        var explicitBody = await registry.RegisterAsync(new("synthetic-document", "Rev.1", pdf, 1));
        Assert.IsFalse(explicitBody.Reused);
        Assert.IsTrue(explicitBody.Changes.ParserChanged);
        var automatic = await Register();
        Assert.IsFalse(automatic.Reused);
        Assert.IsTrue(automatic.Changes.ParserChanged);
        Assert.AreEqual(3, extractor.Calls);
    }

    [TestMethod]
    public async Task ExtractionFailure_RecordsError_AndPreservesCurrentAndHistory()
    {
        var first = await Register();
        extractor.Failure = new DocumentImportException("SyntheticExtractionFailure", "Synthetic error");
        await File.AppendAllTextAsync(pdf, " corrupt bytes");
        var error = await Assert.ThrowsExactlyAsync<DocumentImportException>(() => Register("Rev.2"));
        Assert.AreEqual("SyntheticExtractionFailure", error.Code);
        Assert.AreEqual(first.Snapshot.SnapshotId, (await registry.LoadCurrentAsync("synthetic-document"))!.SnapshotId);
        Assert.HasCount(1, await registry.ListVersionsAsync("synthetic-document"));
        var journal = Directory.GetFiles(data, "failures.jsonl", SearchOption.AllDirectories).Single();
        StringAssert.Contains(await File.ReadAllTextAsync(journal), "SyntheticExtractionFailure");
        Assert.IsEmpty(Directory.GetDirectories(data, ".staging-*", SearchOption.AllDirectories));
    }

    [TestMethod]
    public async Task CancelledImport_AndFailedPointerCommit_DoNotReplaceLastGoodSnapshot()
    {
        var first = await Register();
        using var cancellation = new CancellationTokenSource();
        extractor.OnExtract = () => cancellation.Cancel();
        await File.AppendAllTextAsync(pdf, " revision");
        await Assert.ThrowsAsync<OperationCanceledException>(() => Register("Rev.2", cancellation.Token));
        extractor.OnExtract = null;
        var pointer = Directory.GetFiles(data, "current.json", SearchOption.AllDirectories).Single();
        using (var locked = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsExactlyAsync<DocumentImportException>(() => Register("Rev.2"));
        Assert.AreEqual(first.Snapshot.SnapshotId, (await registry.LoadCurrentAsync("synthetic-document"))!.SnapshotId);
        Assert.HasCount(1, await registry.ListVersionsAsync("synthetic-document"));
        Assert.IsEmpty(Directory.GetFiles(data, "*.tmp", SearchOption.AllDirectories));
    }

    [TestMethod]
    public async Task DifferentDocumentIds_AreIsolated_AndTamperedStoredPdfIsRejected()
    {
        var first = await Register();
        var second = await registry.RegisterAsync(new("another-document", "Rev.1", pdf));
        Assert.AreNotEqual(first.Snapshot.DocumentId, second.Snapshot.DocumentId);
        Assert.IsFalse(first.Snapshot.Chunks.Select(c => c.ProvisionId).Intersect(second.Snapshot.Chunks.Select(c => c.ProvisionId)).Any());
        var stored = Directory.GetFiles(data, "manifest.json", SearchOption.AllDirectories)
            .Single(path => path.Contains(first.Snapshot.SnapshotId, StringComparison.Ordinal));
        await File.AppendAllTextAsync(Path.Combine(Path.GetDirectoryName(stored)!, "source.pdf"), "tampering");
        var error = await Assert.ThrowsExactlyAsync<DocumentImportException>(() => registry.LoadCurrentAsync("synthetic-document"));
        Assert.AreEqual("SnapshotIntegrityFailed", error.Code);
        Assert.IsNotNull(await registry.LoadCurrentAsync("another-document"));
    }

    [TestMethod]
    public void RealExtractor_RejectsCorruptPdf_AndDefaultCompositionRegistersDocumentService()
    {
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes("not a PDF"));
        var failure = Assert.ThrowsExactly<DocumentImportException>(() => new PdfPigTextExtractor().Extract(invalid));
        Assert.AreEqual("PdfExtractionFailed", failure.Code);
        var services = ApplicationServices.CreateDefault(Path.Combine(directory, "Config", "settings.json"), data);
        Assert.IsNotNull(services.Documents);
        Assert.IsFalse(Directory.Exists(data));
    }

    private sealed class StubExtractor : IPdfTextExtractor
    {
        public string Version { get; set; } = "synthetic-v1";
        public string Text { get; set; } = "제1장 일반\n제1조 (가상 규정)\n① 가상 휴가는 4일이다.\n제2조 (다른 가상 규정)\n가상 내용";
        public int Calls { get; private set; }
        public Exception? Failure { get; set; }
        public Action? OnExtract { get; set; }
        public IReadOnlyList<PdfPageText> Extract(Stream pdf, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Failure is not null) throw Failure;
            OnExtract?.Invoke();
            return [new PdfPageText(1, Text)];
        }
    }
}

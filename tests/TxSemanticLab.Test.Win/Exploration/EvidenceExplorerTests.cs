using System.Text;
using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Exploration;

[TestClass]
public sealed class EvidenceExplorerTests
{
    [TestMethod]
    public async Task BoundSources_ActualApprovedGraphAndExecutedSparql_AgreeWithQuestion()
    {
        using var f = new Fixture(); var result = await f.Create();
        Assert.HasCount(2, result.EvidenceBindings);
        Assert.AreEqual(f.Document.SnapshotId, result.EvidenceBindings[0].SnapshotId);
        Assert.IsTrue(result.RdfTrace!.Executed); StringAssert.Contains(result.RdfTrace.Sparql, "SELECT");
        Assert.AreEqual("rules-by-provision-v1", result.RdfTrace.TemplateId);
        var inspection = await f.Explorer.InspectAsync(result, "R01");
        Assert.IsNotNull(inspection.Rdf); Assert.IsFalse(inspection.IsHistoricalPdf);
        Assert.AreEqual(inspection.Evidence.RdfSource.RuleUri, inspection.Rdf.RuleUri);
        Assert.IsTrue(inspection.Rdf.Nodes.Any(n => n.Id == inspection.Rdf.RuleUri));
        Assert.IsTrue(inspection.Rdf.Edges.Any(e => e.From == inspection.Rdf.RuleUri && e.Predicate == RdfVocabulary.Namespace + "source"));
        Assert.IsFalse(inspection.Rdf.Nodes.Any(n => n.Label.Contains("미승인", StringComparison.Ordinal)));
        Assert.IsTrue(inspection.Rdf.Rows.All(r => r.RdfSource.RuleId == "approved"));
        StringAssert.Contains(inspection.Rdf.Sparql, "SELECT");
    }

    [TestMethod]
    public async Task HistoricalPdfUsesExactSnapshot_EvenSameFilenameAndRevision_WhileStaleRdfIsBlocked()
    {
        using var f = new Fixture(); var result = await f.Create();
        await File.AppendAllTextAsync(f.Input, "\nchanged bytes only");
        var next = (await f.Registry.RegisterAsync(new(f.Scope.DocumentId, f.Document.Revision, f.Input, 1))).Snapshot;
        Assert.AreNotEqual(f.Document.SnapshotId, next.SnapshotId);
        var old = await f.Explorer.InspectAsync(result, "P01");
        Assert.IsTrue(old.IsHistoricalPdf); Assert.AreEqual(f.Document.SnapshotId, old.Pdf.Snapshot.SnapshotId);
        Assert.AreEqual(f.Document.FileSha256, DocumentHash.Bytes(old.Pdf.Bytes));
        await Assert.ThrowsExactlyAsync<RdfDataException>(() => f.Explorer.InspectAsync(result, "R01"));
    }

    [TestMethod]
    [DataRow("P99")]
    [DataRow("R99")]
    [DataRow("../../source.pdf")]
    public async Task UnknownOrPathLikeIdsCannotNavigate(string id)
    {
        using var f = new Fixture(); var result = await f.Create();
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => f.Explorer.InspectAsync(result, id));
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => f.Explorer.InspectAsync(result with { EvidenceBindings = [] }, "P01"));
    }

    [TestMethod]
    [DataRow("file")]
    [DataRow("page")]
    [DataRow("text")]
    public async Task ForgedAdoptedMetadataCannotOpenDifferentPdfOrPage(string change)
    {
        using var f = new Fixture(); var result = await f.Create();
        var original = result.Pdf.Evidence.Single(); var s = original.Source;
        var forged = new Evidence("P01", change == "text" ? "위조 본문" : original.Content,
            new(s.DocumentId, s.Revision, s.ProvisionId, change == "file" ? "wrong.pdf" : s.FileName,
                change == "page" ? s.PageEnd + 10 : s.PageStart, change == "page" ? s.PageEnd + 10 : s.PageEnd));
        var combined = new QueryAnswer(AnswerKind.Integrated, EvidenceStatus.Partial, "", [new("P01", forged.Content)], [forged], []);
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => f.Explorer.InspectAsync(result with { Integrated = combined }, "P01"));
    }

    [TestMethod]
    public async Task GraphSourceClickRechecksApproval_AndRejectsInjectedNodes()
    {
        using var f = new Fixture(); var result = await f.Create();
        var inspected = await f.Explorer.InspectAsync(result, "R01");
        var node = inspected.Rdf!.Nodes.First(n => n.PdfSource is not null);
        var pdf = await f.Explorer.ReadGraphSourceAsync(node, inspected);
        Assert.AreEqual(f.Document.FileSha256, DocumentHash.Bytes(pdf.Bytes));
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => f.Explorer.ReadGraphSourceAsync(node with { Id = "urn:injected" }, inspected));
        var approved = (await f.Workflow.GetStateAsync(f.Scope.DatasetId)).Candidates.Single(c => c.Draft.RuleId == "approved");
        await f.Workflow.InvalidateAsync(f.Scope.DatasetId, approved.Draft.RuleId, approved.Version, "synthetic", "test revocation");
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => f.Explorer.ReadGraphSourceAsync(node, inspected));
        await Assert.ThrowsExactlyAsync<RdfDataException>(() => f.Explorer.InspectAsync(result, "R01"));
    }

    [TestMethod]
    public async Task CorruptStoredPdfIsRejected_AndSnapshotPathTraversalIsRejected()
    {
        using var f = new Fixture(); var result = await f.Create();
        await Assert.ThrowsExactlyAsync<DocumentImportException>(() => f.Registry.ReadSnapshotPdfAsync(f.Scope.DocumentId, "../outside", f.Document.FileSha256));
        var path = Path.Combine(f.Root, "Data", "Documents", DocumentHash.Bytes(Encoding.UTF8.GetBytes(f.Scope.DocumentId)), "versions", f.Document.SnapshotId, "source.pdf");
        await File.WriteAllTextAsync(path, "corrupted stored copy");
        await Assert.ThrowsExactlyAsync<DocumentImportException>(() => f.Explorer.InspectAsync(result, "P01"));
    }

    [TestMethod]
    public async Task CancellationPropagates_AndCannotLeaveAnInspectionResult()
    {
        using var f = new Fixture(); var result = await f.Create();
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => f.Explorer.InspectAsync(result, "P01", canceled.Token));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        internal string Input => Path.Combine(Root, "synthetic.pdf");
        internal readonly QueryScope Scope = new("synthetic-explorer", "synthetic-document");
        internal readonly FileDocumentRegistry Registry;
        internal readonly RdfApprovalWorkflow Workflow;
        internal readonly EvidenceExplorerService Explorer;
        internal DocumentSnapshot Document = null!;
        internal Fixture()
        {
            Directory.CreateDirectory(Root);
            Registry = new(Path.Combine(Root, "Data", "Documents"), new TextFixture(), new ProvisionChunker());
            Workflow = new(Path.Combine(Root, "Data", "Workflow"), Registry); Explorer = new(Registry, Registry, Workflow);
        }
        internal async Task<QueryExecution> Create()
        {
            await File.WriteAllTextAsync(Input, "%PDF-1.4 synthetic bytes, metadata-only test; not a PDFium fixture.");
            Document = (await Registry.RegisterAsync(new(Scope.DocumentId, "Rev.1", Input, 1))).Snapshot;
            var chunk = Document.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == 1);
            RdfRuleDraft Draft(string id, string text) => new(id, text, [new(Document.DocumentId, Document.SnapshotId, Document.Revision,
                chunk.ProvisionId, Document.FileName, chunk.PageStart, chunk.PageEnd, Document.FileSha256, chunk.ContentHash)]);
            var path = Path.Combine(Root, "candidates.json");
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new CandidateJson(1, [Draft("approved", "합성 휴가 5일"), Draft("pending", "미승인 내용")])));
            await Workflow.ImportCandidatesAsync(Scope.DatasetId, path, "synthetic", "test only");
            var state = await Workflow.BeginReviewAsync(Scope.DatasetId, "approved", 1, "synthetic", "test only");
            var candidate = state.Candidates.Single(c => c.Draft.RuleId == "approved");
            await Workflow.DecideAsync(Scope.DatasetId, "approved", candidate.Version, candidate.ReviewDigest!, RuleReviewDecision.Approve, "synthetic", "test only");
            var index = new DocumentSearchIndex(Path.Combine(Root, "Data", "Index")); await index.RebuildAsync([Document]);
            return await new QueryOrchestrator(new SqliteDocumentSearchService(index, Registry), new ApprovedRdfQueryService(Workflow), new Model(), Registry, Workflow)
                .ExecuteAsync(new("제1조 합성 휴가", new AppSettings()), Scope);
        }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    private sealed class TextFixture : IPdfTextExtractor
    {
        public string Version => "synthetic-explorer-metadata";
        public IReadOnlyList<PdfPageText> Extract(Stream pdf, CancellationToken cancellationToken = default) =>
            [new(1, "제1장 합성 규정\n제1조 (합성 휴가)\n합성 휴가 5일"), new(2, "신청과 승인이 필요하다.\n제2조 (합성 예외)\n별도 검토")];
    }
    private sealed class Model : ILlmService
    {
        public Task<string> GenerateAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default)
        {
            if (prompt.StartsWith("Extract", StringComparison.Ordinal)) return Task.FromResult("{\"keywords\":[\"합성\"]}");
            if (prompt.StartsWith("Choose", StringComparison.Ordinal)) return Task.FromResult("{\"articleNumber\":1}");
            using var json = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]);
            var row = json.RootElement.GetProperty("evidence")[0];
            return Task.FromResult(JsonSerializer.Serialize(new { claims = new[] { new { evidenceId = row.GetProperty("id").GetString(), passageId = "S01" } } }));
        }
    }
}

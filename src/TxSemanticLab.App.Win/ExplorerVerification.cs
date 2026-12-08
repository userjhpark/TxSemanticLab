using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.App.Win.Forms;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Core;

namespace TxSemanticLab.App.Win;

internal static class ExplorerVerification
{
    internal static int Run(string[] args)
    {
        if (args.Length < 2) return 2;
        var root = Path.GetFullPath(args[1]); if (root.StartsWith(@"\\", StringComparison.Ordinal)) return 2;
        Directory.CreateDirectory(root);
        string? Option(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var originalPdf = Option("--pdf-path"); var isPrivate = originalPdf is not null;
        var checks = new List<string>(); var keep = args.Contains("--keep-open", StringComparer.Ordinal) && !isPrivate;
        var (registry, workflow, explorer, query, scope, snapshot) = Prepare(root, originalPdf, Option("--body-start")).GetAwaiter().GetResult();
        string? copied = null;
        var session = new QuerySession(query.ExecuteAsync);
        using var form = new MainForm(session, new JsonSettingsStore(Path.Combine(root, "Config", "settings.json")), new(),
            scope.DocumentId, scope.DatasetId, "근거 탐색 검증 · " + (isPrivate ? "로컬 비공개 자료" : "합성 자료"), explorer, text => copied = text);
        form.Text = "TxSemanticLab · 근거 탐색 검증 · " + (isPrivate ? "로컬 자료" : "합성 자료");
        if (isPrivate) { form.Opacity = 0; form.ShowInTaskbar = false; }
        var exit = 1;
        form.Shown += async (_, _) =>
        {
            try
            {
                void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException(name); checks.Add(name); }
                var question = isPrivate ? "제50조 원문 확인\n선택한 질문 원문 복사 검증" : "제1조 원문 확인\n선택한 질문 원문 복사 검증";
                form.SendForVerification(question); var first = await form.CurrentRun!;
                Check(first.Execution!.EvidenceBindings.Count == 2 && first.Execution.RdfTrace!.Executed, "QuestionCapturesBindingsAndExecutedSparql");
                await form.NavigateFromCardForVerification(AnswerKind.Pdf, "P01");
                var view = form.Explorer;
                var source = first.Execution.Pdf.Evidence.Single().Source;
                Check(view.PdfPageCount == snapshot.Pages.Count && view.PdfPage == source.PageStart && view.SelectedEvidenceId == "P01", "PdfiumCardClickUsesPhysicalSourcePage");
                var before = view.PdfPixelHash; Check(before.Length == 64, "ActualPdfiumBitmapRendered");
                if (!isPrivate) Check(view.SyntheticPdfTextForVerification.Contains("PAGE 21", StringComparison.Ordinal), "OneBasedPage21RendersPrintedPage21");
                view.GoToPageForVerification(source.PageStart + 1);
                Check(view.PdfPage == source.PageStart + 1 && view.PdfPixelHash != before, "NextPhysicalPageHasDifferentPixels");
                var invalidPageBlocked = false;
                try { view.GoToPageForVerification(snapshot.Pages.Count + 1); } catch (ArgumentOutOfRangeException) { invalidPageBlocked = true; }
                Check(invalidPageBlocked, "OutOfRangePhysicalPageBlocked");
                await form.NavigateFromCardForVerification(AnswerKind.Rdf, "R01");
                Check(view.GraphNodeCount > 0 && view.GraphEdgeCount > 0 && view.GraphHasGeometry, "MsaglActualApprovedRuleGeometry");
                Check(view.Inspection!.Rdf!.Nodes.All(n => !n.Label.Contains("UNAPPROVED-SENTINEL", StringComparison.Ordinal)), "UnapprovedRuleExcludedFromGraph");
                Check(view.SparqlText.Contains("SELECT", StringComparison.Ordinal) && view.SparqlText.Contains("reference-test", StringComparison.Ordinal), "QuestionAndRuleSparqlAndRowsDisplayed");
                var node = view.Inspection.Rdf.Nodes.Single(n => n.PdfSource is not null);
                await view.NavigateGraphSourceAsync(node);
                Check(view.PdfPage == source.PageStart && view.CaptionText.Contains("RDF 출처", StringComparison.Ordinal), "GraphSourceLinkReturnsToOriginalPdf");
                await view.SelectEvidenceRowForVerification("P01");
                Check(view.SelectedEvidenceId == "P01" && view.PdfPage == source.PageStart, "EvidenceListSelectionNavigatesPdf");
                await form.NavigateFromCardForVerification(AnswerKind.Integrated, "R01");
                Check(view.SelectedEvidenceId == "R01" && view.GraphNodeCount > 0, "IntegratedCardLinkOpensSameApprovedRule");
                form.SendForVerification(isPrivate ? "제50조 두 번째 질문" : "제1조 두 번째 질문"); var second = await form.CurrentRun!;
                form.SelectQuestionListForVerification(0); form.CopyQuestionForVerification();
                Check(form.HistoryIndex == 0 && form.DisplayedTurn!.Id == first.Id && copied == question, "QuestionListRestoresTurnAndCopiesMultilineOriginal");
                await form.NavigateFromCardForVerification(AnswerKind.Rdf, "R01");
                Check(view.SelectedEvidenceId == "R01", "RestoredHistoryHasWorkingEvidenceLinks");
                if (!isPrivate)
                {
                    using var image = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(root, "explorer-ui.png"));
                }
                var candidate = (await workflow.GetStateAsync(scope.DatasetId)).Candidates.Single(c => c.Draft.RuleId == "reference-test");
                await workflow.InvalidateAsync(scope.DatasetId, candidate.Draft.RuleId, candidate.Version, "synthetic-test", "test revocation only");
                await form.NavigateFromCardForVerification(AnswerKind.Rdf, "R01");
                Check(view.SelectedEvidenceId is null && view.PdfPageCount == 0 && view.GraphNodeCount == 0, "RevokedRuleClearsPdfAndGraph");
                // Keep the unmodified inspection screenshot; restore a valid historical PDF for optional manual viewing.
                await form.NavigateFromCardForVerification(AnswerKind.Pdf, "P01");
                Check(view.PdfPage == source.PageStart, "PdfStillAvailableAfterRdfRevocation");
                if (originalPdf is not null) Check(await DocumentHash.FileAsync(originalPdf) == snapshot.FileSha256, "PrivateOriginalUnchanged");
                await File.WriteAllTextAsync(Path.Combine(root, "verification.json"), JsonSerializer.Serialize(new
                {
                    Passed = true, Checks = checks, PrivateDataUsed = isPrivate, PrivateScreenCaptured = false,
                    PdfiumVersion = typeof(PDFiumCore.fpdfview).Assembly.GetName().Version?.ToString(),
                    MsaglVersion = typeof(Microsoft.Msagl.GraphViewerGdi.GViewer).Assembly.GetName().Version?.ToString(),
                    MsaglPackageVersion = "1.2.1",
                    NativePageCount = view.PdfPageCount, TargetPage = source.PageStart, SourceEndPage = source.PageEnd,
                    FirstPagePixelHash = before, SnapshotFileHash = snapshot.FileSha256, ClipboardWriteIsTestDouble = true,
                    EvaluationStageStarted = false
                }, new JsonSerializerOptions { WriteIndented = true }));
                exit = 0;
            }
            catch (Exception ex)
            { await File.WriteAllTextAsync(Path.Combine(root, "verification.json"), JsonSerializer.Serialize(new { Passed = false, Checks = checks, Error = ex.ToString(), PrivateDataUsed = isPrivate })); }
            finally { if (!keep) form.Close(); }
        };
        Application.Run(form); return exit;
    }

    private static async Task<(FileDocumentRegistry, RdfApprovalWorkflow, EvidenceExplorerService, QueryOrchestrator, QueryScope, DocumentSnapshot)>
        Prepare(string root, string? privatePdf, string? body)
    {
        var pdf = privatePdf ?? Path.Combine(root, "synthetic-pages.pdf");
        if (privatePdf is null)
        {
            var builder = new PdfDocumentBuilder(); var font = builder.AddStandard14Font(Standard14Font.Helvetica);
            for (var i = 1; i <= 25; i++)
            {
                var page = builder.AddPage(595, 842); page.AddText("PAGE " + i, 24, new PdfPoint(50, 770), font);
                page.AddText("SYNTHETIC SOURCE ONLY - ORIGINAL PAGE " + i, 12, new PdfPoint(50, 720), font);
            }
            await File.WriteAllBytesAsync(pdf, builder.Build());
        }
        var registry = new FileDocumentRegistry(Path.Combine(root, "Data", "Documents"), privatePdf is null ? new SyntheticPages() : new PdfPigTextExtractor(), new ProvisionChunker());
        var snapshot = (await registry.RegisterAsync(new("explorer-verification", "test-reference-revision", pdf,
            privatePdf is null ? 21 : int.TryParse(body, out var start) ? start : 10))).Snapshot;
        var number = privatePdf is null ? 1 : 50;
        var chunk = snapshot.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == number);
        var scope = new QueryScope("explorer-reference-only-test", snapshot.DocumentId);
        var workflow = new RdfApprovalWorkflow(Path.Combine(root, "Data", "Workflow"), registry);
        RdfRuleDraft Draft(string id, string summary) => new(id, summary, [new(snapshot.DocumentId, snapshot.SnapshotId, snapshot.Revision,
            chunk.ProvisionId, snapshot.FileName, chunk.PageStart, chunk.PageEnd, snapshot.FileSha256, chunk.ContentHash)]);
        var input = Path.Combine(root, "reference-candidates.json");
        await File.WriteAllTextAsync(input, JsonSerializer.Serialize(new CandidateJson(1,
            [Draft("reference-test", "Reference metadata test only, no entitlement approved."), Draft("pending-test", "UNAPPROVED-SENTINEL")])));
        await workflow.ImportCandidatesAsync(scope.DatasetId, input, "synthetic-test (not company approval)", "reference metadata only");
        var state = await workflow.BeginReviewAsync(scope.DatasetId, "reference-test", 1, "synthetic-test", "test only");
        var candidate = state.Candidates.Single(c => c.Draft.RuleId == "reference-test");
        await workflow.DecideAsync(scope.DatasetId, candidate.Draft.RuleId, candidate.Version, candidate.ReviewDigest!, RuleReviewDecision.Approve, "synthetic-test", "reference metadata only");
        var query = new QueryOrchestrator(new ExactSearch(snapshot, chunk), new ApprovedRdfQueryService(workflow), new Model(number), registry, workflow);
        return (registry, workflow, new(registry, registry, workflow), query, scope, snapshot);
    }
    private sealed class SyntheticPages : IPdfTextExtractor
    {
        public string Version => "synthetic-page-map-only";
        public IReadOnlyList<PdfPageText> Extract(Stream pdf, CancellationToken cancellationToken = default) => Enumerable.Range(1, 25)
            .Select(n => new PdfPageText(n, n == 21 ? "제1장 합성 문서\n제1조 (합성 출처)\nPAGE 21" : n == 22 ? "PAGE 22 원문 연결" : n == 23 ? "제2조 (다른 출처)\nPAGE 23" : "PAGE " + n)).ToArray();
    }
    private sealed class ExactSearch(DocumentSnapshot d, DocumentChunk c) : IDocumentSearchService
    {
        public Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Evidence>>([new("P01", c.Content, new(d.DocumentId, d.Revision, c.ProvisionId, d.FileName, c.PageStart, c.PageEnd), d.Warnings)]);
    }
    private sealed class Model(int number) : ILlmService
    {
        public Task<string> GenerateAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default)
        {
            if (prompt.StartsWith("Extract", StringComparison.Ordinal)) return Task.FromResult("{\"keywords\":[\"제" + number + "조\"]}");
            if (prompt.StartsWith("Choose", StringComparison.Ordinal)) return Task.FromResult("{\"articleNumber\":" + number + "}");
            using var json = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]); var row = json.RootElement.GetProperty("evidence")[0];
            return Task.FromResult(JsonSerializer.Serialize(new { claims = new[] { new { evidenceId = row.GetProperty("id").GetString(), passageId = "S01" } } }));
        }
    }
}

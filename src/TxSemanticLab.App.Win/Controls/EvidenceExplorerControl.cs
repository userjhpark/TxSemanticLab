using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.GraphViewerGdi;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using DrawingColor = Microsoft.Msagl.Drawing.Color;
using Label = System.Windows.Forms.Label;

namespace TxSemanticLab.App.Win.Controls;

internal sealed class EvidenceExplorerControl : UserControl
{
    private readonly EvidenceExplorerService? service;
    private readonly Label caption = new() { Dock = DockStyle.Top, Height = 28, AutoEllipsis = true, Padding = new Padding(4), Text = "답변의 출처 또는 근거 목록을 선택하세요." };
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill, AccessibleName = "근거 탐색" };
    private readonly PdfiumPageView pdf = new();
    private readonly GViewer graph = new() { Dock = DockStyle.Fill, AsyncLayout = false, LayoutEditingEnabled = false, ToolBarIsVisible = false };
    private readonly RichTextBox sparql = new() { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, Font = new Font("Consolas", 9), BackColor = System.Drawing.Color.White };
    private readonly DataGridView rows = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false };
    private QueryExecution? execution;
    private EvidenceInspection? inspection;
    private CancellationTokenSource? pending;
    private int epoch;
    internal event Action? ExpandRequested;
    internal string? SelectedEvidenceId { get; private set; }
    internal int PdfPage => pdf.CurrentPage;
    internal int PdfPageCount => pdf.PageCount;
    internal string PdfPixelHash => pdf.PixelHash();
    internal int GraphNodeCount => graph.Graph?.NodeCount ?? 0;
    internal int GraphEdgeCount => graph.Graph?.EdgeCount ?? 0;
    internal string SparqlText => sparql.Text;
    internal EvidenceInspection? Inspection => inspection;
    internal string CaptionText => caption.Text;
    internal bool GraphHasGeometry => graph.Graph?.GeometryGraph?.BoundingBox.Width > 0;
    internal string SyntheticPdfTextForVerification => pdf.ReadSyntheticPageTextForVerification();

    internal EvidenceExplorerControl(EvidenceExplorerService? service)
    {
        this.service = service; Dock = DockStyle.Fill;
        foreach (var title in new[] { "PDF 원문", "RDF 그래프", "SPARQL", "근거 목록" }) tabs.TabPages.Add(title);
        tabs.TabPages[0].Controls.Add(pdf); tabs.TabPages[1].Controls.Add(graph); tabs.TabPages[2].Controls.Add(sparql); tabs.TabPages[3].Controls.Add(rows);
        rows.Columns.Add("Id", "근거 ID"); rows.Columns.Add("File", "원문 PDF"); rows.Columns.Add("Provision", "조항");
        rows.Columns.Add("Pages", "페이지"); rows.Columns.Add("Rdf", "RDF / 온톨로지");
        rows.CellClick += async (_, e) => { if (e.RowIndex >= 0 && execution is not null && rows.Rows[e.RowIndex].Cells[0].Value is string id) await NavigateAsync(id); };
        graph.MouseClick += async (_, _) =>
        {
            if (graph.ObjectUnderMouseCursor?.DrawingObject is Node node && node.UserData is RdfGraphNode term && term.PdfSource is not null)
                await NavigateGraphSourceAsync(term);
        };
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 31, WrapContents = false };
        var expand = new Button { Text = "탐색 확대 / 답변 함께 보기", AutoSize = true }; expand.Click += (_, _) => ExpandRequested?.Invoke();
        var source = new Button { Text = "선택 Rule 원문", AutoSize = true }; source.Click += async (_, _) =>
        { var node = inspection?.Rdf?.Nodes.FirstOrDefault(n => n.PdfSource?.DocumentId == inspection.Pdf.Snapshot.DocumentId); if (node is not null) await NavigateGraphSourceAsync(node); };
        tools.Controls.Add(expand); tools.Controls.Add(source);
        Controls.Add(tabs); Controls.Add(caption); Controls.Add(tools);
    }

    internal void Bind(QueryExecution? value)
    {
        pending?.Cancel(); epoch++; execution = value; SelectedEvidenceId = null; inspection = null;
        ClearViews(); rows.Rows.Clear();
        if (value is not null)
        {
            foreach (var item in value.Integrated.Evidence)
                rows.Rows.Add(item.Id, item.Source.FileName, item.Source.ProvisionId, $"{item.Source.PageStart}–{item.Source.PageEnd}",
                    item.RdfSource is { } r ? r.RdfFileName + " / " + r.OntologyFileName : "");
            rows.ClearSelection();
            sparql.Text = value.RdfTrace is { } trace ? $"질문 조회: {trace.TemplateId} · 실행 {(trace.Executed ? "완료" : "실패/미완료")}\n\n{trace.Sparql}" : "이 질문에는 실행된 RDF 조회 기록이 없습니다.";
        }
        caption.Text = service is null ? "등록된 출처 탐색 서비스가 연결되지 않았습니다." : "답변의 출처 또는 근거 목록을 선택하세요.";
    }
    internal async Task NavigateAsync(string id)
    {
        if (service is null || execution is null) { caption.Text = "로컬 근거 저장소 연결을 확인하세요."; return; }
        pending?.Cancel(); pending?.Dispose(); pending = new CancellationTokenSource();
        var token = pending.Token; var generation = ++epoch; var selected = execution;
        inspection = null; SelectedEvidenceId = null; ClearViews(); caption.Text = "출처·버전·승인 상태 확인 중…";
        try
        {
            var result = await service.InspectAsync(selected, id, token);
            if (token.IsCancellationRequested || generation != epoch || IsDisposed) return;
            pdf.Open(result.Pdf.Bytes, result.Evidence.Source.PageStart, result.Evidence.Source.PageEnd);
            inspection = result; SelectedEvidenceId = id;
            caption.Text = $"[{id}] {result.Evidence.Source.FileName} · {result.Evidence.Source.Revision} · {result.Evidence.Source.PageStart}–{result.Evidence.Source.PageEnd}쪽" +
                (result.IsHistoricalPdf ? " · 질문 당시 과거 원본" : " · 질문 당시 원본");
            if (result.Rdf is { } data)
            {
                // A source-focused projection of real triples; hashes and bookkeeping remain in the validated inspection.
                var predicates = new HashSet<string>(StringComparer.Ordinal)
                { App.Base.Knowledge.RdfVocabulary.Namespace + "source", App.Base.Knowledge.RdfVocabulary.Namespace + "summary", App.Base.Knowledge.RdfVocabulary.RdfType };
                var displayedEdges = data.Edges.Where(e => predicates.Contains(e.Predicate)).ToArray();
                var displayedIds = displayedEdges.SelectMany(e => new[] { e.From, e.To }).ToHashSet(StringComparer.Ordinal);
                var drawing = new Graph(); drawing.Attr.LayerDirection = LayerDirection.LR;
                foreach (var term in data.Nodes.Where(n => displayedIds.Contains(n.Id)))
                {
                    var node = drawing.AddNode(term.Id);
                    var label = term.Label;
                    if (term.PdfSource is { } source)
                        label = $"PDF: {(source.FileName.Length > 32 ? source.FileName[..32] + "…" : source.FileName)}\n{source.PageStart}–{source.PageEnd}쪽";
                    else if (!term.IsLiteral && term.Id != data.RuleUri)
                        label = term.Id[(Math.Max(term.Id.LastIndexOf('#'), term.Id.LastIndexOf('/')) + 1)..];
                    else if (label.Length > 48) label = label[..48] + "…";
                    node.LabelText = label;
                    node.UserData = term; node.Attr.FillColor = term.Id == data.RuleUri ? DrawingColor.Orange : term.PdfSource is not null ? DrawingColor.LightBlue : DrawingColor.White;
                    node.Attr.Shape = term.IsLiteral ? Shape.Box : Shape.Ellipse;
                }
                foreach (var edge in displayedEdges)
                { var label = edge.Predicate[(Math.Max(edge.Predicate.LastIndexOf('#'), edge.Predicate.LastIndexOf('/')) + 1)..]; drawing.AddEdge(edge.From, label, edge.To); }
                graph.Graph = drawing;
                sparql.Text = (result.QuestionTrace is { } trace ? $"질문 당시 조회 ({trace.TemplateId})\n{trace.Sparql}\n\n" : "") +
                    $"선택 Rule 확인용 실제 실행 SPARQL\n{data.Sparql}\n\n결과: {data.Rows.Count} 출처 연결\n" +
                    string.Join("\n", data.Rows.Select(r => $"{r.RdfSource.RuleId} | {r.Source.FileName} | {r.Source.ProvisionId} | {r.Source.PageStart}–{r.Source.PageEnd}"));
                tabs.SelectedIndex = 1;
            }
            else { sparql.Text = selected.RdfTrace?.Sparql ?? "PDF 근거입니다. 해당 근거의 RDF 그래프는 없습니다."; tabs.SelectedIndex = 0; }
            foreach (DataGridViewRow row in rows.Rows) row.Selected = row.Cells[0].Value as string == id;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation != epoch || IsDisposed) return;
            ClearViews(); inspection = null; SelectedEvidenceId = null;
            caption.Text = "출처를 열지 못했습니다. 파일 무결성·페이지·현재 승인 버전을 확인하세요.";
        }
    }
    internal async Task NavigateGraphSourceAsync(RdfGraphNode node)
    {
        if (service is null || inspection is null) return;
        var generation = epoch; var selected = inspection;
        try
        {
            var result = await service.ReadGraphSourceAsync(node, selected, pending?.Token ?? default);
            if (generation != epoch || IsDisposed || node.PdfSource is not { } source) return;
            pdf.Open(result.Bytes, source.PageStart, source.PageEnd); tabs.SelectedIndex = 0;
            caption.Text = $"RDF 출처 → {source.FileName} · {source.ProvisionId} · {source.PageStart}–{source.PageEnd}쪽";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (generation == epoch && !IsDisposed) { ClearViews(); inspection = null; SelectedEvidenceId = null; caption.Text = "그래프 출처가 변경됐거나 현재 승인되지 않았습니다. 질문을 다시 실행하세요."; } }
    }
    private void ClearViews() { pdf.ClearDocument(); graph.Graph = null; sparql.Clear(); }
    internal void GoToPageForVerification(int page) => pdf.GoToPage(page);
    internal Task SelectEvidenceRowForVerification(string id)
    { var row = rows.Rows.Cast<DataGridViewRow>().Single(r => r.Cells[0].Value as string == id); rows.CurrentCell = row.Cells[0]; return NavigateAsync(id); }
    protected override void Dispose(bool disposing) { if (disposing) { pending?.Cancel(); pending?.Dispose(); } base.Dispose(disposing); }
}

using System.Diagnostics;
using TinyChat;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.App.Win.Controls;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using TxSemanticLab.App.Base.Exploration;

namespace TxSemanticLab.App.Win.Forms;

public sealed class MainForm : Form
{
    private readonly QuerySession session;
    private readonly ISettingsStore settings;
    private readonly ComboBox model = Choice("모델 선택", "Qwen3-1.7B INT4", "Phi-4-mini INT4");
    private readonly ComboBox device = Choice("장치 정책 선택", "CPU", "GPU 우선 · 실패 시 CPU");
    private readonly ComboBox search = Choice("PDF 검색 선택", "SQLite FTS5", "Lucene.NET");
    private readonly TextBox document = new() { Width = 185, AccessibleName = "등록 문서 ID", PlaceholderText = "등록된 문서 ID" };
    private readonly TextBox dataset = new() { Width = 185, AccessibleName = "RDF 데이터셋 ID", PlaceholderText = "RDF 데이터셋 ID" };
    private readonly ComboBox history = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "질문 이력" };
    private readonly ListBox questionList = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "질문 목록" };
    private readonly CheckBox generalKnowledge = new() { Text = "일반 지식 (회사 자료 미사용)", AutoSize = true, AccessibleName = "일반 지식으로 질문" };
    private readonly Font questionFont = new("맑은 고딕", 9.5f, FontStyle.Bold);
    private readonly Font resultFont = new("맑은 고딕", 7.5f);
    private readonly Font aiChatFont = new("맑은 고딕", 7.5f);
    private readonly Font historyMetaFont = new("맑은 고딕", 8);
    private readonly Button copyQuestion = new() { Text = "선택한 질문 복사", Dock = DockStyle.Fill, Enabled = false, AccessibleName = "선택 질문 원문 복사" };
    private readonly Action<string> copyText;
    private readonly EvidenceExplorerControl explorer;
    private readonly SplitContainer rightSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
        Size = new Size(800, 750), SplitterDistance = 480, Panel1MinSize = 350, Panel2MinSize = 180, SplitterWidth = 7 };
    private bool selectingHistory;
    private Task? navigation;
    private readonly ChatControl chat = new()
    {
        Dock = DockStyle.Fill, AllowFileAttachments = false, ShowMessageActions = false,
        WelcomeMessage = "로컬 자료에 질문하세요.\n오른쪽에서 PDF · RDF · 통합 답변을 비교합니다.",
        InputPlaceholderText = "질문을 입력하세요 (최대 2000자)", Sender = new NamedSender("나"), AssistantSenderName = "AI",
        MessageFont = new Font("맑은 고딕", 9), InputFont = new Font("맑은 고딕", 9)
    };
    private readonly SplitContainer split = new()
    { Dock = DockStyle.Fill, Size = new Size(1200, 700), SplitterDistance = 417, SplitterWidth = 8, Panel1MinSize = 300, Panel2MinSize = 550 };
    private readonly AnswerCard pdfCard = new("① PDF 답변");
    private readonly AnswerCard rdfCard = new("② RDF 답변");
    private readonly AnswerCard integratedCard = new("③ 통합 답변");
    private readonly HashSet<Guid> expandedReviews = [];
    private readonly Label summary = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(8), Text = "대기 중 · 실제 모델과 장치는 실행 후 표시됩니다." };
    private readonly Label snapshot = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(4), Text = "아직 질문이 없습니다. 상단 설정은 다음 질문부터 적용됩니다." };
    private readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "준비 · 사내 자료는 로컬에서만 처리됩니다." };
    private readonly Button cancel = new() { Text = "취소", AutoSize = true, Enabled = false, AccessibleName = "질문 취소" };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 200 };
    private CancellationTokenSource? active;
    private Task? savePending;
    private Task<QueryTurn>? currentRun;
    private readonly Stopwatch running = new();
    private bool initializing = true, resizing;
    private double ratio = .35;
    internal QueryTurn? DisplayedTurn { get; private set; }

    public MainForm(QuerySession session, ISettingsStore settings, AppSettings initial, string documentId = "", string datasetId = "", string workspaceName = "기본 로컬 자료",
        EvidenceExplorerService? explorerService = null, Action<string>? copyText = null)
    {
        this.session = session; this.settings = settings;
        this.copyText = copyText ?? (text => Clipboard.SetText(text));
        explorer = new(explorerService);
        Text = "TxSemanticLab · PDF / RDF 비교"; AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("맑은 고딕", 9); ClientSize = new Size(1320, 880); MinimumSize = new Size(1120, 760); StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(239, 243, 248);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 47, Padding = new Padding(10, 7, 8, 0), BackColor = Color.White, WrapContents = false };
        AddField(toolbar, "모델", model); AddField(toolbar, "실행 장치", device); AddField(toolbar, "PDF 검색", search);
        toolbar.Controls.Add(new Label { Text = "설정 변경은 다음 질문에 적용", AutoSize = true, Margin = new Padding(20, 6, 0, 0), ForeColor = Color.DimGray });
        var annualButton = new Button { Text = "연차 계산", AutoSize = true, AccessibleName = "연차 계산 입력" };
        toolbar.Controls.Add(annualButton);
        annualButton.Click += async (_, _) =>
        {
            if (session.IsBusy || string.IsNullOrWhiteSpace(document.Text) || string.IsNullOrWhiteSpace(dataset.Text))
            { status.Text = "자료 문서/승인 지식 범위를 지정하고 진행 중인 질문을 완료해 주세요."; return; }
            using var dialog = new AnnualLeaveForm();
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            chat.AddMessage(new NamedSender("나"), new StringMessageContent(dialog.Question));
            currentRun = RunQuestion(dialog.Question, dialog.Input);
            await currentRun;
        };
        var scopeBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 43, Padding = new Padding(10, 5, 5, 0), WrapContents = false };
        AddField(scopeBar, "문서", document); AddField(scopeBar, "승인 지식", dataset);
        scopeBar.Controls.Add(new Label { Text = workspaceName, AutoSize = true, Margin = new Padding(15, 5, 0, 0), ForeColor = Color.DimGray });
        scopeBar.Controls.Add(cancel);
        scopeBar.Controls.Add(generalKnowledge);
        ConfigureHistory();
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 220));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 73)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(history, 0, 0); left.Controls.Add(questionList, 0, 1); left.Controls.Add(copyQuestion, 0, 2); left.Controls.Add(summary, 0, 3); left.Controls.Add(chat, 0, 4);
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(8) };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        for (var i = 0; i < 3; i++) right.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
        right.Controls.Add(snapshot, 0, 0); right.Controls.Add(pdfCard, 0, 1); right.Controls.Add(rdfCard, 0, 2); right.Controls.Add(integratedCard, 0, 3);
        rightSplit.Panel1.Controls.Add(right); rightSplit.Panel2.Controls.Add(explorer);
        explorer.ExpandRequested += () => rightSplit.Panel1Collapsed = !rightSplit.Panel1Collapsed;
        foreach (var card in new[] { pdfCard, rdfCard, integratedCard }) card.EvidenceSelected += id => navigation = explorer.NavigateAsync(id);
        split.Panel1.Controls.Add(left); split.Panel2.Controls.Add(rightSplit);
        var strip = new StatusStrip(); strip.Items.Add(status);
        Controls.Add(split); Controls.Add(scopeBar); Controls.Add(toolbar); Controls.Add(strip);
        document.Text = documentId; dataset.Text = datasetId;
        model.SelectedIndex = (int)initial.Model; device.SelectedIndex = (int)initial.Device; search.SelectedIndex = (int)initial.Search;
        model.SelectedIndexChanged += SettingsChanged; device.SelectedIndexChanged += SettingsChanged; search.SelectedIndexChanged += SettingsChanged;
        chat.MessageSending += (_, e) =>
        {
            if (session.IsBusy || !generalKnowledge.Checked && (string.IsNullOrWhiteSpace(document.Text) || string.IsNullOrWhiteSpace(dataset.Text)) ||
                e.Content.Content is not string text || string.IsNullOrWhiteSpace(text) || text.Length > 2000)
            { e.Cancel = true; status.Text = session.IsBusy ? "현재 질문을 먼저 완료하거나 취소하세요." : "등록 문서·데이터셋 ID와 2000자 이내 질문을 확인하세요."; }
        };
        chat.MessageSent += async (_, e) => { if (e.Content.Content is string text) { currentRun = RunQuestion(text); await currentRun; } };
        cancel.Click += (_, _) => { active?.Cancel(); cancel.Enabled = false; status.Text = "취소 요청됨 · 실행 중인 네이티브 호출이 끝나면 반영됩니다."; };
        history.SelectedIndexChanged += (_, _) => SelectHistory(history.SelectedIndex);
        questionList.SelectedIndexChanged += (_, _) => SelectHistory(questionList.SelectedIndex);
        integratedCard.ReviewExpansionChanged += expanded =>
        {
            if (DisplayedTurn is not { } turn) return;
            if (expanded) expandedReviews.Add(turn.Id);
            else expandedReviews.Remove(turn.Id);
        };
        copyQuestion.Click += (_, _) => CopySelectedQuestion();
        questionList.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.C) { CopySelectedQuestion(); e.SuppressKeyPress = true; } };
        timer.Tick += (_, _) => { if (session.IsBusy) summary.Text = $"실행 중 · 실제 모델과 장치 확인 중\n{QueryPresenter.Seconds(running.Elapsed)} · 생성 및 근거 검증 중"; };
        split.Resize += (_, _) => ApplyRatio();
        split.SplitterMoving += (_, e) => { if (!resizing && split.ClientSize.Width > split.SplitterWidth) ratio = (double)e.SplitX / (split.ClientSize.Width - split.SplitterWidth); };
        Shown += (_, _) => ApplyRatio();
        FormClosing += (_, _) => active?.Cancel();
        initializing = false;
    }

    private AppSettings NextOptions() => new((LlmModel)model.SelectedIndex, (DevicePolicy)device.SelectedIndex, (SearchEngine)search.SelectedIndex);
    private async void SettingsChanged(object? sender, EventArgs e)
    {
        if (initializing) return;
        var options = NextOptions();
        var previous = savePending;
        savePending = Save();
        await savePending;
        async Task Save()
        {
            if (previous is not null) await previous;
            try { await settings.SaveAsync(options); if (!IsDisposed && !session.IsBusy) status.Text = "다음 질문 설정을 저장했습니다."; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { if (!IsDisposed) status.Text = "설정을 저장하지 못했습니다. 현재 선택은 이번 실행 동안만 유지됩니다."; }
        }
    }

    private async Task<QueryTurn> RunQuestion(string question, AnnualLeaveInput? annualLeave = null)
    {
        var options = NextOptions();
        var mode = annualLeave is not null ? QueryMode.Documents : generalKnowledge.Checked ? QueryMode.GeneralKnowledge : QueryMode.Documents;
        var scope = mode == QueryMode.GeneralKnowledge ? new QueryScope("general-knowledge", "general-knowledge") : new QueryScope(dataset.Text.Trim(), document.Text.Trim());
        generalKnowledge.Enabled = false; active = new CancellationTokenSource(); cancel.Enabled = true; document.Enabled = false; dataset.Enabled = false; history.Enabled = false;
        questionList.Enabled = false; copyQuestion.Enabled = false; explorer.Bind(null);
        DisplayedTurn = null; running.Restart(); timer.Start();
        snapshot.Text = $"질문: {question}\n제출 설정: {QueryPresenter.ModelName(options.Model)} · {QueryPresenter.DevicePolicyName(options.Device)}";
        foreach (var card in new[] { pdfCard, rdfCard, integratedCard }) card.SetPending("조회·생성·근거 검증 중입니다.");
        status.Text = "로컬 자료 조회와 답변 검증 중 · 상단 설정 변경은 다음 질문에 적용됩니다.";
        try
        {
            var turn = await session.SubmitAsync(question, options, scope, active.Token, mode, annualLeave);
            if (!IsDisposed && !Disposing)
            {
                var item = new HistoryItem(turn); history.Items.Add(item); questionList.Items.Add(new HistoryGroupItem(turn));
                SelectHistory(history.Items.Count - 1);
                chat.AddMessage(new NamedSender("AI"), new StringMessageContent(QueryPresenter.HistoryResult(turn) + "\n\n" + QueryPresenter.Summary(turn)));
                ApplyAiFonts();
            }
            return turn;
        }
        finally
        {
            running.Stop(); timer.Stop(); active.Dispose(); active = null;
            if (!IsDisposed) { generalKnowledge.Enabled = true; cancel.Enabled = false; document.Enabled = true; dataset.Enabled = true; history.Enabled = true; questionList.Enabled = true; copyQuestion.Enabled = questionList.SelectedIndex >= 0; }
        }
    }

    private void ShowTurn(QueryTurn turn)
    {
        DisplayedTurn = turn; summary.Text = QueryPresenter.Summary(turn);
        explorer.Bind(turn.Execution);
        snapshot.Text = $"질문: {turn.Request.Question}\n제출 설정: {QueryPresenter.ModelName(turn.Request.Options.Model)} · {QueryPresenter.DevicePolicyName(turn.Request.Options.Device)}";
        if (turn.Execution is { } result)
        {
            pdfCard.Render(result.Pdf, "검색 " + QueryPresenter.SearchName(turn.Request.Options.Search), result.AnswerTimings?.Pdf);
            rdfCard.Render(result.Rdf, turn.Request.Mode == QueryMode.GeneralKnowledge ? "일반지식 질문 · 조회하지 않음" : "승인 지식 " + QueryPresenter.DatasetStatusName(result.RdfDatasetStatus), result.AnswerTimings?.Rdf);
            integratedCard.Render(result.Integrated, elapsed: result.AnswerTimings?.Integrated, expandReview: expandedReviews.Contains(turn.Id));
            status.Text = "처리 완료 · " + QueryPresenter.StatusName(result.Integrated.Status) + " · " + QueryPresenter.Seconds(turn.Elapsed);
        }
        else
        {
            var text = turn.State == TurnState.Canceled ? "질문이 취소됐습니다. 이전 결과를 새 답변으로 표시하지 않습니다." : "질문을 처리하지 못했습니다. 로컬 자료와 모델 준비 상태를 확인하세요.";
            foreach (var card in new[] { pdfCard, rdfCard, integratedCard }) card.SetUnavailable(turn.State == TurnState.Canceled ? "취소됨" : "오류", text);
            status.Text = turn.State == TurnState.Canceled ? "취소됨" : "처리 실패";
        }
    }
    private void ApplyRatio()
    {
        var available = split.ClientSize.Width - split.SplitterWidth;
        if (available < split.Panel1MinSize + split.Panel2MinSize) return;
        resizing = true;
        try { split.SplitterDistance = Math.Clamp((int)Math.Round(available * ratio), split.Panel1MinSize, available - split.Panel2MinSize); }
        finally { resizing = false; }
    }
    private static ComboBox Choice(string name, params string[] choices)
    { var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 176, AccessibleName = name }; box.Items.AddRange(choices); return box; }
    private static void AddField(FlowLayoutPanel row, string text, Control control)
    { row.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new Padding(4, 6, 5, 0) }); row.Controls.Add(control); }
    private void SelectHistory(int index)
    {
        if (selectingHistory || session.IsBusy || index < 0 || index >= history.Items.Count || history.Items[index] is not HistoryItem item) return;
        selectingHistory = true;
        try { history.SelectedIndex = index; questionList.SelectedIndex = index; copyQuestion.Enabled = true; ShowTurn(item.Turn); }
        finally { selectingHistory = false; }
    }
    private void CopySelectedQuestion()
    {
        if (questionList.SelectedItem is not HistoryItem item) return;
        try { copyText(item.Turn.Request.Question); status.Text = "질문 원문을 복사했습니다."; }
        catch (System.Runtime.InteropServices.ExternalException) { status.Text = "클립보드가 사용 중입니다. 잠시 후 다시 복사하세요."; }
    }
    private void ConfigureHistory()
    {
        history.DrawMode = DrawMode.OwnerDrawFixed;
        history.ItemHeight = 38;
        history.DropDownWidth = 780;
        history.DropDownHeight = 400;
        history.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || history.Items[e.Index] is not HistoryItem item) return;
            e.DrawBackground();
            var color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : ForeColor;
            TextRenderer.DrawText(e.Graphics, item.Title, Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 1, e.Bounds.Width - 8, 18), color, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, QueryPresenter.ComboMetadata(item.Turn), historyMetaFont,
                new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 19, e.Bounds.Width - 8, 17), color, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        };
        questionList.DrawMode = DrawMode.OwnerDrawVariable;
        questionList.HorizontalScrollbar = false;
        questionList.AccessibleName = "질문과 결과를 묶은 대화 이력";
        questionList.MeasureItem += (_, e) => e.ItemHeight = (int)Math.Round(112 * DeviceDpi / 96d);
        questionList.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || questionList.Items[e.Index] is not HistoryItem item) return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using var background = new SolidBrush(selected ? Color.FromArgb(223, 236, 252) : Color.White);
            e.Graphics.FillRectangle(background, e.Bounds);
            var scale = DeviceDpi / 96f;
            Rectangle Area(int top, int height) => new(e.Bounds.X + 7, e.Bounds.Y + (int)(top * scale), e.Bounds.Width - 14, (int)(height * scale));
            TextRenderer.DrawText(e.Graphics, "Q  " + item.Turn.Request.Question, questionFont, Area(5, 33), Color.FromArgb(20, 44, 76),
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, "결과  " + QueryPresenter.HistoryResult(item.Turn), resultFont, Area(40, 39), Color.FromArgb(72, 78, 87),
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, QueryPresenter.HistoryMetadata(item.Turn), historyMetaFont, Area(84, 23), Color.DimGray,
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Graphics.DrawLine(Pens.LightGray, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.DrawFocusRectangle();
        };
    }

    private record HistoryItem(QueryTurn Turn)
    {
        public string Title => Turn.SubmittedAt.ToLocalTime().ToString("MM-dd HH:mm:ss") + " · " + Turn.Request.Question.Replace('\r', ' ').Replace('\n', ' ');
        public override string ToString() => Title + " · " + QueryPresenter.ComboMetadata(Turn);
    }
    private sealed record HistoryGroupItem(QueryTurn Turn) : HistoryItem(Turn)
    {
        public override string ToString() => Title + " · 결과: " + QueryPresenter.HistoryResult(Turn) + " · " + QueryPresenter.HistoryMetadata(Turn);
    }

    private IEnumerable<TinyChat.ChatMessageControl> ChatMessages(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is TinyChat.ChatMessageControl message) yield return message;
            foreach (var nested in ChatMessages(child)) yield return nested;
        }
    }
    private void ApplyAiFonts()
    {
        foreach (var message in ChatMessages(chat))
            if (message.Message?.Sender?.Name == chat.AssistantSenderName) SetFont(message);
        void SetFont(Control control)
        {
            control.Font = aiChatFont;
            foreach (Control child in control.Controls) SetFont(child);
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); questionFont.Dispose(); resultFont.Dispose(); aiChatFont.Dispose(); historyMetaFont.Dispose(); } base.Dispose(disposing); }

    // Same TinyChat event route as the user input; used by the local UI verification harness.
    internal void SendForVerification(string question) => chat.SendMessage(question);
    internal Task<QueryTurn>? CurrentRun => currentRun;
    internal double SplitRatio => (double)split.SplitterDistance / (split.ClientSize.Width - split.SplitterWidth);
    internal string[] CardText => [pdfCard.BodyText, rdfCard.BodyText, integratedCard.BodyText];
    internal bool IntegratedReviewToggleVisible => integratedCard.ReviewToggleVisible;
    internal void ToggleIntegratedReviewForVerification() => integratedCard.ToggleReviewForVerification();
    internal string SummaryText => summary.Text;
    internal string[] CardDetails => [pdfCard.DetailText, rdfCard.DetailText, integratedCard.DetailText];
    internal Rectangle[] CardBounds => [pdfCard.Bounds, rdfCard.Bounds, integratedCard.Bounds];
    internal void SelectOptionsForVerification(AppSettings value) { model.SelectedIndex = (int)value.Model; device.SelectedIndex = (int)value.Device; search.SelectedIndex = (int)value.Search; }
    internal void SelectHistoryForVerification(int index) => history.SelectedIndex = index;
    internal void SelectQuestionListForVerification(int index) => questionList.SelectedIndex = index;
    internal void CopyQuestionForVerification() => copyQuestion.PerformClick();
    internal int HistoryIndex => history.SelectedIndex;
    internal int QuestionListIndex => questionList.SelectedIndex;
    internal EvidenceExplorerControl Explorer => explorer;
    internal Task NavigateFromCardForVerification(AnswerKind kind, string id)
    { (kind == AnswerKind.Pdf ? pdfCard : kind == AnswerKind.Rdf ? rdfCard : integratedCard).ClickEvidenceForVerification(id); return navigation ?? Task.CompletedTask; }
    internal string[] HistoryLabels => history.Items.Cast<HistoryItem>().Select(i => i.ToString()).ToArray();
    internal string[] GroupHistoryLabels => questionList.Items.Cast<HistoryItem>().Select(i => i.ToString()).ToArray();
    internal bool ChatAiFontsSmaller => ChatMessages(chat).Where(m => m.Message?.Sender?.Name == chat.AssistantSenderName).Any() &&
        ChatMessages(chat).Where(m => m.Message?.Sender?.Name == chat.AssistantSenderName).All(m => m.Font.Size == 7.5f) &&
        ChatMessages(chat).Where(m => m.Message?.Sender?.Name == "나").All(m => m.Font.Size == 9);
    internal bool HistoryResultsUseSmallerFont => resultFont.Size < questionFont.Size;
    internal void GeneralKnowledgeForVerification(bool value) => generalKnowledge.Checked = value;
    internal void CancelForVerification() => cancel.PerformClick();
    internal Task WaitForSettingsAsync() => savePending ?? Task.CompletedTask;
}

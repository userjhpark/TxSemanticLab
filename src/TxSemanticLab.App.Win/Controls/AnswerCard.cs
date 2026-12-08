using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Win.Controls;

internal sealed class AnswerCard : UserControl
{
    private readonly Label status = new() { Dock = DockStyle.Right, Width = 115, TextAlign = ContentAlignment.MiddleRight };
    private readonly Label detail = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray };
    private readonly Button reviewToggle = new() { Dock = DockStyle.Right, Width = 152, Visible = false };
    private readonly FlowLayoutPanel links = new() { Dock = DockStyle.Bottom, Height = 31, AutoScroll = true, WrapContents = false };
    internal event Action<string>? EvidenceSelected;
    internal event Action<bool>? ReviewExpansionChanged;
    private string compactText = "";
    private string reviewText = "";
    private bool reviewExpanded;
    private readonly RichTextBox body = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false,
        BackColor = Color.White, ScrollBars = RichTextBoxScrollBars.Vertical, TabStop = true
    };
    internal string BodyText => body.Text;
    internal string StatusText => status.Text;
    internal string DetailText => detail.Text;
    internal bool ReviewToggleVisible => reviewToggle.Visible;
    internal AnswerCard(string title)
    {
        Dock = DockStyle.Fill; BackColor = Color.White; Padding = new Padding(12, 6, 12, 9); Margin = new Padding(0, 0, 0, 8);
        var header = new Panel { Dock = DockStyle.Top, Height = 31 };
        header.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("맑은 고딕", 11, FontStyle.Bold) });
        header.Controls.Add(status);
        var detailRow = new Panel { Dock = DockStyle.Top, Height = 23 };
        detailRow.Controls.Add(detail);
        detailRow.Controls.Add(reviewToggle);
        reviewToggle.Click += (_, _) =>
        {
            ShowReview(!reviewExpanded);
            ReviewExpansionChanged?.Invoke(reviewExpanded);
        };
        Controls.Add(body); Controls.Add(links); Controls.Add(detailRow); Controls.Add(header);
        SetPending("질문을 보내면 검증된 인용과 출처가 표시됩니다.");
    }
    internal void SetPending(string message)
    {
        status.Text = "대기"; status.ForeColor = Color.DimGray; detail.Text = "";
        compactText = message; reviewText = ""; ShowReview(false); ClearLinks();
    }
    internal void SetUnavailable(string state, string message)
    { SetPending(message); status.Text = state; status.ForeColor = state == "오류" ? Color.Firebrick : Color.DimGray; }
    internal void Render(QueryAnswer answer, string caption = "", TimeSpan? elapsed = null, bool expandReview = false)
    {
        status.Text = answer.Warnings.Contains("AnnualLeaveCalculation") ? (answer.Status == EvidenceStatus.Supported ? "규정 기반 계산" : answer.Status == EvidenceStatus.Error ? "계산 오류" : answer.Status == EvidenceStatus.Conflict ? "근거 충돌" : "추가 확인 필요") : answer.Warnings.Contains("SystemClockOnly") ? (answer.Status == EvidenceStatus.Error ? "시스템 정보 오류" : "시스템 정보") : answer.Warnings.Contains("CompanySourceRequired") ? "근거 없음" : answer.Warnings.Contains("GeneralKnowledgeOnly") ? (answer.Status == EvidenceStatus.Error ? "일반 대화 오류" : "LLM/SLM 대화") : QueryPresenter.StatusName(answer.Status);
        status.ForeColor = answer.Status switch
        { EvidenceStatus.Conflict or EvidenceStatus.Error => Color.Firebrick, EvidenceStatus.Supported => Color.DarkGreen, _ => Color.DarkSlateBlue };
        compactText = answer.Kind == AnswerKind.Integrated ? QueryPresenter.IntegratedSummary(answer) : QueryPresenter.AnswerText(answer);
        reviewText = ReviewText(answer);
        ShowReview(expandReview);
        detail.Text = QueryPresenter.CardTiming(elapsed) + (caption.Length == 0 ? "" : " · " + caption);
        ClearLinks();
        foreach (var evidence in answer.Evidence)
        {
            var button = new Button { AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Color.RoyalBlue,
                Text = $"[{evidence.Id}] {(evidence.RdfSource is null ? "원문" : "규칙·원문")} {evidence.Source.PageStart}쪽", Tag = evidence.Id,
                AccessibleName = $"{evidence.Id} 출처 열기" };
            button.FlatAppearance.BorderSize = 0; button.Click += (_, _) => EvidenceSelected?.Invoke(evidence.Id); links.Controls.Add(button);
        }
    }
    private static string ReviewText(QueryAnswer answer)
    {
        if (answer.Kind != AnswerKind.Integrated || answer.Status is not (EvidenceStatus.Supported or EvidenceStatus.Partial) ||
            answer.Claims.Count == 0 || answer.Reasoning is not { Status: ReasoningStatus.GeneralRuleSupported } reasoning)
            return "";

        var sections = new List<string>(2);
        if (reasoning.CommonConditions.Count > 0)
            sections.Add("공통 확인 조건\n• " + string.Join("\n• ", reasoning.CommonConditions));
        if (reasoning.AdditionalChecks.Count > 0)
            sections.Add("추가 확인 사항\n• " + string.Join("\n• ", reasoning.AdditionalChecks));
        return string.Join("\n\n", sections);
    }

    private void ShowReview(bool expanded)
    {
        reviewToggle.Visible = reviewText.Length > 0;
        reviewExpanded = expanded && reviewText.Length > 0;
        reviewToggle.Text = reviewExpanded ? "상세 조건 접기" : "상세 조건 펼치기";
        var firstBreak = compactText.IndexOf('\n');
        body.Text = !reviewExpanded ? compactText : firstBreak < 0
            ? compactText + "\n\n" + reviewText
            : compactText[..firstBreak] + "\n\n" + reviewText + "\n" + compactText[firstBreak..];
        body.SelectionStart = 0;
        body.ScrollToCaret();
    }

    private void ClearLinks() { foreach (Control item in links.Controls.Cast<Control>().ToArray()) item.Dispose(); links.Controls.Clear(); }
    internal void ToggleReviewForVerification() => reviewToggle.PerformClick();
    internal void ClickEvidenceForVerification(string id) => links.Controls.OfType<Button>().Single(b => (string?)b.Tag == id).PerformClick();
}


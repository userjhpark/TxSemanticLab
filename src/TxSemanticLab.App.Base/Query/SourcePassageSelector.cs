using System.Text.RegularExpressions;

namespace TxSemanticLab.App.Base.Query;

public enum PassageSelectionFocus { General, Eligibility, AgeOrSchoolEligibility, BasicDuration }

public static class SourcePassageSelector
{
    public static PassageSelectionFocus Focus(string question)
    {
        if (Regex.IsMatch(question, "입사|근무|근로|근속") && Regex.IsMatch(question, "신청|가능|휴직|자격|대상")) return PassageSelectionFocus.Eligibility;
        if (Regex.IsMatch(question, "나이|연령|학년")) return PassageSelectionFocus.AgeOrSchoolEligibility;
        if (Regex.IsMatch(question, "기본|기간.*얼마") && !Regex.IsMatch(question, "최대|연장|가산")) return PassageSelectionFocus.BasicDuration;
        return PassageSelectionFocus.General;
    }
    public static bool IsHeadingOnly(string text) => Regex.IsMatch(text.Trim(), @"\A제\s*\d+\s*조(?:\s*의\s*\d+)?\s*[(（][^\r\n)）]+[)）]\s*\z");
    public static bool IsTitleQuestion(string question) => Regex.IsMatch(question, "제목|조항명|표제|article title", RegexOptions.IgnoreCase);
    public static IReadOnlyList<SourcePassage> Select(string text, string question, int budget = 1200)
    {
        var titleQuestion = IsTitleQuestion(question);
        if (titleQuestion)
        {
            var heading = Regex.Matches(text, @"[^\r\n]+").FirstOrDefault(m => IsHeadingOnly(m.Value));
            if (heading is not null && heading.Length <= Math.Min(240, budget)) return [new("S01", heading.Index, heading.Value)];
        }
        if (!text.Contains('\n') && !text.Contains('\r') && text.Length <= Math.Min(240, budget))
            return IsHeadingOnly(text) ? [] : [new("S01", 0, text)];
        var slices = new List<(int Start, string Text)>();
        var blocks = Blocks(text);
        foreach (var block in blocks)
        for (var offset = 0; offset < block.Text.Length;)
        {
            var length = Math.Min(240, block.Text.Length - offset);
            // Prefer an actual sentence/line boundary; never join discontiguous source spans.
            if (offset + length < block.Text.Length)
            {
                var boundary = block.Text.LastIndexOf('\n', offset + length - 1, length);
                if (boundary > offset + 80) length = boundary - offset;
            }
            if (char.IsHighSurrogate(block.Text[offset + length - 1])) length--;
            if (length == 0) break;
            var slice = block.Text.Substring(offset, length);
            if (!string.IsNullOrWhiteSpace(slice) && !IsHeadingOnly(slice)) slices.Add((block.Start + offset, slice));
            offset += length;
        }
        var terms = DocumentQuestionAnalysis.Terms(question).ToList();
        if (terms.Contains("최대")) terms.Add("한도");
        if (terms.Contains("복귀")) terms.Add("복직");
        if (question.Contains("언제부터", StringComparison.Ordinal)) terms.AddRange(["부터", "시작", "기산"]);
        // Preserve potentially excluding thresholds even when the question supplies a different quantity.
        terms.AddRange(Regex.Matches(question, @"\d+\s*(개월)").Select(m => m.Groups[1].Value));
        var weights = terms.Distinct().ToDictionary(t => t, t => 1 + Math.Log(1d + slices.Count / (1d + slices.Count(s => DocumentQuestionAnalysis.Fold(s.Text).Contains(t)))));
        var eligibility = Focus(question) == PassageSelectionFocus.Eligibility;
        var basicPeriod = Focus(question) == PassageSelectionFocus.BasicDuration;
        double Score((int Start, string Text) s)
        {
            var folded = DocumentQuestionAnalysis.Fold(s.Text);
            var score = weights.Where(t => folded.Contains(t.Key)).Sum(t => t.Value);
            // Scope cues are linguistic, not document numbers or expected-answer values.
            if (eligibility && folded.Contains("미만")) score += 6;
            if (eligibility && folded.Contains("다만")) score += 3;
            if (basicPeriod && folded.Contains("기간은") && folded.Contains("이내")) score += 8;
            return score;
        }
        // Keep introductory conditions alongside relevant later clauses, without joining quotes across gaps.
        IEnumerable<(int Start, string Text)> selected = slices.OrderByDescending(Score).ThenBy(s => s.Start).Take(4).Concat(slices.Take(2)).Distinct().OrderByDescending(Score).ThenBy(s => s.Start);
        if (eligibility && !Regex.IsMatch(question, "기간|연장|최대|분할|해고|복귀|급여"))
        {
            // A tenure question can share its number with an unrelated extension rule.
            // Narrow only a unique COMPLETE permission + tenure exclusion, including its
            // original exception/list item. Ambiguous or split rules keep the wider context.
            var rules = slices.Where(s =>
            {
                if (!blocks.Any(b => b.Start == s.Start && b.Text == s.Text)) return false;
                var folded = DocumentQuestionAnalysis.Fold(s.Text);
                return Regex.IsMatch(folded, "허용|신청") && Regex.IsMatch(folded, "근로|근무|근속|입사") &&
                    Regex.IsMatch(folded, @"\d+(?:개월|년|일)(?:미만|이하|이상|초과)") &&
                    Regex.IsMatch(folded, "다만|제외|아니|예외");
            }).ToArray();
            if (rules.Length == 1) selected = rules;
        }
        if (basicPeriod)
        {
            // Narrow only an explicit, unique, COMPLETE default-period clause. Never discard a
            // continuation, linked exception, competing default or a requested extension.
            var defaults = slices.Where(s => blocks.Any(b => b.Start == s.Start && b.Text == s.Text) &&
                DocumentQuestionAnalysis.Fold(s.Text).Contains("기간은") && DocumentQuestionAnalysis.Fold(s.Text).Contains("이내") &&
                !DocumentQuestionAnalysis.Fold(s.Text).Contains("연장")).ToArray();
            if (defaults.Length == 1) selected = defaults;
        }
        if (AnnualLeaveSourceDependencies.IsLimitQuestion(question) && AnnualLeaveSourceDependencies.Resolve(text) is { } annual)
        {
            // Keep the explicit referenced basic rule and its distinct monthly alternate branch
            // with a unique complete cap rule. These remain separate original source spans.
            var bundle = new[] { annual.Cap, annual.Basic, annual.Monthly };
            if (bundle.All(b => b.Text.Length <= 240)) selected = bundle;
        }
        var result = new List<SourcePassage>(); var remaining = budget;
        foreach (var s in selected)
        {
            // Omit a whole passage rather than truncate its condition or result at the budget.
            if (s.Text.Length > remaining) continue;
            result.Add(new("S" + (result.Count + 1).ToString("D2"), s.Start, s.Text)); remaining -= s.Text.Length;
        }
        return result.AsReadOnly();
    }

    internal static IReadOnlyList<(int Start, string Text)> Blocks(string text)
    {
        var lines = Regex.Matches(text, @"[^\r\n]+").Cast<Match>().ToArray();
        var ranges = new List<(int Start, int End)>();
        var structured = false;
        foreach (var line in lines)
        {
            if (IsHeadingOnly(line.Value)) { structured = false; continue; }
            var marker = Regex.IsMatch(line.Value, @"^\s*(?:[①-⑳]|\d+[.)]\s)");
            if (ranges.Count == 0 || marker || !structured && Regex.IsMatch(text[ranges[^1].Start..ranges[^1].End].TrimEnd(), @"[.!?。]$"))
            {
                ranges.Add((line.Index, line.Index + line.Length)); structured = marker;
            }
            else ranges[^1] = (ranges[^1].Start, line.Index + line.Length);
        }
        // A numbered item inherits the introducing clause (including exceptions and legal effect).
        // Include only a contiguous original span that fits the existing quote bound.
        var result = new List<(int Start, string Text)>();
        (int Start, int End)? parent = null;
        foreach (var range in ranges)
        {
            var content = text[range.Start..range.End];
            if (Regex.IsMatch(content, @"^\s*[①-⑳]")) parent = range;
            var start = range.Start;
            if (Regex.IsMatch(content, @"^\s*\d+[.)]\s") && parent is { } p && range.End - p.Start <= 240)
            {
                start = p.Start;
                result.RemoveAll(r => r.Start == p.Start && r.Text.Length <= range.End - p.Start);
            }
            result.Add((start, text[start..range.End]));
        }
        return result;
    }
}

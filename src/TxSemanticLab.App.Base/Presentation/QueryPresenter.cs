using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Presentation;

public static class QueryPresenter
{
    public static string ModelName(LlmModel model) => model == LlmModel.Qwen3 ? "Qwen3-1.7B" : "Phi-4-mini";
    public static string DevicePolicyName(DevicePolicy device) => device == DevicePolicy.Cpu ? "CPU" : "GPU 우선 · 실패 시 CPU";
    public static string SearchName(SearchEngine search) => search == SearchEngine.SQLite ? "SQLite FTS5" : "Lucene.NET";
    public static string Seconds(TimeSpan elapsed) => elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초";
    public static string StatusName(EvidenceStatus status) => status switch
    { EvidenceStatus.Supported => "근거 연결 확인", EvidenceStatus.Partial => "일부 근거", EvidenceStatus.NotFound => "근거 없음", EvidenceStatus.Conflict => "충돌", _ => "오류" };
    public static string DatasetStatusName(DatasetStatus status) => status switch
    { DatasetStatus.NotBuilt => "미구축", DatasetStatus.Draft => "검토 중", DatasetStatus.Partial => "일부 승인", DatasetStatus.Ready => "현재 승인 완료", DatasetStatus.Outdated => "재검토 필요", _ => "오류" };

    public static string Summary(QueryTurn turn)
    {
        var steps = turn.Execution?.GenerationSteps.Where(s => s.Execution is not null).Select(s => s.Execution!).ToArray() ?? [];
        var models = steps.Length == 0 ? "실제 모델 미확인" : string.Join(" / ", steps.Select(s => ModelName(s.Model)).Distinct());
        var devices = steps.Length == 0 ? "실제 장치 미확인" : string.Join(" / ", steps.Select(s => s.Device == LlmExecutionDevice.Cpu ? "CPU" : "GPU(CUDA · CPU 연산 포함)").Distinct());
        if (steps.Any(s => s.CpuFallback)) devices += " · CPU 대체";
        var state = turn.State switch { TurnState.Canceled => "취소됨", TurnState.Failed => "실패", _ => turn.Execution?.Conversation?.ModelGenerated == true ? "LLM/SLM 대화" : turn.Request.Mode == QueryMode.GeneralKnowledge ? (turn.Execution!.Integrated.Status == EvidenceStatus.Error ? "일반지식 오류" : turn.Execution.Integrated.Status == EvidenceStatus.NotFound ? "자료 질문 필요" : "일반 지식") : StatusName(turn.Execution!.Integrated.Status) };
        return $"{models} · {devices}\n{Seconds(turn.Elapsed)} · {state}";
    }

    public static string CardTiming(TimeSpan? elapsed) => elapsed switch
    {
        null => "처리 시간 미기록",
        { TotalSeconds: < 0.01 } => "처리 <0.01초",
        { } time => "처리 " + time.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "초"
    };

    // Present verified results first. The original claims and full source details stay on the answer and its links.
    public static string IntegratedSummary(QueryAnswer answer)
    {
        if (answer.Status is EvidenceStatus.Conflict or EvidenceStatus.Error || answer.Claims.Count == 0 ||
            answer.Warnings.Contains("AnnualLeaveCalculation"))
            return IntegratedText(answer);

        string text;
        if (answer.Reasoning is { } reasoning)
        {
            text = reasoning.Conclusion;
            if (reasoning.Status == ReasoningStatus.GeneralRuleSupported)
            {
                if (reasoning.Alternatives.Count > 0)
                    text += "\n• " + string.Join("\n• ", reasoning.Alternatives.Select(branch =>
                        string.Join(" 그리고 ", branch.Conditions) + " [" + branch.EvidenceId + "]"));
                text += "\n\n개인 적용은 추가 확인이 필요합니다.";
            }
        }
        else
        {
            static string Fold(string value) => Regex.Replace(value, @"\s+", " ").Trim();
            var covered = answer.Facts.SelectMany(fact => fact.OriginalQuotes).Select(quote => Fold(quote.Text)).ToArray();
            var structuredIds = answer.Facts.Select(fact => fact.EvidenceId).ToHashSet(StringComparer.Ordinal);
            var summary = answer.Facts.Select(fact =>
                {
                    var factText = Fold(fact.Text);
                    var qualifiers = fact.Qualifications.Select(Fold)
                        .Where(q => !string.IsNullOrEmpty(q) && !factText.Contains(q, StringComparison.Ordinal))
                        .Distinct(StringComparer.Ordinal);
                    return string.Join(" ", qualifiers.Prepend(factText)) + " [" + fact.EvidenceId + "]";
                })
                .Concat(answer.Claims.Where(claim => !structuredIds.Contains(claim.EvidenceId))
                    .GroupBy(claim => Fold(claim.Quote), StringComparer.Ordinal)
                    .Where(group => group.Key.Length > 0 && !covered.Any(quote => quote.Contains(group.Key, StringComparison.Ordinal)))
                    .Select(group => group.Key + " [" + string.Join(", ", group.Select(claim => claim.EvidenceId).Distinct()) + "]"))
                .ToArray();
            text = summary.Length == 1 ? summary[0] : "• " + string.Join("\n• ", summary);
            if (answer.Facts.Any(fact => fact.UnconfirmedItems.Count > 0))
                text += "\n\n미확정 조건은 추가 확인이 필요합니다.";
            if (answer.Evidence.All(evidence => evidence.RdfSource is null)) text += "\n\n출처 범위 · PDF";
            else if (answer.Evidence.All(evidence => evidence.RdfSource is not null)) text += "\n\n출처 범위 · 승인 RDF";
        }
        if (answer.Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)))
            text += "\nPDF 추출문은 원본 확인이 필요합니다.";
        return text;
    }

    public static string IntegratedText(QueryAnswer answer)
    {
        if (answer.Warnings.Contains("AnnualLeaveCalculation")) return answer.Message;
        if (answer.Warnings.Contains("SystemClockOnly")) return answer.Message;
        if (answer.Warnings.Contains("CompanySourceRequired")) return "문서 근거 없음 · 회사 규정 판단 보류\n\n" + answer.Message;
        if (answer.Warnings.Contains("GeneralKnowledgeOnly"))
            return "LLM/SLM 일반 대화 · 문서 근거 없음 · 회사 자료로 검증한 답변이 아닙니다.\n\n" + answer.Message;
        if (answer.Status is EvidenceStatus.Conflict or EvidenceStatus.Error || answer.Claims.Count == 0)
            return answer.Message;
        if (answer.Reasoning is not null) return ReasoningText(answer.Reasoning) +
            (answer.Warnings.Any(w=>w.StartsWith("VisualReviewRequired",StringComparison.Ordinal))?"\n\nPDF 추출문은 원본과 대조가 필요합니다.":"");
        // Extractive condensation only: preserve selected conditions/exception/quantities.
        // Whitespace and duplicate quotations change only in presentation; evidence remains intact.
        var structuredIds = answer.Facts.Select(f => f.EvidenceId).ToHashSet(StringComparer.Ordinal);
        var facts = answer.Claims.Where(c => !structuredIds.Contains(c.EvidenceId))
            .Select(c => Regex.Replace(c.Quote, @"\s+", " ").Trim()).Distinct(StringComparer.Ordinal);
        if (answer.Facts.Count > 0)
            return string.Join("\n\n", facts.Select(s => "PDF · " + s)) +
                (facts.Any() ? "\n\n" : "") + FactText(answer, includeOriginalQuotes: false) +
                "\n\n승인 RDF의 사실 요약입니다. PDF/RDF 의미 일치·개인 적용 자격은 별도 확인이 필요합니다.";
        var scope = answer.Evidence.All(e => e.RdfSource is null) ? "PDF 근거만 사용 · 승인 RDF 근거 없음" :
            answer.Evidence.All(e => e.RdfSource is not null) ? "승인 RDF 근거만 사용 · PDF 교차 확인 안 됨" : "PDF·승인 RDF 근거 사용 · 의미 일치는 별도 확인 필요";
        return string.Join("\n\n", facts.Select(s => "• " + s)) + "\n\n" + scope +
            (answer.Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)) ? "\n추출문은 원본 확인이 필요합니다." : "");
    }

    private static string ReasoningText(ReasonedConclusion reasoning)
    {
        var text=new StringBuilder("결론 · ").Append(reasoning.Conclusion);
        if(reasoning.CommonConditions.Count>0)text.Append("\n\n공통 확인 조건: ").AppendJoin(" / ",reasoning.CommonConditions);
        if(reasoning.Alternatives.Count>0)
        {
            text.Append("\n\n판단 이유 · 아래 사유는 서로 다른 선택 조건입니다.");
            foreach(var branch in reasoning.Alternatives)text.Append("\n• ").AppendJoin(" 그리고 ",branch.Conditions).Append(" → ").Append(branch.Effect).Append(" [").Append(branch.EvidenceId).Append("]");
        }
        if(reasoning.AdditionalChecks.Count>0)text.Append("\n\n추가 확인 사항\n• ").AppendJoin("\n• ",reasoning.AdditionalChecks);
        text.Append("\n\n근거: ").AppendJoin(", ",reasoning.EvidenceIds.Select(id=>"["+id+"]"));
        return text.ToString();
    }

    public static string HistoryResult(QueryTurn turn)
    {
        if (turn.Execution is null) return turn.State == TurnState.Canceled ? "취소된 질문" : "처리 실패";
        var text = Regex.Replace(IntegratedSummary(turn.Execution.Integrated), @"\s+", " ").Trim();
        return text.Length <= 170 ? text : text[..167] + "…";
    }

    public static string ComboMetadata(QueryTurn turn)
    {
        var actual = turn.Execution?.GenerationSteps.Select(s => s.Execution).LastOrDefault(s => s is not null);
        var model = actual is null ? ModelName(turn.Request.Options.Model) + "(선택)" : ModelName(actual.Model);
        var device = actual is null ? "실행장치 미확인" : actual.CpuFallback ? "CPU 대체" : actual.Device == LlmExecutionDevice.Cuda ? "GPU" : "CPU";
        return model + " · " + device + " · PDF 검색 설정: " + SearchName(turn.Request.Options.Search);
    }

    public static string HistoryMetadata(QueryTurn turn)
    {
        var actual = turn.Execution?.GenerationSteps.Select(s => s.Execution).LastOrDefault(s => s is not null);
        var model = actual is null ? ModelName(turn.Request.Options.Model) + "(선택)" : ModelName(actual.Model);
        var device = actual is null ? "장치 미확인" : actual.CpuFallback ? "CPU 대체" : actual.Device == LlmExecutionDevice.Cuda ? "GPU" : "CPU";
        var scope = turn.State == TurnState.Canceled ? "취소" : turn.State == TurnState.Failed ? "실패" : turn.Execution?.Conversation?.ModelGenerated == true ? "LLM/SLM 대화" : turn.Request.Mode == QueryMode.GeneralKnowledge ? "일반 지식" : turn.Execution is null ? "자료 기반" :
            "PDF " + StatusName(turn.Execution.Pdf.Status) + " / RDF " + StatusName(turn.Execution.Rdf.Status);
        return model + " · " + device + " · " + Seconds(turn.Elapsed) + " · " + scope;
    }

    private static string FactText(QueryAnswer answer, bool includeOriginalQuotes = true)
    {
        var text = new StringBuilder("사실 요약 · 승인된 텍스트에서 구성");
        foreach (var fact in answer.Facts)
        {
            text.Append("\n\n[").Append(fact.EvidenceId).Append("] ").Append(fact.Text);
            if (fact.Conditions.Count > 0) text.Append("\n조건: ").AppendJoin(" / ", fact.Conditions);
            if (fact.Qualifications.Count > 0) text.Append("\n조건·유의사항: ").AppendJoin(" ", fact.Qualifications);
            if (fact.UnconfirmedItems.Count > 0) text.Append("\n미확정 · 적용 판단 보류: ").AppendJoin(" / ", fact.UnconfirmedItems);
        }
        if (!includeOriginalQuotes) return text.ToString();
        text.Append("\n\nPDF 원문 인용 · 문맥에 포함된 다른 조건의 자동 적용을 뜻하지 않습니다.");
        var quotes = answer.Facts.SelectMany(f => f.OriginalQuotes.Select(q => (Fact: f, Quote: q)))
            .GroupBy(x => (x.Quote.Source.DocumentId, x.Quote.Source.ProvisionId, x.Quote.Start, x.Quote.Text));
        foreach (var group in quotes)
        {
            var quote = group.First().Quote;
            text.Append("\n\n[").AppendJoin(", ", group.Select(x => x.Fact.EvidenceId).Distinct()).Append("] ")
                .Append(quote.Source.FileName).Append(" · ").Append(quote.Source.PageStart).Append("쪽 · ").Append(quote.Source.ProvisionId)
                .Append("\n").Append(quote.Text);
        }
        return text.ToString();
    }

    public static string AnswerText(QueryAnswer answer)
    {

        var text = new StringBuilder(answer.Reasoning is not null && answer.Status is not (EvidenceStatus.Error or EvidenceStatus.Conflict)?ReasoningText(answer.Reasoning):answer.Message);
        if (answer.Facts.Count > 0 && answer.Status is not (EvidenceStatus.Error or EvidenceStatus.Conflict))
            text.Append("\n\n").Append(FactText(answer));
        foreach (var claim in answer.Claims.Where(c => !answer.Facts.Any(f => f.EvidenceId == c.EvidenceId))) text.Append("\n\n[").Append(claim.EvidenceId).Append("] ").Append(claim.Quote);
        if (answer.Evidence.Count > 0) text.Append("\n\n출처");
        foreach (var evidence in answer.Evidence)
        {
            var source = evidence.Source;
            var article = Regex.Match(source.ProvisionId, @"/article/(\d+)");
            var provision = article.Success ? "제" + article.Groups[1].Value + "조" : source.ProvisionId;
            text.Append($"\n[{evidence.Id}] {source.FileName} · {source.Revision} · {provision} · {source.PageStart}–{source.PageEnd}쪽");
            if (evidence.RdfSource is { } rdf) text.Append($"\nRDF: {rdf.RdfFileName} · 온톨로지: {rdf.OntologyFileName} · Rule: {rdf.RuleId} · Dataset: {rdf.DatasetId} · 세대: {rdf.DatasetVersionId}");
        }
        var notices = new HashSet<string>();
        foreach (var warning in answer.Warnings)
        {
            if (warning.StartsWith("VisualReviewRequired", StringComparison.Ordinal)) notices.Add("PDF 추출문은 원본과 대조가 필요합니다.");
            if (warning.StartsWith("ContextTruncated", StringComparison.Ordinal)) notices.Add("길이 제한으로 일부 문맥이 제외됐습니다.");
            if (warning.StartsWith("PartialRdfCoverage", StringComparison.Ordinal)) notices.Add("승인 RDF가 일부 범위만 포함합니다.");
            if (warning.StartsWith("KeywordUnionFallback", StringComparison.Ordinal)) notices.Add("검색 범위를 넓혔으므로 관련성을 확인하세요.");
        }
        if (notices.Count > 0) text.Append("\n\n확인 사항\n").AppendJoin("\n", notices);
        return text.ToString();
    }
}

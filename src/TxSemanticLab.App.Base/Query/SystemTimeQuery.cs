using System.Globalization;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

internal static class SystemTimeQuery
{
    // Deliberately narrow: policy, calculations and dates specified by the user stay in their existing channel.
    internal static bool IsClockQuestion(string question) => Regex.IsMatch(question.Trim(),
        @"^(?:(?:지금|현재|오늘)(?:은|는)?\s*(?:날짜|시간|시각|일시|요일|며칠|몇\s*시)(?:와|과|랑|하고|·|/|\s)*(?:날짜|시간|시각|요일)?|오늘)(?:이|가|은|는)?\s*(?:몇\s*시|몇\s*일|며칠|무슨\s*요일)?(?:인가요|인가|야|이야|예요|에요|알려\s*줘|알려주세요)?[?.!？]*$",
        RegexOptions.CultureInvariant);

    internal static string Context(QueryRequest request) =>
        "Validated reference date: " + request.ReferenceDate.Date + "; source: " + request.ReferenceDate.Source + "; status: " + request.ReferenceDate.Status + ". " +
        "System clock at question receipt (not document evidence): " + request.CapturedAt.ToString("O", CultureInfo.InvariantCulture) +
        "; time zone: " + request.TimeZoneId + "; weekday: " + request.CapturedAt.ToString("dddd", CultureInfo.GetCultureInfo("ko-KR")) +
        ". Use this only for now/today. An explicit date in the question takes priority as its reference date. " +
        "Do not infer entitlements, elapsed periods or missing input from the clock; company rules still require verified sources.";

    internal static QueryExecution InvalidReferenceDate(QueryRequest request, QueryScope scope)
    {
        var result = Answer(request, scope);
        return result with { Integrated = new(AnswerKind.Integrated, EvidenceStatus.Error,
            "기준일을 확정할 수 없습니다. 하나의 유효한 날짜를 yyyy-MM-dd 기준 형식으로 지정해 주세요." , [], [], ["InvalidReferenceDate"]) };
    }

    internal static QueryExecution Answer(QueryRequest request, QueryScope scope)
    {
        var missing = new QueryAnswer(AnswerKind.Integrated, EvidenceStatus.NotFound, "문서 근거를 조회하지 않았습니다.", [], [], []);
        var text = "시스템 정보 · 확정 기준일: " + request.ReferenceDate.Date + " (" + (request.ReferenceDate.Source == "Explicit" ? "질문에 지정" : "시스템 날짜") + ")\n질문 접수 시각\n" + request.CapturedAt.ToString("yyyy-MM-dd HH:mm:ss zzz (dddd)", CultureInfo.GetCultureInfo("ko-KR")) +
            "\n시간대: " + request.TimeZoneId + "\nPC 시계 기준이며 인터넷 시각 검증은 하지 않았습니다.";
        return new(request, scope, new(AnswerKind.Pdf, EvidenceStatus.NotFound, missing.Message, [], [], []), new(AnswerKind.Rdf, EvidenceStatus.NotFound, missing.Message, [], [], []),
            new(AnswerKind.Integrated, EvidenceStatus.Partial, text, [], [], ["SystemClockOnly"]),
            EvidenceAgreement.NotCompared, DatasetStatus.NotBuilt, TimeSpan.Zero, [], [], "SystemClockNoRetrieval")
            { DocumentIntegrated = missing };
    }
}



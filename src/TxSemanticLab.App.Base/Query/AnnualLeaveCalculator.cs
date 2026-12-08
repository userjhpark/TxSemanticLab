using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

public sealed record AnnualLeaveCalculation(AnnualLeaveInput Input, string Status, int? CalendarYears, int? CalendarMonths,
    int? CalendarDays, int? ElapsedDays, decimal? GrantedDays, decimal? RemainingDays, string? AssessmentStart,
    string? AssessmentEnd, IReadOnlyList<string> Confirmations, string Scope, string? PolicyEffectiveDate);

// A deliberately bounded interpreter: unsupported wording never becomes a guessed policy.
internal sealed record AnnualLeaveRules(int Threshold, int BaseDays, int SeniorYears, int EveryYears, int Increment, int Cap)
{
    internal static string Normalize(string text) => Regex.Replace(text, @"\s+", "");
    internal static AnnualLeaveRules? Read(string text)
    {
        var parts = Regex.Split(Normalize(text), "[①②③④⑤⑥]");
        if (parts.Length != 7 || !Regex.IsMatch(parts[0], @"^제\d+조\(연차유급휴가\)$")) return null;
        var first = Regex.Match(parts[1], @"^회사는1년간(?<rate>\d+)퍼센트이상출근한직원에게(?<days>\d+)일의유급휴가를주어야한다\.$");
        if (!first.Success || parts[2] != "회사는계속하여근로한기간이1년미만인직원또는1년간" + first.Groups["rate"].Value + "퍼센트미만출근한직원에게1개월개근시1일의유급휴가를주어야한다.") return null;
        var extra = Regex.Match(parts[3], @"^회사는(?<senior>\d+)년이상계속하여근로한직원에게는제1항에따른휴가에최초1년을초과하는계속근로연수매(?<every>\d+)년에대하여(?<increment>\d+)일을가산한유급휴가를주어야한다\.이경우가산휴가를포함한총휴가일수는(?<cap>\d+)일을한도로한다\.$");
        if (!extra.Success || !parts[4].StartsWith("회사는제1항부터제3항까지의규정에따른휴가를직원이청구한시기에주어야하고,") ||
            !parts[4].EndsWith("그시기를변경할수있다.") ||
            !parts[5].StartsWith("제1항부터제2항까지의규정을적용하는경우다음각호의어느하나에해당하는기간은출근한것으로본다.") ||
            Regex.Matches(parts[5], @"[1-9]\.").Count != 3 ||
            !parts[6].Equals("제1항부터제3항까지의규정에따른휴가는1년간(계속하여근로한기간이1년미만인근로자의제2항에따른유급휴가는최초1년의근로가끝날때까지의기간을말함)행사하지아니하면소멸된다.다만,회사의귀책사유로사용하지못한경우에는그러하지아니하다.")) return null;
        int Number(Match m,string name) => int.TryParse(m.Groups[name].Value, out var n) ? n : -1;
        var r = new AnnualLeaveRules(Number(first,"rate"), Number(first,"days"), Number(extra,"senior"), Number(extra,"every"), Number(extra,"increment"), Number(extra,"cap"));
        return r.Threshold is >= 0 and <= 100 && r.BaseDays is > 0 and <= 365 && r.SeniorYears >= 1 &&
            r.EveryYears is > 0 and <= 100 && r.Increment is > 0 and <= 365 && r.Cap >= r.BaseDays && r.Cap <= 365 ? r : null;
    }
}

public sealed class AnnualLeaveCalculator(IDocumentRegistry documents, RdfApprovalWorkflow workflow, IRdfQueryService rdf)
{
    public static bool IsCalculationQuestion(string question) => Regex.IsMatch(question, @"연차.*(?:계산해|계산하|계산\s*$|잔여|남은|남았)|(?:^|[\s,.])(?:내|나의)\s*연차");

    public async Task<QueryExecution> ExecuteAsync(QueryRequest request, QueryScope scope, CancellationToken token = default)
    {
        var watch = Stopwatch.StartNew();
        var input = request.AnnualLeave ?? new AnnualLeaveInput();
        var confirmations = new List<string>();
        var evidence = new List<VerifiedEvidence>();
        var state = DatasetStatus.NotBuilt;
        int? years=null,months=null,days=null,elapsed=null;
        decimal? granted=null,remaining=null;
        string? periodStart=null,periodEnd=null;
        DateTime? policyEffectiveDate=null;
        const string calculationScope = "입사일 기준 산정기간의 발생분·해당 발생분 사용 차감만 계산. 회사 총 잔여, 회계연도 환산, 이월, 수당은 제외.";
        var validator = new EvidenceValidator(documents, workflow);
        QueryAnswer Source(AnswerKind kind)
        {
            var items=evidence.Where(e=> (e.Evidence.RdfSource is null) == (kind == AnswerKind.Pdf)).Select(e=>e.Evidence).ToArray();
            return new(kind,items.Length==0?EvidenceStatus.NotFound:EvidenceStatus.Supported,
                items.Length==0?"사용 가능한 규정 근거가 없습니다.":"현재 원문에 연결된 규정입니다.",
                items.Select(e=>new AnswerClaim(e.Id,e.Content)).ToArray(),items,[]);
        }
        QueryExecution Result(EvidenceStatus status, string outcome, string? error=null)
        {
            var pdf=Source(AnswerKind.Pdf);var rdfAnswer=Source(AnswerKind.Rdf);
            var context=$"기준일: {request.ReferenceDate.Date} ({request.ReferenceDate.Source})\n";
            if(years.HasValue) context += $"입사 후 달력 경과: {years}년 {months}개월 {days}일 / {elapsed}일\n";
            if(policyEffectiveDate.HasValue) context += "규정 시행일: "+policyEffectiveDate.Value.ToString("yyyy-MM-dd")+"\n";
            var text = context + (granted.HasValue ? $"이 산정분 발생: {granted:0.####}일 / 사용: {input.UsedDays:0.####}일 / 차감 후: {remaining:0.####}일\n" : "연차 일수 계산 보류\n") +
                calculationScope + "\n" + (confirmations.Count>0?"추가 확인:\n• "+string.Join("\n• ",confirmations):"입력 사실과 규정 산식을 대조했습니다.") +
                (evidence.Count>0?"\n규정: "+string.Join(", ",evidence.Select(e=>$"{e.Evidence.Id} · {e.Evidence.Source.FileName} · {e.Evidence.Source.ProvisionId} · {e.Evidence.Source.PageStart}쪽")):"");
            var details=new AnnualLeaveCalculation(input,outcome,years,months,days,elapsed,granted,remaining,periodStart,periodEnd,confirmations.AsReadOnly(),calculationScope,policyEffectiveDate?.ToString("yyyy-MM-dd"));
            var sourceOnly=new QueryAnswer(AnswerKind.Integrated,evidence.Count==0?EvidenceStatus.NotFound:EvidenceStatus.Partial,
                "계산값은 규정 원문 자체가 아닙니다.",evidence.Select(e=>new AnswerClaim(e.Evidence.Id,e.Evidence.Content)).ToArray(),evidence.Select(e=>e.Evidence).ToArray(),[]);
            return new(request,scope,pdf,rdfAnswer,new(AnswerKind.Integrated,status,text,evidence.Select(e=>new AnswerClaim(e.Evidence.Id,e.Evidence.Content)).ToArray(),evidence.Select(e=>e.Evidence).ToArray(),error is null?["AnnualLeaveCalculation"]:["AnnualLeaveCalculation",error]),
                EvidenceAgreement.NotCompared,state,watch.Elapsed,[],[],"AnnualLeaveVerifiedRules")
            { AnnualLeave=details,DocumentIntegrated=sourceOnly,EvidenceBindings=evidence.Select(e=>new EvidenceBinding(e.Evidence.Id,e.Evidence.Source.DocumentId,e.SnapshotId,e.FileSha256,e.ApprovalGeneration)).ToArray() };
        }
        void Require(bool condition,string message) { if(!condition) confirmations.Add(message); }
        try
        {
            token.ThrowIfCancellationRequested();
            if(!request.ReferenceDate.IsValid) { confirmations.Add("하나의 유효한 기준일을 지정해 주세요.");return Result(EvidenceStatus.Error,"InvalidInput","InvalidReferenceDate"); }
            var reference=DateTime.ParseExact(request.ReferenceDate.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(input.HireDate is { } hire)
            {
                if(hire>reference) confirmations.Add("입사일이 기준일보다 늦습니다. 날짜를 확인해 주세요.");
                else
                {
                    var totalMonths=(reference.Year-hire.Year)*12+reference.Month-hire.Month;
                    if(hire.AddMonths(totalMonths)>reference)totalMonths--;
                    years=totalMonths/12;months=totalMonths%12;days=(reference-hire.AddMonths(totalMonths)).Days;elapsed=(reference-hire).Days;
                }
            }
            else confirmations.Add("입사일을 입력해 주세요.");
            Require(input.UsedDays is >=0,"해당 산정분의 사용 연차를 일 단위로 입력해 주세요. 미입력과 0일은 다릅니다.");
            Require(input.AttendancePercent is >=0 and <=100,"출근율(0~100%)을 입력해 주세요.");
            Require(input.ContinuousServiceConfirmed==true,"중단 없는 계속근로 여부를 확인해 주세요. 달력 경과와 실제 계속근로는 다를 수 있습니다.");
            Require(input.AdjustedAttendanceConfirmed==true,"출근으로 보는 휴업·휴가·육아휴직 기간을 원문에 따라 반영한 출근율/개근 기록인지 확인해 주세요.");
            Require(input.UsageBucketConfirmed==true,"사용 연차가 이번 산정분에 귀속된 값인지 확인해 주세요. 다른 발생분과 이월분은 섞지 않습니다.");
            Require(input.StandardEmploymentConfirmed==true,"기간을 정하지 않은 통상 근로자이고, 개별계약 우선·현재 휴직 등 적용 제외가 없는지 확인해 주세요. 단시간·일용·계약직·퇴직 정산은 별도 검토가 필요합니다.");
            Require(input.ServiceYearScopeConfirmed==true,"입사일 기준 산정기간별 검산 범위임을 확인해 주세요. 회사의 회계연도별 총 잔여 계산은 지원하지 않습니다.");
            if(request.Mode != QueryMode.Documents) {confirmations.Add("회사 규정 계산은 자료 기반 모드에서 실행해 주세요.");return Result(EvidenceStatus.NotFound,"NeedsConfirmation");}
            var snapshot=await documents.LoadCurrentAsync(scope.DocumentId,token).ConfigureAwait(false);
            if(snapshot is null){confirmations.Add("현재 등록된 PDF 규정이 필요합니다.");return Result(EvidenceStatus.NotFound,"NeedsConfirmation");}
            var candidates=snapshot.Chunks.Where(c=>c.Kind==DocumentChunkKind.Article && c.ProvisionId.Contains("/main/article/",StringComparison.Ordinal) && Regex.IsMatch(c.ArticleTitle,@"^연차\s*유급\s*휴가$")).ToArray();
            if(candidates.Length!=1){confirmations.Add("연차유급휴가 조항을 하나로 확정할 수 없습니다. 원문 검토가 필요합니다.");return Result(EvidenceStatus.NotFound,"NeedsConfirmation");}
            var article=candidates[0];
            if(documents is IRegisteredPdfSource source) await source.ReadSnapshotPdfAsync(snapshot.DocumentId,snapshot.SnapshotId,snapshot.FileSha256,token).ConfigureAwait(false);
            var pdfInput=new Evidence("P01",article.Content,new(snapshot.DocumentId,snapshot.Revision,article.ProvisionId,snapshot.FileName,article.PageStart,article.PageEnd));
            evidence.AddRange(await validator.ValidateAsync([pdfInput],AnswerKind.Pdf,scope,token).ConfigureAwait(false));
            var rules=AnnualLeaveRules.Read(article.Content);
            if(rules is null) {confirmations.Add("이 원문의 조건·예외를 지원하는 계산 규칙으로 확정하지 못했습니다. 규정 매핑을 검토해 주세요.");return Result(EvidenceStatus.Partial,"NeedsConfirmation");}
            var effectiveClauses=snapshot.Chunks.Where(c=>c.Kind==DocumentChunkKind.Article && c.ProvisionId.Contains("/supplement/",StringComparison.Ordinal) && c.ArticleTitle=="시행일").ToArray();
            var applicability=snapshot.Chunks.Where(c=>c.Kind==DocumentChunkKind.Article && c.ProvisionId.Contains("/main/article/",StringComparison.Ordinal) && c.ArticleTitle=="일부적용제외자").ToArray();
            if(effectiveClauses.Length!=1 || applicability.Length!=1)
            {confirmations.Add("규정 시행일과 일부 적용 제외 조항을 원문에서 확정해야 합니다.");return Result(EvidenceStatus.Partial,"NeedsConfirmation");}
            var dateMatch=Regex.Match(AnnualLeaveRules.Normalize(effectiveClauses[0].Content),@"^제\d+조\(시행일\)본규칙은(?<y>\d{4})년(?<m>\d{1,2})월(?<d>\d{1,2})일부터시행한다\.$");
            var excluded=Regex.Replace(AnnualLeaveRules.Normalize(applicability[0].Content),@"^제\d+조\(일부적용제외자\)","");
            if(!dateMatch.Success || excluded!="①일용직,기간을정한계약직등의경우개별근로계약의내용을우선적으로적용하되,개별근로계약내용에정함이없는사항에관하여는본규칙등회사의제규정및관계법령에따른다.②기타법령에의하여휴직중인자에대하여는그기간중본규칙을적용하지아니한다.")
            {confirmations.Add("시행일/적용 제외 조건의 계산 매핑을 검토해 주세요.");return Result(EvidenceStatus.Partial,"NeedsConfirmation");}
            policyEffectiveDate=new DateTime(int.Parse(dateMatch.Groups["y"].Value),int.Parse(dateMatch.Groups["m"].Value),int.Parse(dateMatch.Groups["d"].Value));
            var ruleChunks=new[]{article,effectiveClauses[0],applicability[0]};
            var pdfRows=ruleChunks.Select((c,i)=>new Evidence("P"+(i+1).ToString("D2"),c.Content,new(snapshot.DocumentId,snapshot.Revision,c.ProvisionId,snapshot.FileName,c.PageStart,c.PageEnd))).ToArray();
            evidence.Clear();evidence.AddRange(await validator.ValidateAsync(pdfRows,AnswerKind.Pdf,scope,token).ConfigureAwait(false));
            var workflowState=await workflow.GetStateAsync(scope.DatasetId,token).ConfigureAwait(false);state=workflowState.Status;
            var rdfRows=workflowState.Candidates.Any(c=>c.Status==RuleReviewStatus.Approved) ? await rdf.QueryAsync(new("rules-by-document-v1",new Dictionary<string,string>{{"datasetId",scope.DatasetId},{"documentId",scope.DocumentId}}),token).ConfigureAwait(false) : Array.Empty<Evidence>();
            var relevant=rdfRows.Where(r=>ruleChunks.Any(c=>c.ProvisionId==r.Source.ProvisionId)).ToArray();
            evidence.AddRange(await validator.ValidateAsync(relevant,AnswerKind.Rdf,scope,token).ConfigureAwait(false));
            foreach(var row in evidence.Where(e=>e.Evidence.RdfSource is not null))
            {
                var expectedChunk=ruleChunks.Single(c=>c.ProvisionId==row.Evidence.Source.ProvisionId);
                var rdfRules=expectedChunk==article?AnnualLeaveRules.Read(row.Evidence.Content):null;
                if(rdfRules is not null && rdfRules!=rules){confirmations.Add("PDF와 승인 RDF의 계산 규칙이 충돌합니다. 승인 규칙을 재검토해 주세요.");return Result(EvidenceStatus.Conflict,"Conflict");}
                if(AnnualLeaveRules.Normalize(row.Evidence.Content)!=AnnualLeaveRules.Normalize(expectedChunk.Content)) confirmations.Add("관련 승인 RDF를 원문과 동일한 계산 규칙으로 확정할 수 없습니다. 매핑/조건 검토가 필요합니다.");
            }
            if(years.HasValue)
            {
                var hireDate=input.HireDate!.Value;
                if(hireDate.Month==2&&hireDate.Day==29) confirmations.Add("2월 29일 입사자의 법적 기산일 처리 근거가 필요합니다. 달력 경과만 표시합니다.");
                if(years==0)
                {
                    periodStart=hireDate.ToString("yyyy-MM-dd");periodEnd=reference.ToString("yyyy-MM-dd");
                    Require(hireDate>=policyEffectiveDate.Value,"산정기간에 현재 규정 시행 전 기간이 포함됩니다. 해당 시점 규정을 확인해 주세요.");
                    var complete=months!.Value;
                    Require(input.PerfectCompletedMonths is >=0 && input.PerfectCompletedMonths<=complete,"완료된 월 중 실제 개근한 월 수를 확인해 주세요. 출근율로 개근 월 수를 추정하지 않습니다.");
                    Require(hireDate.Day<=28,"월말 입사자의 월 개근 산정 경계에 대한 규정 확인이 필요합니다.");
                    if(confirmations.Count==0) granted=input.PerfectCompletedMonths!.Value;
                }
                else
                {
                    var end=hireDate.AddYears(years.Value);var start=hireDate.AddYears(years.Value-1);
                    periodStart=start.ToString("yyyy-MM-dd");periodEnd=end.ToString("yyyy-MM-dd");
                    Require(start>=policyEffectiveDate.Value,"산정기간에 현재 규정 시행 전 기간이 포함됩니다. 해당 시점 규정을 확인해 주세요.");
                    Require(input.AttendancePeriodStart==start && input.AttendancePeriodEnd==end,"출근율 산정기간을 확인해 주세요: "+periodStart+" 이상 ~ "+periodEnd+" 미만. 다른 기간의 출근율을 대신 적용하지 않습니다.");
                    if(input.AttendancePercent<rules.Threshold) confirmations.Add("출근율 기준 미달은 월별 개근/발생일/소멸 기록이 필요합니다. 연 출근율만으로 월 개근을 추정하지 않습니다.");
                    if(confirmations.Count==0) granted=Math.Min(rules.Cap,rules.BaseDays+(years>=rules.SeniorYears?((years.Value-1)/rules.EveryYears)*rules.Increment:0));
                }
            }
            if(granted.HasValue && input.UsedDays>granted) {confirmations.Add("사용일수가 이 산정분 발생일수를 초과합니다. 사용분 귀속·이월·입력값을 확인해 주세요.");granted=null;}
            if(granted.HasValue) remaining=granted-input.UsedDays;
            await validator.RevalidateAsync(evidence.Where(e=>e.ApprovalGeneration is null).ToArray(),scope,token).ConfigureAwait(false);
            await validator.RevalidateAsync(evidence.Where(e=>e.ApprovalGeneration is not null).ToArray(),scope,token).ConfigureAwait(false);
            if(documents is IRegisteredPdfSource finalSource) await finalSource.ReadSnapshotPdfAsync(snapshot.DocumentId,snapshot.SnapshotId,snapshot.FileSha256,token).ConfigureAwait(false);
            return Result(granted.HasValue?EvidenceStatus.Supported:EvidenceStatus.Partial,granted.HasValue?"Calculated":"NeedsConfirmation");
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            granted=null;remaining=null;confirmations.Add("규정 원문·승인 상태를 검증하지 못했습니다. 오류를 해결한 뒤 다시 계산해 주세요.");
            return Result(EvidenceStatus.Error,"Error",ex is QueryValidationException q?q.Code:ex is RdfDataException r?r.Code:ex is DocumentImportException d?d.Code:ex.GetType().Name);
        }
    }
}



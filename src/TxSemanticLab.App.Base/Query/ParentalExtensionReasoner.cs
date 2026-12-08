using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

// A bounded conditional-rule composition, not an OWL engine or an individual eligibility decision.
// No evaluation IDs, gold answers, entitlement numbers, or private dataset IDs are read here.
public static class ParentalExtensionReasoner
{
    public const string Protocol="approved-shared-effect-alternatives-v1";
    public static bool IsRelevant(string question)
    {
        var q=DocumentQuestionAnalysis.Fold(question);
        return q.Contains("육아휴직",StringComparison.Ordinal)&&Regex.IsMatch(q,"연장|[0-9]+년[0-9]+개월")&&
            !Regex.IsMatch(q,"분할|나누|나눠|해고|폐업|도산|급여|복귀|증빙|계산")&&
            !(Regex.IsMatch(q,"기본|일반기간")&&!q.Contains("연장",StringComparison.Ordinal));
    }
    private static bool Personal(string question)=>Regex.IsMatch(DocumentQuestionAnalysis.Fold(question),"제가|저는|저도|나도|나는|우리|제아이|제자녀|입사|사용했|사용중|근무했|해당하나|해당되나");
    private static string Fold(string s)=>Regex.Replace(s.Normalize(),@"\s+","");
    private static int? Months(string s)
    {
        var m=Regex.Match(Fold(s),@"^(?:(\d+)년)?(?:(\d+)개월)?$");
        if(!m.Success||m.Length==0)return null;
        var years=m.Groups[1].Success?int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture):0;
        var months=m.Groups[2].Success?int.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture):0;
        var total=checked(years*12+months);return total is >0 and <=1200?total:null;
    }
    private static int? Window(Rule r,bool extended)
    {
        var prefix=extended?"연장후총육아휴직기간:":"기본육아휴직기간:";
        var text=Fold(r.Json.GetProperty("Effect").GetProperty("Window").GetString()!);
        if(!text.StartsWith(prefix,StringComparison.Ordinal))return null;
        text=text[prefix.Length..];if(!extended&&text.EndsWith("이내",StringComparison.Ordinal))text=text[..^2];
        return Months(text);
    }
    private static string Duration(int months)=>months%12==0?$"{months/12}년":months<12?$"{months}개월":$"{months/12}년 {months%12}개월";
    private sealed record Rule(RuleCandidate Candidate,JsonElement Json)
    {
        public string Id=>Candidate.Draft.RuleId;
        public string Action=>Json.GetProperty("Effect").GetProperty("Action").GetString()!;
        public string[] Strings(string k)=>Json.GetProperty(k).EnumerateArray().Select(x=>x.GetString()!).ToArray();
        public string[] Conditions=>Json.GetProperty("Conditions").EnumerateArray().Select(x=>x.GetProperty("Label").GetString()!).ToArray();
        public bool Blocked=>Json.GetProperty("ReviewAnnotations").GetProperty("ApplicabilityUnconfirmed").GetBoolean();
    }
    public static ReasonedConclusion? Derive(string question,QueryAnswer pdf,QueryAnswer rdf,EvidenceAgreement agreement,
        DocumentSnapshot document,RdfWorkflowSnapshot state,IReadOnlyList<VerifiedEvidence> validated)
    {
        using var performance = QueryPerformanceTrace.Start("Reasoning.Derive");
        if(!IsRelevant(question)||rdf.Claims.Count==0||agreement==EvidenceAgreement.Conflict||
            pdf.Status is EvidenceStatus.Error or EvidenceStatus.Conflict||rdf.Status is EvidenceStatus.Error or EvidenceStatus.Conflict)return null;
        var ids=pdf.Claims.Concat(rdf.Claims).Select(c=>c.EvidenceId).Distinct(StringComparer.Ordinal).ToArray();
        ReasonedConclusion Hold(string code,ReasoningStatus status=ReasoningStatus.Withheld,IReadOnlyList<string>? checks=null)=>new(status,
            status==ReasoningStatus.NeedsInformation?"개인에게 연장이 적용되는지는 현재 정보만으로 판단할 수 없습니다.":"현재 근거만으로 연장에 대한 통합 결론을 확정할 수 없습니다.",null,[],[],
            (checks??["현재 승인된 전체 연장 규칙과 연결된 PDF 원문을 확인해 주세요."]).Prepend(code switch
            {
                "ApprovalNotReady"=>"현재 자료의 승인 상태를 다시 확인해야 합니다.",
                "CompleteExtensionCatalogNotAdopted"=>"일반 연장 경우 전체를 설명할 승인 규칙이 충분히 채택되지 않았습니다.",
                "DurationEffectMismatch" or "PdfRdfDurationConflict"=>"원문과 승인 규칙의 기간 표현을 일관되게 확인하지 못했습니다.",
                "PersonalConditionsNotEstablished"=>"개인 상황에 필요한 조건과 아직 미확정인 세부 기준을 확인해야 합니다.",
                "PdfCrossCheckRequired"=>"연결된 PDF 원문을 함께 확인해야 합니다.",
                _=>"조건·규칙 간 관계·원문 연결을 추가 확인해야 합니다."
            }).ToArray(),ids,Protocol,[code]);
        try
        {
            if(state.Status!=DatasetStatus.Ready)return Hold("ApprovalNotReady");
            foreach(var a in new[]{pdf,rdf})
            foreach(var c in a.Claims)
            {
                var es=a.Evidence.Where(e=>e.Id==c.EvidenceId).ToArray();var vs=validated.Where(v=>v.Evidence.Id==c.EvidenceId).ToArray();
                if(es.Length!=1||vs.Length!=1||!es[0].Content.Contains(c.Quote,StringComparison.Ordinal)||
                    vs[0].SnapshotId!=document.SnapshotId||vs[0].FileSha256!=document.FileSha256||
                    es[0].Source.DocumentId!=document.DocumentId||es[0].Source.Revision!=document.Revision||es[0].Source.FileName!=document.FileName||
                    JsonSerializer.Serialize(es[0].Source)!=JsonSerializer.Serialize(vs[0].Evidence.Source)||es[0].Content!=vs[0].Evidence.Content||
                    JsonSerializer.Serialize(es[0].RdfSource)!=JsonSerializer.Serialize(vs[0].Evidence.RdfSource))return Hold("EvidenceBindingMismatch");
                if((a.Kind==AnswerKind.Pdf)!=(es[0].RdfSource is null))return Hold("SourceKindMismatch");
            }
            var adopted=validated.Where(v=>rdf.Claims.Any(c=>c.EvidenceId==v.Evidence.Id)).ToArray();
            if(adopted.Any(v=>v.Evidence.RdfSource?.DatasetId!=state.DatasetId||v.ApprovalGeneration!=state.GenerationId))return Hold("ApprovalOwnerOrGenerationMismatch");
            foreach(var v in adopted)
            {
                var candidate=state.Candidates.SingleOrDefault(c=>c.Draft.RuleId==v.Evidence.RdfSource!.RuleId);
                if(candidate?.Structured is not {ContractVersion:2} payload||payload.DatasetId!=state.DatasetId||payload.DocumentId!=document.DocumentId||v.Evidence.RdfSource!.RuleUri!="urn:txsemanticlab:rule:"+DocumentHash.Bytes(Encoding.UTF8.GetBytes(state.DatasetId+"\n"+candidate.Draft.RuleId)))return Hold("UnsupportedApprovalContract");
            }
            var rebuilt=RdfFactSummaryBuilder.Build(rdf.Claims,adopted,state,document);
            if(JsonSerializer.Serialize(rebuilt)!=JsonSerializer.Serialize(rdf.Facts))return Hold("FactProjectionMismatch");
            var rules=state.Candidates.Where(c=>c.Status==RuleReviewStatus.Approved&&!c.NeedsSourceRefresh&&c.Structured is {ContractVersion:2}&&c.Structured.DatasetId==state.DatasetId&&c.Structured.DocumentId==document.DocumentId)
                .Select(c=>{using var json=JsonDocument.Parse(c.Structured!.RuleJson);return new Rule(c,json.RootElement.Clone());}).ToArray();
            var ext=rules.Where(r=>r.Action=="MayExtendParentalLeaveMaximum").ToArray();
            if(ext.Length==0||!rdf.Facts.Any(f=>ext.Any(r=>r.Id==f.RuleId)))return null;
            var unknown=rdf.Facts.SelectMany(f=>f.UnconfirmedItems).Distinct(StringComparer.Ordinal).ToArray();
            if(Personal(question))return Hold("PersonalConditionsNotEstablished",ReasoningStatus.NeedsInformation,
                new[]{"확인하려는 연장 사유와 제1항의 대상·신청 조건 충족 여부를 알려주세요.","일반 규정의 연장 가능성과 개인별 허용 여부는 구분합니다."}.Concat(unknown).ToArray());
            var basis=rules.Where(r=>r.Action=="LimitOrdinaryParentalLeaveDuration").ToArray();
            if(ext.Any(r=>r.Json.GetProperty("RuleType").GetString()!="ParentalLeaveRule"||r.Json.GetProperty("Modality").GetString()!="PermittedChoice"||
                r.Json.GetProperty("Conditions").EnumerateArray().Any(c=>c.GetProperty("Kind").GetString()!="RequiredCondition"||
                    c.GetProperty("SourceBindingIds").GetArrayLength()==0||c.GetProperty("SourceBindingIds").EnumerateArray().Any(id=>
                        !r.Json.GetProperty("SourceBindings").EnumerateArray().Any(b=>b.GetProperty("BindingId").GetString()==id.GetString())))))
                return Hold("UnsupportedConditionalRuleSemantics");
            if(basis.Length!=1||basis[0].Blocked||ext.Any(r=>r.Blocked||r.Strings("RequiresRuleIds").Length>0||r.Strings("OverridesRuleIds").Length>0||
                !r.Strings("AppliesToRuleIds").SequenceEqual(new[]{basis[0].Id})))return Hold("ApprovedRelationIncompleteOrUnconfirmed");
            // Links are a completeness guard, never evidence that a person satisfies a condition.
            if(!basis[0].Strings("LinkedRuleIds").ToHashSet(StringComparer.Ordinal).SetEquals(ext.Select(r=>r.Id))||
                !rdf.Facts.Select(f=>f.RuleId).ToHashSet(StringComparer.Ordinal).SetEquals(ext.Select(r=>r.Id)))return Hold("CompleteExtensionCatalogNotAdopted");
            var total=ext.Select(r=>Window(r,true)).Distinct().ToArray();var basic=Window(basis[0],false);
            if(total.Length!=1||total[0] is not int months||basic is null||months<=basic)return Hold("DurationEffectMismatch");
            var common=ext[0].Conditions.Where(c=>ext.All(r=>r.Conditions.Contains(c,StringComparer.Ordinal))).ToArray();
            if(common.Length==0||ext.Any(r=>r.Conditions.Except(common,StringComparer.Ordinal).Count()==0))return Hold("ConditionalBranchesAmbiguous");
            if(pdf.Claims.Count==0)return Hold("PdfCrossCheckRequired");
            foreach(var rule in ext)
            {
                if(rule.Json.GetProperty("RuleId").GetString()!=rule.Id||rule.Json.GetProperty("Summary").GetString()!=rule.Candidate.Draft.Summary)return Hold("StructuredRuleMismatch");
                foreach(var binding in rule.Json.GetProperty("SourceBindings").EnumerateArray())
                {
                    var provision=binding.GetProperty("ProvisionId").GetString()!;var quote=binding.GetProperty("Quote").GetString()!;
                    var chunk=document.Chunks.Single(c=>c.ProvisionId==provision);var bound=rule.Candidate.Draft.Sources.Single(s=>s.ProvisionId==provision);
                    if(bound.DocumentId!=document.DocumentId||bound.SnapshotId!=document.SnapshotId||bound.FileSha256!=document.FileSha256||
                        bound.ContentHash!=chunk.ContentHash||DocumentHash.Text(chunk.Content)!=chunk.ContentHash||!chunk.Content.Contains(quote,StringComparison.Ordinal))return Hold("RulePdfBindingMismatch");
                    var clause=Regex.Match(quote,@"^.*?\.(?:\s|$)",RegexOptions.Singleline).Value.Trim();if(clause.Length==0)return Hold("UnsupportedPdfClauseForm");
                    if(!pdf.Claims.Any(c=>pdf.Evidence.Any(e=>e.Id==c.EvidenceId&&e.Source.DocumentId==document.DocumentId&&
                        (e.Source.ProvisionId==provision||provision.StartsWith(e.Source.ProvisionId+"/",StringComparison.Ordinal)))&&Fold(c.Quote).Contains(Fold(clause),StringComparison.Ordinal)))return Hold("AdoptedPdfDoesNotCoverRuleClause");
                    var transition=Regex.Matches(Fold(clause),@"(?<from>(?:\d+년)?(?:\d+개월)?)에서(?<to>(?:\d+년)?(?:\d+개월)?)로연장");
                    if(transition.Count!=1||Months(transition[0].Groups["from"].Value)!=basic||Months(transition[0].Groups["to"].Value)!=months)return Hold("PdfRdfDurationConflict");
                    foreach(var condition in rule.Conditions.Except(common,StringComparer.Ordinal))
                    {
                        var anchor=Fold(condition);if(anchor.EndsWith("인경우",StringComparison.Ordinal))anchor=anchor[..^3];
                        if(anchor.Length==0||!Fold(clause).Contains(anchor,StringComparison.Ordinal))return Hold("ConditionNotAnchoredInPdf");
                    }
                }
            }
            var branches=ext.Select(r=>new ReasoningBranch(r.Id,state.DatasetId,state.GenerationId,rdf.Facts.Single(f=>f.RuleId==r.Id).EvidenceId,
                r.Conditions.Except(common,StringComparer.Ordinal).ToArray(),r.Json.GetProperty("Effect").GetProperty("Window").GetString()!)).ToArray();
            return new(ReasoningStatus.GeneralRuleSupported,$"규정상 공통 대상·신청 조건을 충족하고 아래 연장 사유 중 하나에 해당하면 육아휴직을 총 {Duration(months)}로 연장할 수 있습니다.",months,
                common,branches,new[]{"이 결론은 일반 규정에 대한 조건부 결론이며 개인의 적용 자격을 확정하지 않습니다.","제1항의 대상·신청 조건과 구체적인 기간 종료일을 별도로 확인해야 합니다."}.Concat(unknown).Distinct(StringComparer.Ordinal).ToArray(),ids,Protocol,["CurrentApprovedSourcesVerified","CompleteDeclaredExtensionCatalog","SharedBaselineAndTotalEffect","AlternativeConditionalComposition","AdoptedPdfClauseAndDurationCrossChecked"]);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or OverflowException or QueryValidationException)
        {return Hold("UnsupportedOrChangedRuleStructure");}
    }
}

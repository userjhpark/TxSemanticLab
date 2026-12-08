using System.Text.Json;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Search;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class ParentalRuleSelectionTests
{
    private static readonly DocumentSnapshot Doc=SearchEngineTests.Snapshot(text:"제1장 합성\n제79조 (육아휴직)\n육아휴직 나이 학년 신청 기간 복귀 조건.\n제7조 (연차유급휴가)\n연차 출근율 기준.");
    private static (RdfWorkflowSnapshot State,VerifiedEvidence[] Rows) Fixture()
    {
        var spec=new[]{
            ("preg-x","AllowPregnancyProtectionLeave","임신 모성 보호","임신 모성 보호 신청 조건이며 개인별 적용은 확인한다.",false),
            ("age-x","AllowChildcareLeaveByAge","나이 기준","합성 만 9세 이하 자녀 양육 신청 조건이다. 판단 기준일 미확정.",false),
            ("grade-x","AllowChildcareLeaveByGrade","학년 기준","합성 3학년 이하 자녀 양육 신청 조건이며 나이와 또는 관계다.",false),
            ("tenure-x","ExceptionToLeavePermissionDuty","계속근로 예외","합성 계속근로 7개월 미만이면 허용 의무의 예외이며 자동 금지는 아니다.",false),
            ("duration-x","LimitOrdinaryParentalLeaveDuration","기본 기간","합성 기본 기간은 14개월 이내이며 근속기간에 포함한다.",false),
            ("service-x","IncludeParentalLeaveInServicePeriod","근속 포함","휴직 기간은 근속기간에 포함한다.",false),
            ("both-x","MayExtendParentalLeaveMaximum","부모 각각 사용","부모 각각 합성 기간을 사용하는 경우 총 합성 기간까지 연장 가능하다.",false),
            ("single-x","MayExtendParentalLeaveMaximum","한부모","한부모의 합성 연장 조건이며 부모 각각 사용을 요구하지 않는다.",false),
            ("disabled-x","MayExtendParentalLeaveMaximum","중증 장애아동 부모","중증 장애아동 부모는 한부모 조건 없이 합성 기간으로 연장 가능하다.",false),
            ("split-x","MayUseInFourPartsWithThreeSplits","분할 사용","분할 적용 범위는 미확정이다.",true),
            ("treat-x","ProhibitDismissalOrDisadvantageBecauseOfLeave","불리한 처우 금지","휴직을 이유로 한 해고와 불리한 처우를 금지한다. 단서 범위 미확정.",false),
            ("during-x","ProhibitDismissalDuringParentalLeave","휴직 중 해고 금지","휴직 기간 중 해고 금지이며 단서 범위 미확정.",false),
            ("business-x","ReviewExceptionWhenBusinessCannotContinue","사업 계속 불가","사업 계속 불가 단서 범위 미확정이며 자동 적용하지 않는다.",true),
            ("return-x","ReturnToSameWorkOrSamePayJob","복귀","같은 업무 또는 같은 수준 임금 직무로 복귀한다. 비교 기준 미확정.",false),
            ("benefit-x","CooperateWithBenefitEvidence","급여 증빙 협조","회사는 급여 증빙서류 제공 등에 협조한다. 수급 자격은 미확정.",false)};
        var candidates=new List<RuleCandidate>();var rows=new List<VerifiedEvidence>();
        foreach(var(id,action,title,summary,blocked) in spec)
        {
            var applies=action=="ExceptionToLeavePermissionDuty"?new[]{"preg-x","age-x","grade-x"}:action=="MayExtendParentalLeaveMaximum"?new[]{"duration-x"}:Array.Empty<string>();
            var body=JsonSerializer.Serialize(new{RuleType="ParentalLeaveRule",Title=title,Effect=new{Action=action},AppliesToRuleIds=applies,RequiresRuleIds=Array.Empty<string>(),LinkedRuleIds=id=="duration-x"?new[]{"both-x","single-x","disabled-x"}:Array.Empty<string>(),OverridesRuleIds=Array.Empty<string>(),
                ReviewAnnotations=new{ApplicabilityUnconfirmed=blocked,UnconfirmedItems=new[]{new{Label="Synthetic unresolved item"}}}});
            var binding=new StructuredReviewBinding(2,"synthetic",3,"unused",[],"digest",Doc.DocumentId,"snapshot-digest","uri:"+id,body,"","",[]);
            candidates.Add(new(TxSemanticLab.Test.Win.Knowledge.RdfWorkflowTests.Draft(Doc,id,79,summary),1,RuleReviewStatus.Approved,"review","approval",false,binding));
            foreach(var suffix in new[]{"/paragraph/1","/paragraph/1/item/2"})
            {
                var source=new SourceReference(Doc.DocumentId,Doc.Revision,Doc.DocumentId+"/main/article/79"+suffix,Doc.FileName,1,1);
                rows.Add(new(new("R"+(rows.Count+1).ToString("D2"),summary,source,[],new("synthetic","generation",id,"urn:"+id,"approved.ttl","ontology.ttl")),Doc.SnapshotId,Doc.FileSha256,"generation"));
            }
        }
        return(new(1,"synthetic","generation",null,candidates,[]),rows.ToArray());
    }
    [TestMethod]
    [DataRow("육아휴직 자녀 나이 기준은?","age-x,grade-x,tenure-x")]
    [DataRow("육아휴직 입사 2개월도 신청 가능한가요?","tenure-x")]
    [DataRow("육아휴직 기본 기간은?","duration-x")]
    [DataRow("육아휴직 연장할 수 있는 경우는?","both-x,single-x,disabled-x")]
    [DataRow("육아휴직 한부모 연장은?","single-x")]
    [DataRow("육아휴직 중증 장애아동 부모 연장은?","disabled-x")]
    [DataRow("육아휴직 부모 각각 사용하면 연장은?","both-x")]
    [DataRow("육아휴직 종료 후 어떤 직무로 복귀하나요?","return-x")]
    [DataRow("육아휴직 임신 모성 보호는?","preg-x,tenure-x")]
    [DataRow("육아휴직 불리한 처우 해고 금지는?","treat-x,during-x")]
    [DataRow("육아휴직 급여 증빙 협조는?","benefit-x")]
    [DataRow("육아휴직 근속기간 포함은?","service-x")]
    public void ConditionalApprovedRulesAndExceptionsArePreserved(string question,string expected)
    {
        var(s,rows)=Fixture();var result=ApprovedRuleSelection.Select(question,Doc,s,rows);
        CollectionAssert.AreEquivalent(expected.Split(','),result.Items.Select(i=>i.Evidence.RdfSource!.RuleId).ToArray());
        Assert.IsTrue(result.Items.All(i=>i.Evidence.Source.ProvisionId.EndsWith("/item/2")&&i.Evidence.Warnings.Any(w=>w.StartsWith("RdfUnconfirmedReviewItem:"))));
        using var f=new QueryFixture();var context=new RagContextBuilder().Build(AnswerKind.Rdf,result.Items,question);var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var output=JsonSerializer.Serialize(new{claims=new[]{new{evidenceId=result.Items[0].Evidence.Id,passageId="S01"}}});
        var retained=ApprovedRuleSelection.Retain(context,output,validator.ValidateClaims(output,context),result.RequiredEvidenceIds);
        Assert.HasCount(result.Items.Count,validator.ValidateClaims(retained.Selection,context));
        Assert.IsEmpty(ApprovedRuleSelection.Retain(context,"{\"claims\":[]}",[],result.RequiredEvidenceIds).Additions);
    }
    [TestMethod]
    [DataRow("육아휴직 분할 사용 가능한가요?")]
    [DataRow("사업을 계속할 수 없으면 육아휴직 중 해고 가능한가요?")]
    [DataRow("육아휴직 대상은 모두 누구인가요?")]
    public void UnknownScopeOrOversizedConditionalSetRequiresReview(string question)
    {
        var(s,rows)=Fixture();var result=ApprovedRuleSelection.Select(question,Doc,s,rows);Assert.IsEmpty(result.Items);
        Assert.IsTrue(result.Diagnostics.Any(d=>d.StartsWith("ParentalReviewRequired:")));
    }
    [TestMethod]
    [DataRow("연차가 며칠인가요?")]
    [DataRow("제7조 육아휴직 기준은?")]
    [DataRow("오늘 날씨는?")]
    public void OutsideScopeNeverSelectsFirstParentalRule(string question)
    {var(s,rows)=Fixture();Assert.IsEmpty(ApprovedRuleSelection.Select(question,Doc,s,rows).Items);}
    [TestMethod]
    [DataRow("both-x")]
    [DataRow("single-x")]
    [DataRow("disabled-x")]
    [DataRow("duration-x")]
    public void GenericExtensionQuestionNeverTurnsPartialRetrievalIntoCompleteCases(string missingId)
    {
        var(s,rows)=Fixture();var filtered=rows.Where(r=>r.Evidence.RdfSource!.RuleId!=missingId).ToArray();
        var result=ApprovedRuleSelection.Select("육아휴직 연장 가능한 경우는?",Doc,s,filtered);
        Assert.IsEmpty(result.Items);Assert.IsTrue(result.Diagnostics.Any(d=>d.StartsWith("ParentalReviewRequired:")));
    }
    [TestMethod]
    public void MissingDependencyAndOldApprovalCannotBecomeAnswer()
    {
        var(s,rows)=Fixture();Assert.IsEmpty(ApprovedRuleSelection.Select("육아휴직 나이는?",Doc,s,rows.Where(r=>r.Evidence.RdfSource!.RuleId!="tenure-x").ToArray()).Items);
        Assert.ThrowsExactly<QueryValidationException>(()=>ApprovedRuleSelection.Select("육아휴직 나이는?",Doc,s with{GenerationId="old"},rows));
        var pending=s with{Candidates=s.Candidates.Select(c=>c.Draft.RuleId=="age-x"?c with{Status=RuleReviewStatus.Pending}:c).ToArray()};
        Assert.ThrowsExactly<QueryValidationException>(()=>ApprovedRuleSelection.Select("육아휴직 나이는?",Doc,pending,rows));
    }
}

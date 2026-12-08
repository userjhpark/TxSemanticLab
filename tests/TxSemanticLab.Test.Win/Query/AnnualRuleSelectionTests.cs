using System.Text.Json;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Search;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class AnnualRuleSelectionTests
{
    private static readonly DocumentSnapshot Doc = SearchEngineTests.Snapshot(text:
        "제1장 합성\n제87조 (연차유급휴가)\n연차 출근율 개근 업무상 부상 임신 육아휴직 관련 합성 규정.\n제4조 (육아휴직)\n육아휴직 대상 규정.");
    private static (RdfWorkflowSnapshot State, VerifiedEvidence[] Rows) Fixture()
    {
        var spec = new[] {
            ("base-x","GrantBaseLeave","합성 출근율 조건이면 기본 유급 17일이다."),
            ("month-new","GrantPerCompleteMonth","계속근로 기간 미만 조건과 월 개근이면 합성 2일이다."),
            ("month-low","GrantPerCompleteMonth","출근율 미만 조건과 월 개근이면 합성 2일이다."),
            ("add-x","AddToParagraphOneLeave","합성 근속 조건을 충족하면 기본 휴가에 가산한다."),
            ("cap-x","CapIncludingSeniorityAddition","가산을 포함한 합성 총 상한은 31일이다."),
            ("request-x","GrantAtRequestedTime","직원 청구 시기 원칙이며 사업 운영 예외는 별도다."),
            ("wage-x","PayOrdinaryOrAverageWageAsProvided","규정에 따른 통상임금 또는 평균임금이다."),
            ("business-x","MayChangeRequestedTime","막대한 사업 운영 지장이 있는 경우만 시기 변경 가능하다."),
            ("injury-x","DeemAttendanceForParagraphsOneAndTwo","업무상 부상 휴업은 출근율 및 월 개근에만 출근 간주한다."),
            ("pregnancy-x","DeemAttendanceForParagraphsOneAndTwo","임신 법정 휴업은 출근 간주한다."),
            ("parental-x","DeemAttendanceForParagraphsOneAndTwo","육아휴직 법정 기간은 출근 간주한다."),
            ("expiry-x","ExpireIfUnusedSubjectToExceptions","일반 행사기간이 지나면 소멸한다. 별도 기한과 회사 책임 예외가 있다."),
            ("window-x","UseFirstServiceYearEndInsteadOfGeneralWindow","신입 월 개근 휴가의 별도 사용기한이며 새 기간을 부여하지 않는다."),
            ("fault-x","DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault","회사 책임으로 못 사용한 경우 소멸 예외이며 자동 보상은 아니다.") };
        var candidates=new List<RuleCandidate>();var rows=new List<VerifiedEvidence>();
        foreach(var (id,action,summary) in spec)
        {
            string[] applies=id switch {"window-x"=>["month-new"],_=>[]};
            string[] requires=id=="add-x"?["base-x"]:[];
            var targets = id switch {
                "add-x"=>new[]{("base-x","TotalGrantedDays","AddToBaseGrant")},
                "cap-x"=>new[]{("base-x","TotalGrantedDays","LimitTotalIncludingAddition"),("add-x","TotalGrantedDays","LimitTotalIncludingAddition")},
                "business-x"=>new[]{("request-x","RequestedTime","MayChangeWhenConditionsSatisfied")},
                "window-x"=>new[]{("expiry-x","ExerciseWindow","UseFirstServiceYearEnd")},
                "fault-x"=>new[]{("expiry-x","Expiry","DoNotExpireWhenConditionsSatisfied"),("window-x","Expiry","DoNotExpireWhenConditionsSatisfied")},_=>[]};
            var body=JsonSerializer.Serialize(new{RuleType="AnnualLeaveRule",Title=summary,Effect=new{Action=action},AppliesToRuleIds=applies,RequiresRuleIds=requires,LinkedRuleIds=Array.Empty<string>(),
                AnnualSemantics=new{Version=1,EntitlementGroup=action=="GrantPerCompleteMonth"?new{GroupId="monthly-x",AggregationPolicy="OncePerCompletedMonth"}:null,
                    ScopedRelations=targets.Select(t=>new{TargetRuleId=t.Item1,TargetAspect=t.Item2,Treatment=t.Item3,Trigger="ConditionsSatisfied"})}});
            var binding=new StructuredReviewBinding(2,"synthetic",3,"unused",[],"digest",Doc.DocumentId,"snapshot-digest","uri:"+id,body,"","",[]);
            candidates.Add(new(TxSemanticLab.Test.Win.Knowledge.RdfWorkflowTests.Draft(Doc,id,87,summary),1,RuleReviewStatus.Approved,"review","approval",false,binding));
            foreach(var suffix in new[]{"/paragraph/1","/paragraph/1/item/2"})
            {
                var source=new SourceReference(Doc.DocumentId,Doc.Revision,Doc.DocumentId+"/main/article/87"+suffix,Doc.FileName,1,1);
                rows.Add(new(new("R"+(rows.Count+1).ToString("D2"),summary,source,[],new("synthetic","generation",id,"urn:"+id,"approved.ttl","ontology.ttl")),Doc.SnapshotId,Doc.FileSha256,"generation"));
            }
        }
        return(new(1,"synthetic","generation",null,candidates,[]),rows.ToArray());
    }
    [TestMethod]
    [DataRow("연차 출근율 기준의 기본 일수는?","base-x,add-x,cap-x")]
    [DataRow("연차 최대 일수는?","cap-x,add-x,base-x")]
    [DataRow("입사 1년 미만 연차는?","month-new,window-x,fault-x")]
    [DataRow("연차 출근율 미만이면?","month-low,expiry-x,fault-x")]
    [DataRow("연차 월 개근은?","month-new,month-low")]
    [DataRow("연차 사용기한은?","expiry-x,window-x,fault-x")]
    [DataRow("연차 회사 책임 소멸은?","expiry-x,window-x,fault-x")]
    [DataRow("연차 청구 시기는?","request-x,business-x")]
    [DataRow("연차 임금은?","wage-x")]
    [DataRow("업무상 부상은 연차 산정 시 출근 인정되나요?","injury-x")]
    [DataRow("임신 휴업은 연차 출근 간주되나요?","pregnancy-x")]
    [DataRow("육아휴직은 연차 출근 간주되나요?","parental-x")]
    public void QuestionChoosesTypedConditionalRelations_WithoutAnswerTable(string question,string expected)
    {
        var(s,rows)=Fixture();var result=ApprovedRuleSelection.Select(question,Doc,s,rows);
        CollectionAssert.AreEqual(expected.Split(','),result.Items.Select(i=>i.Evidence.RdfSource!.RuleId).ToArray());
        Assert.IsTrue(result.Items.All(i=>i.Evidence.Source.ProvisionId.EndsWith("/item/2")));
        using var f=new QueryFixture();var context=new RagContextBuilder().Build(AnswerKind.Rdf,result.Items,question);var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var output=JsonSerializer.Serialize(new{claims=new[]{new{evidenceId=result.Items[0].Evidence.Id,passageId="S01"}}});
        var retained=ApprovedRuleSelection.Retain(context,output,validator.ValidateClaims(output,context),result.RequiredEvidenceIds);
        Assert.HasCount(result.Items.Count,validator.ValidateClaims(retained.Selection,context));
        Assert.IsEmpty(ApprovedRuleSelection.Retain(context,"{\"claims\":[]}",[],result.RequiredEvidenceIds).Additions);
    }
    [TestMethod]
    [DataRow("오늘 날씨는?")]
    [DataRow("부모 사망 휴가는?")]
    [DataRow("제4조 육아휴직 대상은?")]
    public void OutsideSourceScopeNeverUsesAnnualRules(string q)
    {var(s,rows)=Fixture();Assert.IsEmpty(ApprovedRuleSelection.Select(q,Doc,s,rows).Items);}
    [TestMethod]
    public void MissingApprovedDependency_AndStaleInputCannotBecomeAnswer()
    {
        var(s,rows)=Fixture();var fewer=rows.Where(r=>r.Evidence.RdfSource!.RuleId!="cap-x").ToArray();
        Assert.IsEmpty(ApprovedRuleSelection.Select("연차 기본 일수는?",Doc,s,fewer).Items);
        Assert.ThrowsExactly<QueryValidationException>(()=>ApprovedRuleSelection.Select("연차 기본 일수는?",Doc,s with{GenerationId="old"},rows));
        var pending=s with{Candidates=s.Candidates.Select(c=>c.Draft.RuleId=="base-x"?c with{Status=RuleReviewStatus.Pending}:c).ToArray()};
        Assert.ThrowsExactly<QueryValidationException>(()=>ApprovedRuleSelection.Select("연차 기본 일수는?",Doc,pending,rows));
    }
}

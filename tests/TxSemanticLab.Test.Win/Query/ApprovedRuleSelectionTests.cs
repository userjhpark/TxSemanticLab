using System.Text.Json;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Search;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class ApprovedRuleSelectionTests
{
    private static readonly DocumentSnapshot Doc = SearchEngineTests.Snapshot(text:
        "제1장 합성\n제72조 (경조휴가)\n부모 사망 및 본인과 자녀 결혼의 합성 기준이다.\n제9조 (연차유급휴가)\n연차 규정이다.\n제4조 (육아휴직)\n육아휴직 기준이다.");
    private static (RdfWorkflowSnapshot State, VerifiedEvidence[] Rows) Fixture()
    {
        var spec = new[] {
            ("parent", "LeaveDaysRule", "본인 및 배우자의 부모 사망", "부모 사망이면 직원 신청에 따라 유급 7일이다.", Array.Empty<string>()),
            ("self", "LeaveDaysRule", "본인의 결혼", "본인 결혼이면 직원 신청에 따라 유급 9일이다.", Array.Empty<string>()),
            ("child", "LeaveDaysRule", "자녀의 결혼", "자녀 결혼이면 직원 신청에 따라 유급 2일이다.", Array.Empty<string>()),
            ("start", "StartChoiceRule", "사망 휴가 시작일", "사망이면 발생일 또는 다음 날에 시작한다. 평일 근무 종료 후에는 다음 날이다.", new[]{"parent"}),
            ("principle", "TimingPrincipleRule", "연속 사용 원칙", "연속 사용이 원칙이며 사망 개시 예외는 별도로 적용한다.", new[]{"parent","self","child"}),
            ("exception", "StartExceptionRule", "평일 근무 종료 후", "사망이 평일 근무 종료 후 발생하면 다음 날부터 연속 사용한다.", new[]{"parent"}) };
        var candidates = new List<RuleCandidate>(); var rows = new List<VerifiedEvidence>();
        foreach (var (id,type,title,summary,applies) in spec)
        {
            var body = JsonSerializer.Serialize(new { RuleType=type,Title=title,AppliesToRuleIds=applies,LinkedRuleIds=new[]{"principle"} });
            var structured = new StructuredReviewBinding(2,"synthetic",2,"unused",[],"digest",Doc.DocumentId,"snapshot-digest","uri:"+id,body,"","",[]);
            candidates.Add(new(TxSemanticLab.Test.Win.Knowledge.RdfWorkflowTests.Draft(Doc,id,72,summary),1,RuleReviewStatus.Approved,"review","approval",false,structured));
            // Deliberately duplicate summary with two source rows, and use non-production IDs,
            // article numbers and day values to detect accidental answer-table dependence.
            foreach (var suffix in new[]{"/paragraph/1", "/paragraph/1/item/2"})
            {
                var source = new SourceReference(Doc.DocumentId,Doc.Revision,Doc.DocumentId+"/main/article/72"+suffix,Doc.FileName,1,1);
                rows.Add(new(new("R"+(rows.Count+1).ToString("D2"),summary,source,[],new("synthetic","generation",id,"urn:"+id,"approved.ttl","ontology.ttl")),Doc.SnapshotId,Doc.FileSha256,"generation"));
            }
        }
        return (new(1,"synthetic","generation",null,candidates,[]),rows.ToArray());
    }
    [TestMethod]
    [DataRow("부모님이 돌아가시면 며칠인가요?", "parent")]
    [DataRow("배우자의 부모님이 돌아가시면?", "parent")]
    [DataRow("제가 결혼하면 며칠인가요?", "self")]
    [DataRow("자녀가 결혼하면 며칠인가요?", "child")]
    public void CorrectEventRule_PrecedesLinkedConditions_AndDuplicateSourcesUseOneSlot(string question,string expected)
    {
        var (state,rows)=Fixture();var result=ApprovedRuleSelection.Select(question,Doc,state,rows);
        Assert.AreEqual(expected,result.Items[0].Evidence.RdfSource!.RuleId);
        Assert.AreEqual(result.Items.Count,result.Items.Select(i=>i.Evidence.RdfSource!.RuleId).Distinct().Count());
        Assert.IsTrue(result.Items.All(i=>i.Evidence.Source.ProvisionId.EndsWith("/item/2")));
        Assert.IsLessThanOrEqualTo(3,result.Items.Count);
        if(expected=="parent")CollectionAssert.Contains(result.Items.Select(i=>i.Evidence.RdfSource!.RuleId).ToArray(),"start");
        else Assert.IsFalse(result.Items.Any(i=>i.Evidence.RdfSource!.RuleId is "start" or "exception"));
    }
    [TestMethod]
    [DataRow("연차가 며칠인가요?")]
    [DataRow("육아휴직 대상은?")]
    [DataRow("날씨는 어떤가요?")]
    [DataRow("제9조 부모 사망 관련 규정은?")]
    [DataRow("제720조 경조휴가 내용은?")]
    [DataRow("조부모가 돌아가시면 며칠인가요?")]
    [DataRow("부모가 아닌 자녀가 사망하면?")]
    [DataRow("결혼과 사망 휴가는?")]
    public void UnrelatedOrAmbiguousScope_NeverSelectsFirstApprovedRule(string question)
    {
        var (state,rows)=Fixture();Assert.IsEmpty(ApprovedRuleSelection.Select(question,Doc,state,rows).Items);
    }
    [TestMethod]
    public void DeathTimingWithoutParticipant_DoesNotInventDays_AndExplicitArticleKeepsChildBindings()
    {
        var (state,rows)=Fixture();var timing=ApprovedRuleSelection.Select("사망 휴가는 언제부터 시작하나요?",Doc,state,rows);
        Assert.HasCount(3,timing.Items);Assert.IsFalse(timing.Items.Any(i=>i.Evidence.RdfSource!.RuleId is "parent" or "self" or "child"));
        var explicitResult=ApprovedRuleSelection.Select("제72조 부모 사망 휴가는?",Doc,state,rows); Assert.IsNotEmpty(explicitResult.Items,string.Join(";",explicitResult.Diagnostics)+";"+string.Join(",",Doc.Chunks.Where(c=>c.Kind==DocumentChunkKind.Article).Select(c=>c.ProvisionId))); Assert.AreEqual("parent",explicitResult.Items[0].Evidence.RdfSource!.RuleId);
    }
    [TestMethod]
    public void RetentionIsSeparateFromModelChoice_AndReusesUnchangedCitationValidator()
    {
        using var f=new QueryFixture();var (state,rows)=Fixture();var selection=ApprovedRuleSelection.Select("부모님이 돌아가시면?",Doc,state,rows);
        var context=new RagContextBuilder().Build(AnswerKind.Rdf,selection.Items,"부모 사망");
        var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var chosen=context.Items.Last();var output=JsonSerializer.Serialize(new{claims=new[]{new{evidenceId=chosen.Verified.Evidence.Id,passageId="S01"}}});
        var original=validator.ValidateClaims(output,context);
        var retained=ApprovedRuleSelection.Retain(context,output,original,selection.RequiredEvidenceIds);
        Assert.HasCount(2,retained.Additions);Assert.HasCount(3,validator.ValidateClaims(retained.Selection,context));
        Assert.IsTrue(retained.Additions.All(a=>a.ModelSelection==output&&a.Kind==AnswerKind.Rdf));
        Assert.IsEmpty(ApprovedRuleSelection.Retain(context,"{\"claims\":[]}",[],selection.RequiredEvidenceIds).Additions);
        Assert.ThrowsExactly<QueryValidationException>(()=>validator.ValidateClaims("{\"claims\":[{\"evidenceId\":\"R99\",\"passageId\":\"S01\"}]}",context));
    }
    [TestMethod]
    public void UnapprovedOrOldGenerationInput_IsRejectedEvenIfLexicallyRelevant()
    {
        var (state,rows)=Fixture();var first=state.Candidates[0];
        var pending=state with{Candidates=state.Candidates.Select(c=>c==first?c with{Status=RuleReviewStatus.Pending}:c).ToArray()};
        Assert.ThrowsExactly<QueryValidationException>(()=>ApprovedRuleSelection.Select("부모 사망",Doc,pending,rows));
        Assert.ThrowsExactly<QueryValidationException>(()=>ApprovedRuleSelection.Select("부모 사망",Doc,state with{GenerationId="next"},rows));
    }
    [TestMethod]
    public async Task ArticleTemplate_IncludesExactAndChildSources_ButNotSiblingNumberPrefixes()
    {
        using var f=new QueryFixture("제1장 합성\n제1조 (청록 휴가)\n① 합성 조건이다.\n1. 청록 사건은 합성 기준이다.\n제10조 (별개 규칙)\n합성 별개 기준이다.");
        var article=f.Document.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article&&c.ArticleNo==1);
        var child=f.Document.Chunks.Single(c=>c.ProvisionId==article.ProvisionId+"/paragraph/1/item/1");
        RdfRuleDraft Draft(string id,DocumentChunk c)=>new(id,"합성 승인 요약",[new(f.Document.DocumentId,f.Document.SnapshotId,f.Document.Revision,c.ProvisionId,f.Document.FileName,c.PageStart,c.PageEnd,f.Document.FileSha256,c.ContentHash)]);
        var path=Path.Combine(f.Root,"subtree.json");
        await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new CandidateJson(1,[Draft("exact",article),Draft("child",child),TxSemanticLab.Test.Win.Knowledge.RdfWorkflowTests.Draft(f.Document,"sibling",10)])));
        var state=await f.Workflow.ImportCandidatesAsync(QueryFixture.Dataset,path,"synthetic-reviewer","Synthetic subtree test only");
        foreach(var id in state.Candidates.Select(c=>c.Draft.RuleId))
        {
            var reviewing=await f.Workflow.BeginReviewAsync(QueryFixture.Dataset,id,1,"synthetic-reviewer","Synthetic only");var c=reviewing.Candidates.Single(c=>c.Draft.RuleId==id);
            await f.Workflow.DecideAsync(QueryFixture.Dataset,id,c.Version,c.ReviewDigest!,RuleReviewDecision.Approve,"synthetic-reviewer","Synthetic only");
        }
        var rows=await new ApprovedRdfQueryService(f.Workflow).QueryAsync(new("rules-by-provision-v1",new Dictionary<string,string>{["datasetId"]=QueryFixture.Dataset,["documentId"]=f.Document.DocumentId,["provisionId"]=article.ProvisionId}));
        CollectionAssert.AreEquivalent(new[]{"exact","child"},rows.Select(e=>e.RdfSource!.RuleId).ToArray());
    }

}

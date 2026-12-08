using System.Text.Json;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Knowledge;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class ApprovedReadGroupTests
{
    private static async Task Seed(RdfApprovalWorkflow wf,QueryFixture f,string dataset,string text,bool approve,string id="same-id")
    {
        var path=Path.Combine(f.Root,Guid.NewGuid()+".json");
        await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new CandidateJson(1,[RdfWorkflowTests.Draft(f.Document,id,1,text)])));
        await wf.ImportCandidatesAsync(dataset,path,"synthetic","synthetic read grouping");
        if(!approve)return;
        var s=await wf.BeginReviewAsync(dataset,id,1,"synthetic","synthetic read grouping");var c=s.Candidates.Single(c=>c.Draft.RuleId==id);
        await wf.DecideAsync(dataset,id,c.Version,c.ReviewDigest!,RuleReviewDecision.Approve,"synthetic","synthetic read grouping");
    }
    private static RdfQueryRequest Query(QueryScope scope)=>new("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=scope.DatasetId,["documentId"]=scope.DocumentId});
    [TestMethod]
    public async Task OriginalDatasetRuleUrisAndGenerationsSurviveGrouping_EvenWhenRuleIdsCollide()
    {
        using var f=new QueryFixture();var a=new RdfApprovalWorkflow(Path.Combine(f.Root,"a"),f.Registry);var b=new RdfApprovalWorkflow(Path.Combine(f.Root,"b"),f.Registry);
        await Seed(a,f,"data-a","합성 청록 대상은7일이다.",true);await Seed(b,f,"data-b","합성 주황 대상은9일이다.",true);
        var group=new ApprovedRdfReadScope(a,"group",f.Document.DocumentId,new Dictionary<string,RdfApprovalWorkflow>{{"data-a",a},{"data-b",b}});var scope=new QueryScope("group",f.Document.DocumentId);
        var rows=await group.QueryAsync(Query(scope));Assert.HasCount(2,rows);Assert.AreEqual(2,rows.Select(e=>e.Id).Distinct().Count());
        Assert.AreEqual(2,rows.Select(e=>e.RdfSource!.RuleUri).Distinct().Count());Assert.IsTrue(rows.All(e=>e.RdfSource!.DatasetId!="group"));
        var v=new EvidenceValidator(f.Registry,a,group);var verified=await v.ValidateAsync(rows,AnswerKind.Rdf,scope);await v.RevalidateAsync(verified,scope);
        Assert.AreEqual(2,verified.Select(e=>e.ApprovalGeneration).Distinct().Count());
        var trace=group.Trace(Query(scope),true);Assert.HasCount(2,trace.SourceQueries);Assert.IsTrue(trace.SourceQueries.All(t=>t.Executed));
        var byId=await group.QueryAsync(new("rules-by-id-v1",new Dictionary<string,string>{{"datasetId","group"},{"ruleId","same-id"}}));Assert.HasCount(2,byId);
    }
    [TestMethod]
    public async Task PendingAndInvalidatedRulesExcluded_StalePreviouslyAdoptedGenerationFails()
    {
        using var f=new QueryFixture();var a=new RdfApprovalWorkflow(Path.Combine(f.Root,"a"),f.Registry);var b=new RdfApprovalWorkflow(Path.Combine(f.Root,"b"),f.Registry);
        await Seed(a,f,"a","합성 승인 요약",true);await Seed(b,f,"b","합성 미승인 요약",false);
        var group=new ApprovedRdfReadScope(a,"group",f.Document.DocumentId,new Dictionary<string,RdfApprovalWorkflow>{{"a",a},{"b",b}});var scope=new QueryScope("group",f.Document.DocumentId);
        var rows=await group.QueryAsync(Query(scope));Assert.HasCount(1,rows);Assert.AreEqual("a",rows[0].RdfSource!.DatasetId);
        var v=new EvidenceValidator(f.Registry,a,group);var verified=await v.ValidateAsync(rows,AnswerKind.Rdf,scope);
        var state=await a.GetStateAsync("a");await a.InvalidateAsync("a","same-id",state.Candidates.Single().Version,"synthetic","isolated synthetic invalidation");
        Assert.IsEmpty(await group.QueryAsync(Query(scope)));
        await Assert.ThrowsExactlyAsync<QueryValidationException>(()=>v.RevalidateAsync(verified,scope));
    }
    [TestMethod]
    public async Task UnknownDatasetWrongDocumentOrForeignGenerationCannotEnterReadGroup()
    {
        using var f=new QueryFixture();var a=new RdfApprovalWorkflow(Path.Combine(f.Root,"a"),f.Registry);var b=new RdfApprovalWorkflow(Path.Combine(f.Root,"b"),f.Registry);
        await Seed(a,f,"a","합성 승인 요약",true);await Seed(b,f,"b","합성 승인 요약2",true);
        var group=new ApprovedRdfReadScope(a,"group",f.Document.DocumentId,new Dictionary<string,RdfApprovalWorkflow>{{"a",a},{"b",b}});var scope=new QueryScope("group",f.Document.DocumentId);
        Assert.ThrowsExactly<QueryValidationException>(()=>group.Resolve(scope,"foreign"));
        Assert.ThrowsExactly<QueryValidationException>(()=>group.DatasetIds(new("group","wrong-document")));
        var row=(await group.QueryAsync(Query(scope)))[0];var source=row.RdfSource!;
        var forged=new Evidence(row.Id,row.Content,row.Source,row.Warnings,new(source.DatasetId,"old-generation",source.RuleId,source.RuleUri,source.RdfFileName,source.OntologyFileName));
        await Assert.ThrowsExactlyAsync<QueryValidationException>(()=>new EvidenceValidator(f.Registry,a,group).ValidateAsync([forged],AnswerKind.Rdf,scope));
    }
    [TestMethod]
    public async Task ExcessCombinedConditionSetRequiresReview_AndNeverBecomesGeneralConversation()
    {
        using var f=new QueryFixture();var a=new RdfApprovalWorkflow(Path.Combine(f.Root,"a"),f.Registry);var b=new RdfApprovalWorkflow(Path.Combine(f.Root,"b"),f.Registry);
        await Seed(a,f,"a","합성 첫 조건이다.",true,"a1");await Seed(a,f,"a","합성 둘째 조건이다.",true,"a2");
        await Seed(b,f,"b","합성 셋째 조건이다.",true,"b1");await Seed(b,f,"b","합성 넷째 조건이다.",true,"b2");
        var group=new ApprovedRdfReadScope(a,"group",f.Document.DocumentId,new Dictionary<string,RdfApprovalWorkflow>{{"a",a},{"b",b}});var scope=new QueryScope("group",f.Document.DocumentId);
        var result=await new QueryOrchestrator(new QueryFixture.SearchStub(),group,f.Model,f.Registry,a,group).ExecuteAsync(new("제1조 합성 규칙을 모두 설명해 주세요",new()),scope);
        Assert.AreEqual(EvidenceStatus.Partial,result.Rdf.Status);Assert.IsEmpty(result.Rdf.Claims);Assert.IsNull(result.Conversation);
        Assert.IsTrue(result.Rdf.Warnings.Contains("ReadGroupReviewRequired:ApplicableRuleSetExceedsContextLimit"));
        Assert.AreEqual(EvidenceStatus.Partial,result.Integrated.Status);
    }
    [TestMethod]
    public async Task ReadFingerprintTracksChangeInAnyMember_NotAnApprovalGeneration()
    {
        using var f=new QueryFixture();var a=new RdfApprovalWorkflow(Path.Combine(f.Root,"a"),f.Registry);var b=new RdfApprovalWorkflow(Path.Combine(f.Root,"b"),f.Registry);
        await Seed(a,f,"a","합성 승인",true);await Seed(b,f,"b","합성 대기",false);
        var group=new ApprovedRdfReadScope(a,"group",f.Document.DocumentId,new Dictionary<string,RdfApprovalWorkflow>{{"a",a},{"b",b}});var scope=new QueryScope("group",f.Document.DocumentId);
        var before=await group.FingerprintAsync(scope);await b.BeginReviewAsync("b","same-id",1,"synthetic","isolated synthetic review");
        var after=await group.FingerprintAsync(scope);Assert.AreNotEqual(before,after);StringAssert.StartsWith(after,"read-group-sha256:");
        var rows=await group.QueryAsync(Query(scope));Assert.HasCount(1,rows);Assert.AreNotEqual(after,rows[0].RdfSource!.DatasetVersionId);
    }

}

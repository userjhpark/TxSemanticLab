using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Query;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass,DoNotParallelize]
public sealed class ApprovalGraphValidationCacheTests
{
    private static ActivityListener Listen(Action full,Action reused)
    {
        var listener=new ActivityListener{ShouldListenTo=s=>s.Name=="TxSemanticLab.QueryPerformance",Sample=(ref ActivityCreationOptions<ActivityContext> _)=>ActivitySamplingResult.AllData,
            ActivityStopped=a=>{if(a.OperationName=="Approval.GraphValidationFull")full();if(a.OperationName=="Approval.GraphValidationReuse")reused();}};
        ActivitySource.AddActivityListener(listener);return listener;
    }
    private static RdfQueryRequest Request(QueryFixture f)=>new("rules-by-document-v1",new Dictionary<string,string>{{"datasetId",QueryFixture.Dataset},{"documentId",f.Document.DocumentId}});
    private static string VersionDirectory(QueryFixture f,string generation)=>Path.Combine(Path.GetDirectoryName(Directory.GetFiles(f.Root,"current.json",SearchOption.AllDirectories).Single())!,"versions",generation);

    [TestMethod]
    public async Task SameBytesReuseGraphProof_ButFreshSourceChecksAndSnapshotObjectsRemain()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");
        var full=0;var reuse=0;var reads=0;using var listener=Listen(()=>full++,()=>reuse++);f.Registry.OnLoad=()=>reads++;
        var a=await f.Workflow.GetStateAsync(QueryFixture.Dataset);var b=await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        Assert.AreEqual(1,full);Assert.AreEqual(1,reuse);Assert.AreEqual(4,reads);
        Assert.AreNotSame(a,b);Assert.AreEqual(JsonSerializer.Serialize(a),JsonSerializer.Serialize(b));
    }

    [TestMethod]
    public async Task CallerMutationCannotPoisonAnyCachedSnapshotOrHistory()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");
        var first=await f.Workflow.GetStateAsync(QueryFixture.Dataset);var serialized=JsonSerializer.Serialize(first);
        ((IList<RuleCandidate>)first.Candidates).Clear();((IList<RuleHistoryEvent>)first.History).Clear();
        var next=await f.Workflow.GetStateAsync(QueryFixture.Dataset);Assert.AreEqual(serialized,JsonSerializer.Serialize(next));
        Assert.HasCount(1,await new ApprovedRdfQueryService(f.Workflow).QueryAsync(Request(f)));
    }

    [TestMethod,DataRow("state.json"),DataRow("manifest.json"),DataRow("approved.ttl"),DataRow("ontology.ttl")]
    public async Task SameGenerationSameSizeTimestampPreservedTamperIsRejected_AndProofCleared(string file)
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var state=await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        var path=Path.Combine(VersionDirectory(f,state.GenerationId),file);var original=await File.ReadAllBytesAsync(path);var stamp=File.GetLastWriteTimeUtc(path);var tampered=original.ToArray();tampered[0]^=1;
        await File.WriteAllBytesAsync(path,tampered);File.SetLastWriteTimeUtc(path,stamp);
        Assert.AreEqual("WorkflowIntegrityFailed",(await Assert.ThrowsExactlyAsync<RdfDataException>(()=>f.Workflow.GetStateAsync(QueryFixture.Dataset))).Code);
        await File.WriteAllBytesAsync(path,original);File.SetLastWriteTimeUtc(path,stamp);
        var full=0;using var listener=Listen(()=>full++,()=>{});await f.Workflow.GetStateAsync(QueryFixture.Dataset);Assert.AreEqual(1,full);
    }

    [TestMethod,DataRow("facts"),DataRow("schema"),DataRow("history")]
    public async Task RehashedCommitAtSameGenerationMustRepeatGraphAndHistoryValidation(string target)
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var state=await f.Workflow.GetStateAsync(QueryFixture.Dataset);var dir=VersionDirectory(f,state.GenerationId);
        var manifestPath=Path.Combine(dir,"manifest.json");var manifest=JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!;
        var name=target=="history"?"state.json":target=="schema"?"ontology.ttl":"approved.ttl";var path=Path.Combine(dir,name);
        if(target=="history")
        {
            var json=JsonNode.Parse(await File.ReadAllTextAsync(path))!;json["History"]![0]!["Hash"]="forged history chain";await File.WriteAllTextAsync(path,json.ToJsonString());
        }
        else await File.AppendAllTextAsync(path,"\n<urn:synthetic:forged> <urn:synthetic:predicate> \"changed\" .\n");
        manifest[target=="history"?"StateHash":target=="schema"?"OntologyHash":"FactsHash"]=DocumentHash.Bytes(await File.ReadAllBytesAsync(path));
        await File.WriteAllTextAsync(manifestPath,manifest.ToJsonString());
        var full=0;using var listener=Listen(()=>full++,()=>{});
        Assert.AreEqual("WorkflowIntegrityFailed",(await Assert.ThrowsExactlyAsync<RdfDataException>(()=>f.Workflow.GetStateAsync(QueryFixture.Dataset))).Code);Assert.AreEqual(1,full);
    }

    [TestMethod]
    public async Task OriginalDocumentChangeStillWithdrawsFacts_WhenGraphProofWasWarm()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var before=await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        f.Registry.Documents[f.Document.DocumentId]=Search.SearchEngineTests.Snapshot(revision:"Rev.2");
        Assert.IsEmpty(await new ApprovedRdfQueryService(f.Workflow).QueryAsync(Request(f)));
        var after=await f.Workflow.GetStateAsync(QueryFixture.Dataset);Assert.AreNotEqual(before.GenerationId,after.GenerationId);
        Assert.IsTrue(after.Candidates.All(c=>c.NeedsSourceRefresh&&c.Status==RuleReviewStatus.NeedsRevision));
    }

    [TestMethod]
    public async Task OtherWorkflowEditingRejectingAndApproving_InvalidatesWarmProofAndOldEvidence()
    {
        using var f=new QueryFixture();await f.Import("old synthetic summary");var query=new ApprovedRdfQueryService(f.Workflow);var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var old=await validator.ValidateAsync(await query.QueryAsync(Request(f)),AnswerKind.Rdf,f.Scope);var before=await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        var other=new RdfApprovalWorkflow(Path.Combine(f.Root,"Data","Workflow"),f.Registry);
        var candidate=(await other.EditAsync(QueryFixture.Dataset,"approved",before.Candidates[0].Version,RdfWorkflowTests.Draft(f.Document,"approved",summary:"new synthetic summary"),"synthetic-reviewer","Synthetic cache test")).Candidates[0];
        Assert.IsEmpty(await query.QueryAsync(Request(f)));
        Assert.AreEqual("ApprovalChangedDuringQuery",(await Assert.ThrowsExactlyAsync<QueryValidationException>(()=>validator.RevalidateAsync(old,f.Scope))).Code);
        candidate=(await other.BeginReviewAsync(QueryFixture.Dataset,"approved",candidate.Version,"synthetic-reviewer","Synthetic cache test")).Candidates[0];
        candidate=(await other.DecideAsync(QueryFixture.Dataset,"approved",candidate.Version,candidate.ReviewDigest!,RuleReviewDecision.Reject,"synthetic-reviewer","Synthetic cache test")).Candidates[0];
        Assert.IsEmpty(await query.QueryAsync(Request(f)));Assert.AreEqual(RuleReviewStatus.Rejected,(await f.Workflow.GetStateAsync(QueryFixture.Dataset)).Candidates[0].Status);
        candidate=(await other.BeginReviewAsync(QueryFixture.Dataset,"approved",candidate.Version,"synthetic-reviewer","Synthetic cache test")).Candidates[0];
        await other.DecideAsync(QueryFixture.Dataset,"approved",candidate.Version,candidate.ReviewDigest!,RuleReviewDecision.Approve,"synthetic-reviewer","Synthetic cache test");
        var current=(await query.QueryAsync(Request(f))).Single();Assert.AreEqual("new synthetic summary",current.Content);Assert.AreNotEqual(old[0].ApprovalGeneration,current.RdfSource!.DatasetVersionId);
    }

    [TestMethod]
    public async Task DifferentDatasetsCannotShareTheValidationProof()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");
        var path=Path.Combine(f.Root,"second.json");await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new CandidateJson(1,[RdfWorkflowTests.Draft(f.Document,"second")])));
        await f.Workflow.ImportCandidatesAsync("synthetic-other",path,"synthetic-reviewer","Synthetic cache test");
        var full=0;using var listener=Listen(()=>full++,()=>{});
        Assert.AreEqual(QueryFixture.Dataset,(await f.Workflow.GetStateAsync(QueryFixture.Dataset)).DatasetId);
        Assert.AreEqual("synthetic-other",(await f.Workflow.GetStateAsync("synthetic-other")).DatasetId);
        Assert.AreEqual(QueryFixture.Dataset,(await f.Workflow.GetStateAsync(QueryFixture.Dataset)).DatasetId);Assert.AreEqual(3,full);
    }
}

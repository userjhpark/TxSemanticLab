using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace TxSemanticLab.Test.Win.Evaluation;

// Operator actions are deliberately opt-in and excluded from ordinary regression runs.
[TestClass,TestCategory("LocalPdf"),TestCategory("LocalAuthorizedArticle58"),DoNotParallelize]
public sealed class AuthorizedArticle58ApprovalTests
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    private const string Dataset="article58-conditions-review-20261114";
    private const string Doc="stage11-local-document";
    private const string Actor="user-authorized:article58-v3-current-chat";
    private static string Required(string name)=>Environment.GetEnvironmentVariable(name)??throw new InvalidOperationException(name+" is required.");
    private static void Authorize()
    {
        if(Environment.GetEnvironmentVariable("TXSEMANTICLAB_AUTHORIZE_ARTICLE58")!="approve-fifteen-reviewed-rules-candidate-v3")Assert.Inconclusive("Explicit current-user approval authorization required.");
    }
    private static RdfQueryRequest Request()=>new("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=Dataset,["documentId"]=Doc});
    private static FileDocumentRegistry Registry(string workspace)=>new(Path.Combine(workspace,"Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
    private static void CopyTree(string source,string target)
    {
        if(Directory.Exists(target))throw new IOException("Never overwrite preserved workflow.");
        Directory.CreateDirectory(target);
        foreach(var f in Directory.GetFiles(source))if(!f.EndsWith(".lock",StringComparison.Ordinal))File.Copy(f,Path.Combine(target,Path.GetFileName(f)));
        foreach(var d in Directory.GetDirectories(source))CopyTree(d,Path.Combine(target,Path.GetFileName(d)));
    }

    [TestMethod]
    public async Task ApproveFifteenUserReviewedV3Rules_PreserveArtifacts_AndVerifySourcesAndExclusions()
    {
        Authorize();var workspace=Required("TXSEMANTICLAB_APPROVED_WORKSPACE");var artifacts=Required("TXSEMANTICLAB_APPROVAL_ARTIFACTS");
        using var authorization=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(artifacts,"authorization.json")));
        var registry=Registry(workspace);var root=Path.Combine(workspace,"Data","RDF","Workflow");var workflow=new RdfApprovalWorkflow(root,registry);
        var state=await workflow.GetStateAsync(Dataset);Assert.HasCount(15,state.Candidates);
        var expectedIds=authorization.RootElement.GetProperty("ApprovedRuleIds").EnumerateArray().Select(x=>x.GetString()!).ToArray();Assert.HasCount(15,expectedIds);
        CollectionAssert.AreEquivalent(expectedIds,state.Candidates.Select(c=>c.Draft.RuleId).ToArray());
        foreach(var c in state.Candidates)
        {
            Assert.AreEqual(2,c.Structured!.ContractVersion);Assert.AreEqual(3,c.Structured.CandidateRevision);Assert.AreEqual(authorization.RootElement.GetProperty("PackageDigest").GetString(),c.Structured.PackageDigest);
            Assert.IsFalse(c.NeedsSourceRefresh);
            foreach(var file in c.Structured.Files)Assert.AreEqual(authorization.RootElement.GetProperty("FileHashes").GetProperty(file.FileName).GetString(),await DocumentHash.FileAsync(Path.Combine(c.Structured.PackageDirectory,file.FileName)));
        }
        var before=new RdfApprovalWorkflow(Path.Combine(artifacts,"before-workflow"),registry);var beforeState=await before.GetStateAsync(Dataset);
        Assert.IsTrue(beforeState.Candidates.All(c=>c.Status==RuleReviewStatus.Pending));Assert.IsEmpty(await new ApprovedRdfQueryService(before).QueryAsync(Request()));
        if(!Directory.Exists(Path.Combine(artifacts,"before-export")))await before.ExportApprovedAsync(Dataset,Path.Combine(artifacts,"before-export"));
        var transitions=new List<object>();
        foreach(var id in expectedIds)
        {
            state=await workflow.GetStateAsync(Dataset);var candidate=state.Candidates.Single(c=>c.Draft.RuleId==id);
            if(candidate.Status==RuleReviewStatus.Pending)
            {
                state=await workflow.BeginReviewAsync(Dataset,id,candidate.Version,Actor,"User explicitly approved all fifteen source-compared article58 v3 rules in current chat; review exact bound payload.");
                candidate=state.Candidates.Single(c=>c.Draft.RuleId==id);
            }
            if(candidate.Status==RuleReviewStatus.InReview)
            {
                var context=await workflow.GetReviewContextAsync(Dataset,id);Assert.AreEqual(candidate.ReviewDigest,context.DraftDigest);
                state=await workflow.DecideAsync(Dataset,id,candidate.Version,context.DraftDigest,RuleReviewDecision.Approve,Actor,"Execute explicit current-user authorization for this reviewed Rule; no other approval or gold change.");
            }
            else Assert.AreEqual(RuleReviewStatus.Approved,candidate.Status);
            var count=state.Candidates.Count(c=>c.Status==RuleReviewStatus.Approved);var rows=await new ApprovedRdfQueryService(workflow).QueryAsync(Request());
            Assert.IsTrue(rows.All(e=>state.Candidates.Single(c=>c.Draft.RuleId==e.RdfSource!.RuleId).Status==RuleReviewStatus.Approved));
            transitions.Add(new{RuleId=id,ApprovedCount=count,PublishedEvidenceCount=rows.Count,Generation=state.GenerationId});
            await File.AppendAllTextAsync(Path.Combine(artifacts,"approval-progress.log"),DateTimeOffset.UtcNow.ToString("O")+" "+id+" approved-count="+count+"\n");
        }
        state=await workflow.GetStateAsync(Dataset);Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Approved));
        var query=new ApprovedRdfQueryService(new RdfApprovalWorkflow(root,registry));var approvedRows=await query.QueryAsync(Request());
        Assert.AreEqual(15,approvedRows.Select(e=>e.RdfSource!.RuleId).Distinct().Count());
        foreach(var e in approvedRows)
        {
            Assert.IsTrue(e.Source.ProvisionId.StartsWith(Doc+"/main/article/58",StringComparison.Ordinal));
            var inspection=await workflow.InspectApprovedRuleAsync(Dataset,state.GenerationId,e.RdfSource!.RuleId,e.RdfSource.RuleUri);
            Assert.AreEqual(e.Content,inspection.Summary);Assert.IsGreaterThan(0,inspection.Rows.Count);
        }
        if(!Directory.Exists(Path.Combine(artifacts,"after-export")))await workflow.ExportApprovedAsync(Dataset,Path.Combine(artifacts,"after-export"));
        using var facts=new Graph();new TurtleParser().Load(facts,Path.Combine(artifacts,"after-export","approved.ttl"));
        Assert.AreEqual(15,facts.GetTriplesWithPredicateObject(new UriNode(new Uri(RdfVocabulary.RdfType)),new UriNode(new Uri(RdfVocabulary.Namespace+"Rule"))).Count());
        const string ns="urn:txsemanticlab:review:condition:v1:";
        Assert.AreEqual(37,facts.GetTriplesWithPredicate(new UriNode(new Uri(ns+"resolutionStatus"))).Count());
        Assert.AreEqual(2,facts.GetTriplesWithPredicateObject(new UriNode(new Uri(ns+"applicabilityUnconfirmed")),facts.CreateLiteralNode("true",new Uri("http://www.w3.org/2001/XMLSchema#boolean"))).Count());
        var scopeCheck=(VDS.RDF.Query.SparqlResultSet)facts.ExecuteQuery("PREFIX rv: <"+ns+"> ASK { ?r rv:sourceComparisonReview ?m; ?relation ?t. ?m rv:applicabilityUnconfirmed true. VALUES ?relation {rv:appliesToRule rv:overridesRule rv:requiresRule} }");
        Assert.IsFalse(scopeCheck.Result);
        Assert.IsTrue(state.Candidates.All(c=>System.Text.Json.JsonDocument.Parse(c.Structured!.RuleJson).RootElement.GetProperty("ReviewAnnotations").GetProperty("ReviewStatus").GetString()=="SourceComparedNotApproved"));
        Assert.AreEqual(0,facts.GetTriplesWithPredicateObject(new UriNode(new Uri("urn:txsemanticlab:review:condition:v1:status")),facts.CreateLiteralNode("Pending")).Count());
        var stale=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>workflow.InspectApprovedRuleAsync(Dataset,beforeState.GenerationId,approvedRows[0].RdfSource!.RuleId,approvedRows[0].RdfSource!.RuleUri));Assert.AreEqual("StaleEvidence",stale.Code);
        if(!Directory.Exists(Path.Combine(artifacts,"approved-workflow-preserved")))CopyTree(root,Path.Combine(artifacts,"approved-workflow-preserved"));
        // Probe exclusion only on copies. Never invalidate the user's live approved dataset.
        var unapprovedRoot=Path.Combine(artifacts,"unapproved-reference-probe");CopyTree(root,unapprovedRoot);var unapproved=new RdfApprovalWorkflow(unapprovedRoot,registry);
        var c0=state.Candidates.First();await unapproved.InvalidateAsync(Dataset,c0.Draft.RuleId,c0.Version,"isolated-verification-probe","Copy-only unapproved-reference exclusion test; live approval remains unchanged.");
        var invalidatedRows=await new ApprovedRdfQueryService(unapproved).QueryAsync(Request());
        Assert.IsFalse(invalidatedRows.Any(e=>e.RdfSource!.RuleId==c0.Draft.RuleId));
        var invalidatedState=await unapproved.GetStateAsync(Dataset);
        Assert.IsTrue(invalidatedRows.All(e=>invalidatedState.Candidates.Single(c=>c.Draft.RuleId==e.RdfSource!.RuleId).Status==RuleReviewStatus.Approved));
        var sourceRoot=Path.Combine(artifacts,"old-source-probe");CopyTree(root,sourceRoot);
        var current=(await registry.LoadCurrentAsync(Doc))!;var simulated=new TxSemanticLab.Test.Win.Knowledge.RdfFixture.Registry();
        simulated.Documents[Doc]=new(current.DocumentId,current.Revision,current.FileName,Guid.NewGuid().ToString("N"),current.SnapshotId,current.ImportedAt.AddSeconds(1),current.FileSha256,current.ParserVersion,current.BodyStartPage,current.Pages,current.Chunks,current.Warnings);
        var outdated=new RdfApprovalWorkflow(sourceRoot,simulated);Assert.IsEmpty(await new ApprovedRdfQueryService(outdated).QueryAsync(Request()));
        Assert.IsTrue((await outdated.GetStateAsync(Dataset)).Candidates.All(c=>c.Status==RuleReviewStatus.NeedsRevision));
        Assert.IsTrue((await workflow.GetStateAsync(Dataset)).Candidates.All(c=>c.Status==RuleReviewStatus.Approved));
        var history=await workflow.GetHistoryAsync(Dataset);Assert.AreEqual(15,history.Count(h=>h.Action=="Approve"));
        await File.WriteAllTextAsync(Path.Combine(artifacts,"approval-verification.json"),JsonSerializer.Serialize(new
        {
            DatasetId=Dataset,DocumentId=Doc,ContractVersion=2,ApprovedRules=15,PendingRules=0,Actor,
            BeforeGeneration=beforeState.GenerationId,AfterGeneration=state.GenerationId,Transitions=transitions,
            EvidenceRows=approvedRows.Count,DistinctApprovedRules=15,SourceBindingsValidated=true,ApprovalEvents=15,HistoryEvents=history.Count,RemainingPublishedRowsAfterIsolatedInvalidation=invalidatedRows.Count,
            ApprovedTriples=facts.Triples.Count,UnconfirmedItems=37,BlockedApplicabilityRules=2,BlockedAutomaticScopeRelations=0,CandidateRevision=3,OldGenerationRejected=true,
            IsolatedUnapprovedReferenceExcluded=true,SimulatedOldSourceExcluded=true,LiveApprovedStateUnchangedByProbes=true,
            ActualRdfApprovalPerformed=true,QuestionGoldChanged=false,PrivateDataLocalOnly=true
        },Json));
    }
}

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalLlm"),TestCategory("LocalParentalApprovalComparison"),DoNotParallelize]
public sealed class Article58ApprovalEvaluationTests
{
    [TestMethod]
    public async Task SamePdfQuestionsModelsAndIndexes_BeforePendingVersusAfterApproved_SavePairedEvaluation()
    {
        var workspace=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVED_WORKSPACE");var artifacts=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVAL_ARTIFACTS");var models=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        if(string.IsNullOrWhiteSpace(workspace)||string.IsNullOrWhiteSpace(artifacts)||string.IsNullOrWhiteSpace(models))Assert.Inconclusive("Opt-in paired evaluation workspace required.");
        var phase=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVAL_EVAL_PHASE")??"both";
        var configs=new[]{new EvaluationConfiguration("Qwen3-Cpu-SQLite",new(LlmModel.Qwen3,DevicePolicy.Cpu,SearchEngine.SQLite)),new("Qwen3-Cpu-Lucene",new(LlmModel.Qwen3,DevicePolicy.Cpu,SearchEngine.Lucene)),new("Phi4Mini-Cpu-SQLite",new(LlmModel.Phi4Mini,DevicePolicy.Cpu,SearchEngine.SQLite)),new("Qwen3-GpuPreferred-SQLite",new(LlmModel.Qwen3,DevicePolicy.GpuPreferred,SearchEngine.SQLite))};
        foreach(var name in phase=="both"?new[]{"before","after"}:new[]{phase})
        {
            Assert.IsTrue(name is "before" or "after");var rdfRoot=name=="before"?Path.Combine(artifacts,"before-rdf"):Path.Combine(workspace,"Data","RDF");
            using var services=ApplicationServices.CreateDefault(Path.Combine(artifacts,"Config",name+".json"),Path.Combine(workspace,"Data","Documents"),Path.Combine(workspace,"Data","Index","PdfSearch"),rdfRoot,models);
            var state=await services.RdfWorkflow!.GetStateAsync("article58-conditions-review-20261114");Assert.AreEqual(name=="before"?0:15,state.Candidates.Count(c=>c.Status==RuleReviewStatus.Approved));
            var suite=Path.Combine(artifacts,"q01-q15.json");var runner=new LocalEvaluationRunner(services.Queries!,services.DocumentSearch!,services.Explorer!,services.Documents!,services.SearchIndexes!,services.RdfWorkflow!);
            var report=await runner.RunAsync(suite,Path.Combine(artifacts,"evaluation-"+name),new("article58-conditions-review-20261114","stage11-local-document"),configs,progress:message=>File.AppendAllText(Path.Combine(artifacts,"evaluation-progress.log"),DateTimeOffset.UtcNow.ToString("O")+" "+name+" "+message+"\n"));
            Assert.HasCount(60,report.Observations);Assert.IsTrue(report.Observations.All(o=>o.Execution is not null||o.ErrorCode is not null));
            Assert.IsTrue(report.Summaries.All(s=>s.ConfirmedFactAccuracy.Denominator==9));
            Assert.AreEqual(ExpectedReviewStatus.PendingHumanReview,report.Suite.Cases.Single(c=>c.Id=="Q14").ReviewStatus);
            Assert.IsTrue(report.Suite.Cases.Where(c=>int.Parse(c.Id[1..])<=5).All(c=>!c.AccuracyEligible));
            var current=await services.RdfWorkflow.GetStateAsync("article58-conditions-review-20261114");Assert.AreEqual(state.GenerationId,current.GenerationId);
            await File.WriteAllTextAsync(Path.Combine(artifacts,"evaluation-"+name,"completed.json"),JsonSerializer.Serialize(new{Observations=60,ApprovedRules=name=="before"?0:15,GoldChanged=false,PrivateDataLocalOnly=true}));
        }
    }
}

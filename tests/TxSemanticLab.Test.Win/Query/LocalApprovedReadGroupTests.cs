using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),DoNotParallelize]
public sealed class LocalApprovedReadGroupTests
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    private static string Required(string key)=>Environment.GetEnvironmentVariable(key)??throw new InvalidOperationException("Explicit local path required: "+key);
    [TestMethod,TestCategory("LocalApprovedReadGroup")]
    public async Task SamePdfOriginalApprovals_AllFifteenQuestionsSelectOnlyTheirDatasetAndKeepSourceNavigation()
    {
        var workspace=Required("TXSEMANTICLAB_APPROVED_WORKSPACE");var artifacts=Required("TXSEMANTICLAB_APPROVAL_ARTIFACTS");var manifest=Required("TXSEMANTICLAB_READ_GROUP_MANIFEST");
        var registry=new FileDocumentRegistry(Path.Combine(workspace,"Data/Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var wf=new RdfApprovalWorkflow(Path.Combine(workspace,"Data/RDF/Workflow"),registry);var read=ApprovedRdfReadScope.Load(wf,registry,manifest);
        var scope=new QueryScope(read.GroupId!,"stage11-local-document");var states=await read.StatesAsync(scope);Assert.AreEqual(38,states.Sum(s=>s.Candidates.Count(c=>c.Status==RuleReviewStatus.Approved)));
        var fingerprint=await read.FingerprintAsync(scope);var explorer=new EvidenceExplorerService(registry,registry,wf,read);
        var rows=await read.QueryAsync(new("rules-by-document-v1",new Dictionary<string,string>{{"datasetId",scope.DatasetId},{"documentId",scope.DocumentId}}));
        Assert.AreEqual(38,rows.Select(e=>(e.RdfSource!.DatasetId,e.RdfSource.RuleId)).Distinct().Count());Assert.AreEqual(rows.Count,rows.Select(e=>e.Id).Distinct().Count());
        var model=new QueryFixture.ModelStub{Respond=(prompt,_)=>
        {
            if(prompt.StartsWith("Choose",StringComparison.Ordinal))return Task.FromResult("{\"articleNumber\":null}");
            if(prompt.StartsWith("Extract",StringComparison.Ordinal))return Task.FromResult("{\"keywords\":[\"합성\"]}");
            if(!prompt.StartsWith("Select",StringComparison.Ordinal))throw new InvalidOperationException("Review/error must not become general chat.");
            using var data=JsonDocument.Parse(prompt[(prompt.IndexOf('\n')+1)..]);var id=data.RootElement.GetProperty("evidence")[0].GetProperty("id").GetString();
            return Task.FromResult(JsonSerializer.Serialize(new{claims=new[]{new{evidenceId=id,passageId="S01"}}}));
        }};
        var queries=new QueryOrchestrator(new QueryFixture.SearchStub(),read,model,registry,wf,read);using var suite=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(artifacts,"q01-q15.json")));var diagnostics=new List<object>();
        foreach(var c in suite.RootElement.GetProperty("Cases").EnumerateArray())
        {
            var id=c.GetProperty("Id").GetString()!;var question=c.GetProperty("Question").GetString()!;var result=await queries.ExecuteAsync(new(question,new()),scope);
            Assert.IsTrue(result.Rdf.Status is EvidenceStatus.Partial or EvidenceStatus.Supported,string.Join(";",result.Rdf.Warnings));Assert.IsNotEmpty(result.Rdf.Claims);
            var article=int.Parse(id[1..])<=5?50:int.Parse(id[1..])<=10?45:58;
            Assert.IsTrue(result.Rdf.Evidence.All(e=>e.Source.ProvisionId.StartsWith(scope.DocumentId+"/main/article/"+article+"/",StringComparison.Ordinal)||e.Source.ProvisionId==scope.DocumentId+"/main/article/"+article));
            Assert.HasCount(1,result.Rdf.Evidence.Select(e=>e.RdfSource!.DatasetId).Distinct().ToArray());Assert.IsNull(result.Conversation);Assert.HasCount(3,result.RdfTrace!.SourceQueries);
            foreach(var e in result.Rdf.Evidence)
            {
                var inspected=await explorer.InspectAsync(result,e.Id);Assert.IsNotNull(inspected.Rdf);Assert.AreEqual(e.RdfSource!.DatasetVersionId,inspected.Rdf.GenerationId);
                var node=inspected.Rdf.Nodes.First(n=>n.PdfSource is not null);var original=await explorer.ReadGraphSourceAsync(node,inspected);Assert.AreEqual(original.Snapshot.FileSha256,result.EvidenceBindings.Single(b=>b.EvidenceId==e.Id).FileSha256);
            }
            diagnostics.Add(new{CaseId=id,ExpectedArticle=article,RuleIds=result.Rdf.Evidence.Select(e=>e.RdfSource!.RuleId),DatasetIds=result.Rdf.Evidence.Select(e=>e.RdfSource!.DatasetId),Facts=result.Rdf.Facts,Trace=result.RdfTrace});
        }
        foreach(var q in new[]{"육아휴직 분할 사용 가능한가요?","사업을 계속할 수 없으면 육아휴직 중 해고할 수 있나요?"})
        {
            var result=await queries.ExecuteAsync(new(q,new()),scope);Assert.AreEqual(EvidenceStatus.Partial,result.Rdf.Status);Assert.IsEmpty(result.Rdf.Claims);Assert.IsNull(result.Conversation);
        }
        Assert.AreEqual(fingerprint,await read.FingerprintAsync(scope));
        await File.WriteAllTextAsync(Path.Combine(artifacts,"read-group-preflight.json"),JsonSerializer.Serialize(new{GroupId=scope.DatasetId,ReadFingerprint=fingerprint,Sources=states.Select(s=>new{DatasetId=s.DatasetId,Generation=s.GenerationId,Rules=s.Candidates.Count,History=s.History.Count}),Questions=diagnostics,SourceNavigationAndGraphBindingsVerified=true,ApprovalChanged=false},Json));
    }
    [TestMethod,TestCategory("LocalLlm"),TestCategory("LocalApprovedReadGroupModels")]
    public async Task SamePdfFifteenQuestions_ActualQwenPhiAndCuda_SaveGroupedComparison()
    {
        var workspace=Required("TXSEMANTICLAB_APPROVED_WORKSPACE");var artifacts=Required("TXSEMANTICLAB_APPROVAL_ARTIFACTS");var manifest=Required("TXSEMANTICLAB_READ_GROUP_MANIFEST");var models=Required("TXSEMANTICLAB_MODEL_ROOT");
        using var app=ApplicationServices.CreateDefault(Path.Combine(artifacts,"Config/after.json"),Path.Combine(workspace,"Data/Documents"),Path.Combine(workspace,"Data/Index/PdfSearch"),Path.Combine(workspace,"Data/RDF"),models,manifest);
        var scope=new QueryScope("employment-approved-45-50-58","stage11-local-document");var fingerprint=await app.Queries!.ApprovedReadScope.FingerprintAsync(scope);
        var configs=new[]{new EvaluationConfiguration("Qwen3-Cpu-SQLite",new(LlmModel.Qwen3,DevicePolicy.Cpu,SearchEngine.SQLite)),new("Qwen3-Cpu-Lucene",new(LlmModel.Qwen3,DevicePolicy.Cpu,SearchEngine.Lucene)),new("Phi4Mini-Cpu-SQLite",new(LlmModel.Phi4Mini,DevicePolicy.Cpu,SearchEngine.SQLite)),new("Qwen3-GpuPreferred-SQLite",new(LlmModel.Qwen3,DevicePolicy.GpuPreferred,SearchEngine.SQLite))};
        var runner=new LocalEvaluationRunner(app.Queries,app.DocumentSearch!,app.Explorer!,app.Documents!,app.SearchIndexes!,app.RdfWorkflow!);
        var report=await runner.RunAsync(Path.Combine(artifacts,"q01-q15.json"),Path.Combine(artifacts,"evaluation-after"),scope,configs,progress:message=>File.AppendAllText(Path.Combine(artifacts,"evaluation-progress.log"),DateTimeOffset.UtcNow.ToString("O")+" "+message+"\n"));
        Assert.HasCount(60,report.Observations);Assert.IsTrue(report.FederatedApprovedRead);Assert.HasCount(3,report.ApprovedSources);Assert.AreEqual(38,report.ApprovedSources.Sum(s=>s.ApprovedRules));
        Assert.AreEqual(fingerprint,await app.Queries.ApprovedReadScope.FingerprintAsync(scope));
        var expectedSuite=JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(Path.Combine(artifacts,"q01-q15.json")),Json)!;
        Assert.AreEqual(expectedSuite.Cases.Single(c=>c.Id=="Q14").ReviewStatus,report.Suite.Cases.Single(c=>c.Id=="Q14").ReviewStatus);
        var denominator=expectedSuite.Cases.Count(c=>c.AccuracyEligible&&c.ReviewStatus==ExpectedReviewStatus.Confirmed);
        Assert.IsTrue(report.Summaries.All(s=>s.ConfirmedFactAccuracy.Denominator==denominator));
        await File.WriteAllTextAsync(Path.Combine(artifacts,"evaluation-after/completed.json"),JsonSerializer.Serialize(new{Observations=60,ApprovedRules=38,ReadGroup=true,ActualDatasets=report.ApprovedSources,GoldChanged=false,PrivateDataLocalOnly=true},Json));
    }
}

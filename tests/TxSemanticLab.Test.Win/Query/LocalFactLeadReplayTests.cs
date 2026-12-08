using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalFactLeadReplay"),DoNotParallelize]
public sealed class LocalFactLeadReplayTests
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    private static QueryAnswer ReadAnswer(JsonElement item)
    {
        var evidence=item.GetProperty("Evidence").EnumerateArray().Select(e=>new Evidence(e.GetProperty("Id").GetString()!,
            e.GetProperty("Content").GetString()!,e.GetProperty("Source").Deserialize<SourceReference>(Json)!,
            e.GetProperty("Warnings").Deserialize<string[]>(Json)!,e.GetProperty("RdfSource").ValueKind==JsonValueKind.Null?null!:e.GetProperty("RdfSource").Deserialize<RdfEvidenceSource>(Json)!)).ToArray();
        return new(Enum.Parse<AnswerKind>(item.GetProperty("Kind").GetString()!),Enum.Parse<EvidenceStatus>(item.GetProperty("Status").GetString()!),
            item.GetProperty("Message").GetString()!,item.GetProperty("Claims").Deserialize<AnswerClaim[]>(Json)!,evidence,
            item.GetProperty("Warnings").Deserialize<string[]>(Json)!,item.GetProperty("Facts").Deserialize<RdfFactSummary[]>(Json)!);
    }
    [TestMethod]
    public async Task SameActualSixtySelections_ReplayNewFactProjection_WithoutNewInferenceOrChangingScorer()
    {
        var workspace=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVED_WORKSPACE");
        var artifacts=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVAL_ARTIFACTS");
        if(string.IsNullOrWhiteSpace(workspace)||string.IsNullOrWhiteSpace(artifacts))Assert.Inconclusive("Explicit private approved workspace required.");
        using var baseline=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(artifacts,"baseline.json")));
        var root=baseline.RootElement;
        var suite=root.GetProperty("Suite").Deserialize<EvaluationSuite>(Json)!;
        var scope=new QueryScope("article58-conditions-review-20261114","stage11-local-document");
        var registry=new FileDocumentRegistry(Path.Combine(workspace,"Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflow=new RdfApprovalWorkflow(Path.Combine(workspace,"Data","RDF","Workflow"),registry);
        var state=await workflow.GetStateAsync(scope.DatasetId);
        var document=(await registry.LoadCurrentAsync(scope.DocumentId))!;
        Assert.AreEqual(root.GetProperty("ApprovalGeneration").GetString(),state.GenerationId);
        Assert.AreEqual(root.GetProperty("FileSha256").GetString(),document.FileSha256);
        Assert.AreEqual(root.GetProperty("SnapshotId").GetString(),document.SnapshotId);
        Assert.HasCount(15,state.Candidates);Assert.HasCount(45,state.History);
        Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Approved&&!c.NeedsSourceRefresh));
        var validator=new EvidenceValidator(registry,workflow);var rows=new List<object>();var changed=0;var changedFacts=0;
        static string Words(string text)=>Regex.Replace(text,@"[\s().;]","");
        foreach(var observation in root.GetProperty("Observations").EnumerateArray())
        {
            var id=observation.GetProperty("CaseId").GetString()!;
            var config=observation.GetProperty("ConfigurationId").GetString()!;
            var execution=observation.GetProperty("Execution");
            var before=ReadAnswer(execution.GetProperty("Rdf"));
            var pdf=ReadAnswer(execution.GetProperty("Pdf"));
            var integrated=ReadAnswer(execution.GetProperty("Integrated"));
            IReadOnlyList<RdfFactSummary> facts=[];var watch=Stopwatch.StartNew();
            if(before.Claims.Count>0)
            {
                var validated=await validator.ValidateAsync(before.Evidence,AnswerKind.Rdf,scope);
                // Restore recorded IDs after validation's normal re-numbering; preserve all validated metadata.
                var bound=before.Evidence.Select(e=>validated.Single(v=>v.Evidence.RdfSource!.RuleId==e.RdfSource!.RuleId&&v.Evidence.Source.ProvisionId==e.Source.ProvisionId) with{Evidence=e}).ToArray();
                var context=new RagContextBuilder().Build(AnswerKind.Rdf,bound,suite.Cases.Single(c=>c.Id==id).Question);
                var selection=JsonSerializer.Serialize(new{claims=before.Claims.Select(c=>new{evidenceId=c.EvidenceId,quote=c.Quote})});
                var validatedClaims=validator.ValidateClaims(selection,context);Assert.HasCount(before.Claims.Count,validatedClaims);
                watch.Restart();facts=RdfFactSummaryBuilder.Build(validatedClaims,bound,state,document);watch.Stop();
                await validator.RevalidateAsync(bound,scope);
                foreach(var fact in facts)
                {
                    var old=before.Facts.Single(f=>f.RuleId==fact.RuleId);
                    Assert.AreEqual(Words(string.Join(" ",new[]{old.Text}.Concat(old.Qualifications))),Words(string.Join(" ",new[]{fact.Text}.Concat(fact.Qualifications))));
                    CollectionAssert.AreEqual(old.Conditions.ToArray(),fact.Conditions.ToArray());
                    CollectionAssert.AreEqual(old.UnconfirmedItems.ToArray(),fact.UnconfirmedItems.ToArray());
                    Assert.AreEqual(JsonSerializer.Serialize(old.OriginalQuotes,Json),JsonSerializer.Serialize(fact.OriginalQuotes,Json));
                    if(old.Text!=fact.Text)changedFacts++;
                }
            }
            else watch.Stop();
            var after=new QueryAnswer(before.Kind,before.Status,before.Message,before.Claims,before.Evidence,before.Warnings,facts);
            var afterIntegrated=new QueryAnswer(integrated.Kind,integrated.Status,integrated.Message,integrated.Claims,integrated.Evidence,integrated.Warnings,
                integrated.Status is EvidenceStatus.Error or EvidenceStatus.Conflict?[]:facts);
            var ids=execution.GetProperty("EvidenceBindings").EnumerateArray().Select(x=>x.GetProperty("EvidenceId").GetString()!).ToHashSet(StringComparer.Ordinal);
            var expected=suite.Cases.Single(c=>c.Id==id);
            var oldAnswers=new[]{pdf,before,integrated};var newAnswers=new[]{pdf,after,afterIntegrated};var measures=new List<AnswerMeasurement>();
            foreach(var pair in oldAnswers.Zip(newAnswers))
            {
                var oldMeasure=EvaluationScoring.Measure(expected,pair.First,ids);
                var newMeasure=EvaluationScoring.Measure(expected,pair.Second,ids);
                var recorded=observation.GetProperty("Answers").EnumerateArray().Single(x=>x.GetProperty("Kind").GetString()==pair.First.Kind.ToString()).Deserialize<AnswerMeasurement>(Json)!;
                Assert.AreEqual(recorded,oldMeasure);Assert.AreEqual(oldMeasure,newMeasure);measures.Add(newMeasure);
            }
            if(id=="Q11")
            {
                Assert.IsTrue(facts.Where(f=>f.RuleId is "a58-p1-child-age" or "a58-p1-child-grade").All(f=>f.Text.Contains("또는 관계",StringComparison.Ordinal)));
                changed++;
            }
            if(id=="Q12")
            {
                Assert.IsTrue(facts.Single().Text.Contains("자동 금지로 바꾸지 않는다",StringComparison.Ordinal));changed++;
            }
            rows.Add(new{ConfigurationId=config,CaseId=id,Before=before,After=after,IntegratedAfter=afterIntegrated,Measurements=measures,
                ProjectionOnlyMilliseconds=watch.Elapsed.TotalMilliseconds,NewInferencePerformed=false});
        }
        Assert.HasCount(60,rows);Assert.AreEqual(8,changed);Assert.AreEqual(16,changedFacts);
        var current=await workflow.GetStateAsync(scope.DatasetId);Assert.AreEqual(state.GenerationId,current.GenerationId);Assert.HasCount(45,current.History);
        await File.WriteAllTextAsync(Path.Combine(artifacts,"projection-replay.json"),JsonSerializer.Serialize(new{
            Method="Actual recorded model selections replayed through current C# fact builder; no new model inference or end-to-end latency measurement",
            PdfSha256=document.FileSha256,document.SnapshotId,ApprovalGeneration=state.GenerationId,Observations=rows,
            TargetLeadObservationsImproved=changed,FactsWithChangedLead=changedFacts,ExistingScoringRecomputedByDotnetAndUnchanged=true,NewModelInferenceRuns=0},Json));
    }
}

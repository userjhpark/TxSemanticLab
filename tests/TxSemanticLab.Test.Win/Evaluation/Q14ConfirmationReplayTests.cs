using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Evaluation;

[TestClass,TestCategory("LocalPdf"),TestCategory("Q14ConfirmationReplay"),DoNotParallelize]
public sealed class Q14ConfirmationReplayTests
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
    public async Task SameStoredActualAnswers_UnchangedScorerAndFreshEvidenceInspections_OnlyQ14EligibilityChanges()
    {
        var root=Environment.GetEnvironmentVariable("TXSEMANTICLAB_Q14_REPLAY_ROOT")??throw new InvalidOperationException("Explicit private artifact root required.");
        var workspace=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVED_WORKSPACE")??throw new InvalidOperationException("Explicit same-input workspace required.");
        var manifest=Environment.GetEnvironmentVariable("TXSEMANTICLAB_READ_GROUP_MANIFEST")??throw new InvalidOperationException("Explicit read manifest required.");
        var originalText=await File.ReadAllTextAsync(Path.Combine(root,"evaluation-before/results.json"));
        using var raw=JsonDocument.Parse(originalText);var original=JsonNode.Parse(originalText)!;var metadata=original.DeepClone();
        foreach(var item in metadata["Observations"]!.AsArray()) item!["Execution"]=null;
        var before=metadata.Deserialize<EvaluationReport>(Json)!;
        var suite=JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(Path.Combine(root,"q01-q15.json")),Json)!;
        EvaluationScoring.Validate(before.Suite);EvaluationScoring.Validate(suite);Assert.HasCount(60,before.Observations);
        Assert.AreEqual(before.FileSha256,suite.FileSha256);
        foreach(var c in suite.Cases)
        {
            var old=before.Suite.Cases.Single(x=>x.Id==c.Id);
            Assert.AreEqual(old.Question,c.Question);Assert.AreEqual(JsonSerializer.Serialize(old.Facts,Json),JsonSerializer.Serialize(c.Facts,Json));
            if(c.Id!="Q14") Assert.AreEqual(JsonSerializer.Serialize(old,Json),JsonSerializer.Serialize(c,Json));
        }
        var q14=suite.Cases.Single(c=>c.Id=="Q14");Assert.AreEqual(ExpectedReviewStatus.Confirmed,q14.ReviewStatus);Assert.IsTrue(q14.AccuracyEligible);
        Assert.IsTrue(suite.Cases.Where(c=>int.Parse(c.Id[1..])<=5).All(c=>!c.AccuracyEligible));
        var registry=new FileDocumentRegistry(Path.Combine(workspace,"Data/Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflow=new RdfApprovalWorkflow(Path.Combine(workspace,"Data/RDF/Workflow"),registry);var read=ApprovedRdfReadScope.Load(workflow,registry,manifest);
        var explorer=new EvidenceExplorerService(registry,registry,workflow,read);
        var oldMeasured=new List<EvaluationObservation>();var newlyMeasured=new List<EvaluationObservation>();var inspections=0;
        foreach(var o in before.Observations)
        {
            var recorded=raw.RootElement.GetProperty("Observations").EnumerateArray().Single(x=>x.GetProperty("CaseId").GetString()==o.CaseId&&x.GetProperty("ConfigurationId").GetString()==o.ConfigurationId);
            var execution=recorded.GetProperty("Execution");Assert.AreNotEqual(JsonValueKind.Null,execution.ValueKind);
            var pdf=ReadAnswer(execution.GetProperty("Pdf"));var rdf=ReadAnswer(execution.GetProperty("Rdf"));var integrated=ReadAnswer(execution.GetProperty("Integrated"));
            var doc=execution.GetProperty("DocumentIntegrated");var documentIntegrated=doc.ValueKind==JsonValueKind.Null?null:ReadAnswer(doc);
            // Only the inspection view is reconstructed. Original execution JSON is copied verbatim to the output.
            var ex=new QueryExecution(new QueryRequest(suite.Cases.Single(c=>c.Id==o.CaseId).Question,before.Configurations.Single(c=>c.Id==o.ConfigurationId).Options),
                execution.GetProperty("Scope").Deserialize<QueryScope>(Json)!,pdf,rdf,integrated,
                Enum.Parse<EvidenceAgreement>(execution.GetProperty("Agreement").GetString()!),Enum.Parse<DatasetStatus>(execution.GetProperty("RdfDatasetStatus").GetString()!),TimeSpan.Zero,[],[],"recorded inspection view")
                {DocumentIntegrated=documentIntegrated,EvidenceBindings=execution.GetProperty("EvidenceBindings").Deserialize<EvidenceBinding[]>(Json)!,RdfTrace=execution.GetProperty("RdfTrace").Deserialize<RdfQueryTrace>(Json)};
            var valid=new HashSet<string>(StringComparer.Ordinal);
            foreach(var id in ex.Integrated.Claims.Select(c=>c.EvidenceId).Distinct())
            {
                await explorer.InspectAsync(ex,id);valid.Add(id);inspections++;
            }
            var answers=new[]{ex.Pdf,ex.Rdf,ex.DocumentIntegrated??ex.Integrated};
            var oldCase=before.Suite.Cases.Single(c=>c.Id==o.CaseId);var newCase=suite.Cases.Single(c=>c.Id==o.CaseId);
            var oldScores=answers.Select(a=>EvaluationScoring.Measure(oldCase,a,valid)).ToArray();
            Assert.AreEqual(JsonSerializer.Serialize(o.Answers,Json),JsonSerializer.Serialize(oldScores,Json),"Stored baseline score must reproduce exactly.");
            var newScores=answers.Select(a=>EvaluationScoring.Measure(newCase,a,valid)).ToArray();
            for(var i=0;i<oldScores.Length;i++)
            {
                Assert.AreEqual(oldScores[i].CitationIntegrity,newScores[i].CitationIntegrity);Assert.AreEqual(oldScores[i].QuoteIntegrity,newScores[i].QuoteIntegrity);
                if(o.CaseId!="Q14") Assert.AreEqual(oldScores[i],newScores[i]);
            }
            oldMeasured.Add(o with {Answers=oldScores});newlyMeasured.Add(o with {Answers=newScores});
            await File.AppendAllTextAsync(Path.Combine(root,"replay-progress.log"),DateTimeOffset.UtcNow.ToString("O")+" "+o.ConfigurationId+"/"+o.CaseId+" regraded, no inference\n");
        }
        var oldSummary=EvaluationScoring.Summarize(oldMeasured);var newSummary=EvaluationScoring.Summarize(newlyMeasured);
        Assert.IsTrue(oldSummary.All(s=>s.ConfirmedFactAccuracy.Denominator==9));Assert.IsTrue(newSummary.All(s=>s.ConfirmedFactAccuracy.Denominator==10));
        var after=before with {CreatedAt=DateTimeOffset.UtcNow,Suite=suite,SuiteSha256=await DocumentHash.FileAsync(Path.Combine(root,"q01-q15.json")),Observations=newlyMeasured.ToArray(),Summaries=newSummary,
            TimingProtocol="Rescoring frozen actual native observations; no new inference or latency measurement. Recorded timings belong to the original run."};
        Directory.CreateDirectory(Path.Combine(root,"evaluation-after"));
        var output=original.DeepClone();output["CreatedAt"]=JsonSerializer.SerializeToNode(after.CreatedAt,Json);output["Suite"]=JsonSerializer.SerializeToNode(suite,Json);
        output["SuiteSha256"]=after.SuiteSha256;output["Summaries"]=JsonSerializer.SerializeToNode(newSummary,Json);output["TimingProtocol"]=after.TimingProtocol;
        for(var i=0;i<newlyMeasured.Count;i++)
        {
            output["Observations"]![i]!["Answers"]=JsonSerializer.SerializeToNode(newlyMeasured[i].Answers,Json);
            Assert.IsTrue(JsonNode.DeepEquals(original["Observations"]![i]!["Execution"],output["Observations"]![i]!["Execution"]));
        }
        await File.WriteAllTextAsync(Path.Combine(root,"evaluation-after/results.json"),output.ToJsonString(Json));
        await File.WriteAllTextAsync(Path.Combine(root,"replay-verification.json"),JsonSerializer.Serialize(new{StoredActualObservations=60,NewModelInferenceRuns=0,FreshSourceInspections=inspections,
            BaselineScoresExactlyReproduced=true,LiteralFactsChanged=false,ScorerChanged=false,AnswerContentChanged=false,CitationScoresChanged=false,OldAccuracyDenominator=9,NewAccuracyDenominator=10},Json));
    }
}

[TestClass]
public sealed class Q14ConfirmationScoringTests
{
    private static EvaluationCase Case(ExpectedReviewStatus status)=>new("Q14","합성 연장 질문","합성",[58],true,status,"synthetic-user","synthetic explicit confirmation",
        [new(["1년 6개월"]),new(["확장 적용 조건"])],"합성 원문",[25]){AccuracyEligible=true};
    private static QueryAnswer Answer(string id="P01")
    {
        const string text="부모 각각3개월 이상, 한부모 또는 중증 장애아동 부모는 총1년6개월로 연장할 수 있다.";
        return new(AnswerKind.Pdf,EvidenceStatus.Partial,"",[new(id,text)],[new Evidence("P01",text,new("doc","rev","doc/main/article/58","synthetic.pdf",25,25))],[]);
    }
    [TestMethod]
    public void UserConfirmationEnablesGradingWithoutReplacingAbstractRequiredPhrase()
    {
        var ids=new HashSet<string>{"P01"};Assert.IsNull(EvaluationScoring.Measure(Case(ExpectedReviewStatus.PendingHumanReview),Answer(),ids).ExpectedFactMatch);
        var score=EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed),Answer(),ids);Assert.IsFalse(score.ExpectedFactMatch);Assert.AreEqual(1d,score.CitationIntegrity.Value);
    }
    [TestMethod]
    public void HumanConfirmedReferenceCannotRescueInvalidCitation()
    {
        var score=EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed),Answer("P99"),new HashSet<string>{"P01"});
        Assert.AreEqual(0d,score.CitationIntegrity.Value);Assert.IsFalse(score.ExpectedFactMatch);
    }
    [TestMethod]
    public void NoticeExcludedCaseStaysExcludedEvenWhenConfirmed()
    {
        var c=Case(ExpectedReviewStatus.Confirmed) with {Id="Q01",AccuracyEligible=false};
        Assert.IsNull(EvaluationScoring.Measure(c,Answer(),new HashSet<string>{"P01"}).ExpectedFactMatch);
    }
}

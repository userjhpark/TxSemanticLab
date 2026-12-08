using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalParentalRdfSelection"),DoNotParallelize]
public sealed class LocalParentalRuleSelectionTests
{
    [TestMethod]
    public async Task SameApprovedArticle58AndQuestionSuite_SelectRelevantUniqueRules_WithoutChangingApproval()
    {
        var workspace=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVED_WORKSPACE");
        var artifacts=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVAL_ARTIFACTS");
        if(string.IsNullOrWhiteSpace(workspace)||string.IsNullOrWhiteSpace(artifacts))Assert.Inconclusive("Explicit private local workspace required.");
        var registry=new FileDocumentRegistry(Path.Combine(workspace,"Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflow=new RdfApprovalWorkflow(Path.Combine(workspace,"Data","RDF","Workflow"),registry);
        var scope=new QueryScope("article58-conditions-review-20261114","stage11-local-document");
        var before=await workflow.GetStateAsync(scope.DatasetId);Assert.AreEqual(15,before.Candidates.Count(c=>c.Status==RuleReviewStatus.Approved));
        var document=(await registry.LoadCurrentAsync(scope.DocumentId))!;
        var service=new ApprovedRdfQueryService(workflow);
        var query=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=scope.DatasetId,["documentId"]=scope.DocumentId});
        var rows=await service.QueryAsync(query);Assert.HasCount(16,rows);
        var validator=new EvidenceValidator(registry,workflow);var validated=await validator.ValidateAsync(rows,AnswerKind.Rdf,scope);
        using var suite=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(artifacts,"q01-q15.json")));
        var diagnostics=new List<object>();
        var factDiagnostics=new List<object>();
        foreach(var c in suite.RootElement.GetProperty("Cases").EnumerateArray())
        {
            var id=c.GetProperty("Id").GetString()!;var question=c.GetProperty("Question").GetString()!;
            var result=ApprovedRuleSelection.Select(question,document,before,validated);
            var ruleIds=result.Items.Select(i=>i.Evidence.RdfSource!.RuleId).ToArray();
            Assert.AreEqual(ruleIds.Length,ruleIds.Distinct().Count());
            if(int.Parse(id[1..])<11)Assert.IsEmpty(ruleIds);
            else
            {
                Assert.IsNotEmpty(ruleIds);
                var expected=id switch {"Q11"=>new[]{"a58-p1-child-age","a58-p1-child-grade","a58-p1-tenure-exception"},"Q12"=>new[]{"a58-p1-tenure-exception"},"Q13"=>new[]{"a58-p2-duration"},"Q14"=>new[]{"a58-p3-both-parents","a58-p3-single-parent","a58-p3-disabled-child"},_=>new[]{"a58-p5-return"}};
                CollectionAssert.AreEquivalent(expected,ruleIds);
                Assert.IsFalse(result.Items.Any(i=>i.Evidence.RdfSource!.RuleId is "a58-p3-split" or "a58-p4-business-exception"));
                var context=new RagContextBuilder().Build(AnswerKind.Rdf,result.Items,question);
                var raw=JsonSerializer.Serialize(new{claims=new[]{new{evidenceId=result.Items[0].Evidence.Id,passageId="S01"}}});
                var retained=ApprovedRuleSelection.Retain(context,raw,validator.ValidateClaims(raw,context),result.RequiredEvidenceIds);
                var retainedClaims=validator.ValidateClaims(retained.Selection,context);
                Assert.HasCount(ruleIds.Length,retainedClaims);
                var facts=RdfFactSummaryBuilder.Build(retainedClaims,result.Items,before,document);
                Assert.HasCount(ruleIds.Length,facts);
                foreach(var fact in facts)
                {
                    Assert.IsNotEmpty(fact.OriginalQuotes);
                    Assert.AreEqual(before.GenerationId,fact.ApprovalGeneration);
                    // Projection punctuation can change; every approved factual word stays in order.
                    static string Words(string text)=>System.Text.RegularExpressions.Regex.Replace(text,@"[\s().;]","");
                    Assert.AreEqual(Words(retainedClaims.Single(x=>x.EvidenceId==fact.EvidenceId).Quote),Words(string.Join(" ",new[]{fact.Text}.Concat(fact.Qualifications))));
                    foreach(var quote in fact.OriginalQuotes)
                    {
                        var chunk=document.Chunks.Single(x=>x.ProvisionId==quote.Source.ProvisionId);
                        Assert.AreEqual(quote.Text,chunk.Content.Substring(quote.Start,quote.Text.Length));
                        Assert.IsLessThanOrEqualTo(240,quote.Text.Length);
                    }
                }
                factDiagnostics.Add(new{CaseId=id,Facts=facts});
                await validator.RevalidateAsync(result.Items,scope);
            }
            diagnostics.Add(new{CaseId=id,Question=question,SelectedRuleIds=ruleIds,SourceIds=result.Items.Select(i=>i.Evidence.Source.ProvisionId),result.Diagnostics,RawRows=rows.Count,FinalItems=result.Items.Count});
        }
        foreach(var omitted in new[]{"a58-p3-both-parents","a58-p3-single-parent","a58-p3-disabled-child"})
        {
            var incomplete=validated.Where(e=>e.Evidence.RdfSource!.RuleId!=omitted).ToArray();
            var guarded=ApprovedRuleSelection.Select("육아휴직 연장 가능한 경우는?",document,before,incomplete);
            Assert.IsEmpty(guarded.Items);Assert.IsTrue(guarded.Diagnostics.Any(d=>d.StartsWith("ParentalReviewRequired:")));
        }
        foreach(var question in new[]{"육아휴직을 네 번으로 분할해도 되나요?","사업을 계속할 수 없으면 육아휴직 중 해고할 수 있나요?"})
        {
            var blocked=ApprovedRuleSelection.Select(question,document,before,validated);Assert.IsEmpty(blocked.Items);
            Assert.IsTrue(blocked.Diagnostics.Any(d=>d.StartsWith("ParentalReviewRequired:")));
            var model=new QueryFixture.ModelStub{Respond=(prompt,_)=>Task.FromResult(prompt.StartsWith("Choose")?"{\"articleNumber\":null}":prompt.StartsWith("Extract")?"{\"keywords\":[\"육아휴직\"]}":throw new InvalidOperationException("A blocked scope must never generate an answer or general chat."))};
            var orchestrator=new QueryOrchestrator(new QueryFixture.SearchStub(),service,model,registry,workflow);
            var execution=await orchestrator.ExecuteAsync(new(question,new TxSemanticLab.Core.Settings.AppSettings()),scope);
            Assert.AreEqual(EvidenceStatus.Partial,execution.Rdf.Status);Assert.AreEqual(EvidenceStatus.Partial,execution.Integrated.Status);
            Assert.IsEmpty(execution.Rdf.Claims);Assert.IsNull(execution.Conversation);
        }
        // Explicit article selection must include paragraph/item sources without matching /500.
        var subtree=await service.QueryAsync(new("rules-by-provision-v1",new Dictionary<string,string>{["datasetId"]=scope.DatasetId,["documentId"]=scope.DocumentId,["provisionId"]=scope.DocumentId+"/main/article/58"}));
        Assert.HasCount(16,subtree);
        await File.WriteAllTextAsync(Path.Combine(artifacts,"fact-source-preflight.json"),JsonSerializer.Serialize(new{ApprovalGeneration=before.GenerationId,Questions=factDiagnostics},new JsonSerializerOptions{WriteIndented=true}));
        var after=await workflow.GetStateAsync(scope.DatasetId);Assert.AreEqual(before.GenerationId,after.GenerationId);Assert.HasCount(before.History.Count,after.History);
        await File.WriteAllTextAsync(Path.Combine(artifacts,"selection-preflight.json"),JsonSerializer.Serialize(new{ApprovalGeneration=before.GenerationId,ApprovedRules=15,HistoryUnchanged=true,Questions=diagnostics},new JsonSerializerOptions{WriteIndented=true}));
    }
}

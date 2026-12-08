using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalRdfSelection"),DoNotParallelize]
public sealed class LocalApprovedRuleSelectionTests
{
    [TestMethod]
    public async Task SameApprovedArticle50AndQuestionSuite_SelectRelevantUniqueRules_WithoutChangingApproval()
    {
        var workspace=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVED_WORKSPACE");
        var artifacts=Environment.GetEnvironmentVariable("TXSEMANTICLAB_APPROVAL_ARTIFACTS");
        if(string.IsNullOrWhiteSpace(workspace)||string.IsNullOrWhiteSpace(artifacts))Assert.Inconclusive("Explicit private local workspace required.");
        var registry=new FileDocumentRegistry(Path.Combine(workspace,"Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflow=new RdfApprovalWorkflow(Path.Combine(workspace,"Data","RDF","Workflow"),registry);
        var scope=new QueryScope("article50-conditions-review-20261113","stage11-local-document");
        var before=await workflow.GetStateAsync(scope.DatasetId);Assert.AreEqual(9,before.Candidates.Count(c=>c.Status==RuleReviewStatus.Approved));
        var document=(await registry.LoadCurrentAsync(scope.DocumentId))!;
        var service=new ApprovedRdfQueryService(workflow);
        var query=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=scope.DatasetId,["documentId"]=scope.DocumentId});
        var rows=await service.QueryAsync(query);Assert.HasCount(16,rows);
        var validator=new EvidenceValidator(registry,workflow);var validated=await validator.ValidateAsync(rows,AnswerKind.Rdf,scope);
        using var suite=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(artifacts,"q01-q15.json")));
        var diagnostics=new List<object>();
        foreach(var c in suite.RootElement.GetProperty("Cases").EnumerateArray())
        {
            var id=c.GetProperty("Id").GetString()!;var question=c.GetProperty("Question").GetString()!;
            var result=ApprovedRuleSelection.Select(question,document,before,validated);
            var ruleIds=result.Items.Select(i=>i.Evidence.RdfSource!.RuleId).ToArray();
            Assert.AreEqual(ruleIds.Length,ruleIds.Distinct().Count());
            if(int.Parse(id[1..])>5)Assert.IsEmpty(ruleIds);
            else
            {
                Assert.IsNotEmpty(ruleIds);
                var expected=id switch{"Q01" or "Q02"=>"a50-p1-i3","Q03"=>"a50-p1-i1","Q04"=>"a50-p1-i2",_=>"a50-p3-start"};
                Assert.AreEqual(expected,ruleIds[0]);
                var context=new RagContextBuilder().Build(AnswerKind.Rdf,result.Items,question);
                var raw=JsonSerializer.Serialize(new{claims=new[]{new{evidenceId=result.Items[0].Evidence.Id,passageId="S01"}}});
                var retained=ApprovedRuleSelection.Retain(context,raw,validator.ValidateClaims(raw,context),result.RequiredEvidenceIds);
                Assert.HasCount(ruleIds.Length,validator.ValidateClaims(retained.Selection,context));
                await validator.RevalidateAsync(result.Items,scope);
            }
            diagnostics.Add(new{CaseId=id,Question=question,SelectedRuleIds=ruleIds,SourceIds=result.Items.Select(i=>i.Evidence.Source.ProvisionId),result.Diagnostics,RawRows=rows.Count,FinalItems=result.Items.Count});
        }
        // Explicit article selection must include paragraph/item sources without matching /500.
        var subtree=await service.QueryAsync(new("rules-by-provision-v1",new Dictionary<string,string>{["datasetId"]=scope.DatasetId,["documentId"]=scope.DocumentId,["provisionId"]=scope.DocumentId+"/main/article/50"}));
        Assert.HasCount(16,subtree);
        var after=await workflow.GetStateAsync(scope.DatasetId);Assert.AreEqual(before.GenerationId,after.GenerationId);Assert.HasCount(before.History.Count,after.History);
        await File.WriteAllTextAsync(Path.Combine(artifacts,"selection-preflight.json"),JsonSerializer.Serialize(new{ApprovalGeneration=before.GenerationId,ApprovedRules=9,HistoryUnchanged=true,Questions=diagnostics},new JsonSerializerOptions{WriteIndented=true}));
    }
}

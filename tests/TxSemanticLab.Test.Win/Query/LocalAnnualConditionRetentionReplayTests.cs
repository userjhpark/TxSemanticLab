using System.Text.Json;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalAnnualConditionReplay"),DoNotParallelize]
public sealed class LocalAnnualConditionRetentionReplayTests
{
    [TestMethod]
    public async Task PriorPhiQ09CapOnlySelection_OnSamePdf_PreservesBasicAndMonthlyWithoutInventingQuotes()
    {
        var pdf=Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_ANNUAL_CONDITION_OUTPUT");
        if(string.IsNullOrWhiteSpace(pdf)||string.IsNullOrWhiteSpace(output))Assert.Inconclusive("Opt-in local source replay, no new model call.");
        using var meta=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output,"baseline.json")));
        using var before=JsonDocument.Parse(await File.ReadAllTextAsync(meta.RootElement.GetProperty("BaselineReport").GetString()!));
        var row=before.RootElement.GetProperty("Observations").EnumerateArray().Single(o=>o.GetProperty("CaseId").GetString()=="Q09"&&o.GetProperty("ConfigurationId").GetString()=="Phi4Mini-Cpu-SQLite");
        var question=before.RootElement.GetProperty("Suite").GetProperty("Cases").EnumerateArray().Single(c=>c.GetProperty("Id").GetString()=="Q09").GetProperty("Question").GetString()!;
        var prior=row.GetProperty("Execution").GetProperty("Pdf").GetProperty("Claims").EnumerateArray().Select(c=>new AnswerClaim(c.GetProperty("EvidenceId").GetString()!,c.GetProperty("Quote").GetString()!)).ToArray();
        var root=Path.Combine(output,"annual-source-replay-"+Guid.NewGuid().ToString("N"));
        using var app=ApplicationServices.CreateDefault(Path.Combine(root,"Config","settings.json"),Path.Combine(root,"Data","Documents"),Path.Combine(root,"Data","Index"),Path.Combine(root,"Data","RDF"));
        var snapshot=(await app.Documents!.RegisterAsync(new("stage11-local-document","Rev.7",pdf,10))).Snapshot;
        Assert.AreEqual(before.RootElement.GetProperty("FileSha256").GetString(),snapshot.FileSha256);
        var article=snapshot.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article&&c.ProvisionId.EndsWith("/main/article/45",StringComparison.Ordinal));
        var scope=new QueryScope("annual-source-replay-no-approvals",snapshot.DocumentId);
        var validator=new EvidenceValidator(app.Documents,app.RdfWorkflow!);
        var verified=await validator.ValidateAsync([new("P01",article.Content,new(snapshot.DocumentId,snapshot.Revision,article.ProvisionId,snapshot.FileName,article.PageStart,article.PageEnd))],AnswerKind.Pdf,scope);
        var context=new RagContextBuilder().Build(AnswerKind.Pdf,verified,question);Assert.HasCount(3,context.Items.Single().Passages);
        var selection=JsonSerializer.Serialize(new{claims=prior.Select(c=>new{evidenceId=c.EvidenceId,quote=c.Quote})});
        var original=validator.ValidateClaims(selection,context);
        var retained=SourceConditionRetention.Apply(question,context,selection,original);
        var result=validator.ValidateClaims(retained.Selection,context);
        Assert.HasCount(1,original);Assert.HasCount(3,result);Assert.HasCount(2,retained.Additions);
        using var criterion=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output,"q09-source-conditions.json")));
        foreach(var span in criterion.RootElement.GetProperty("Spans").EnumerateObject())Assert.IsTrue(result.Any(c=>c.Quote.Contains(span.Value.GetString()!,StringComparison.Ordinal)));
        Assert.IsTrue(original.All(c=>result.Any(r=>r.EvidenceId==c.EvidenceId&&r.Quote==c.Quote)));
        await validator.RevalidateAsync(verified,scope);
        await File.WriteAllTextAsync(Path.Combine(output,"replayed-phi-q09-selection.json"),JsonSerializer.Serialize(new{Method="Prior validated cap-only selection reconstructed as quote rows; no new model inference",Before=original,After=result,Operations=retained.Additions,PdfSha256=snapshot.FileSha256},new JsonSerializerOptions{WriteIndented=true}));
        Assert.AreEqual(snapshot.FileSha256,await DocumentHash.FileAsync(pdf));Assert.IsEmpty((await app.RdfWorkflow!.GetStateAsync(scope.DatasetId)).Candidates);
    }
}

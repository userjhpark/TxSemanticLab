using System.Text.Json;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalConditionReplay"),DoNotParallelize]
public sealed class LocalConditionRetentionReplayTests
{
    [TestMethod]
    public async Task PriorPhiQ02Omission_ReplayedOnSamePdf_RetainsConditionThroughUnchangedValidator()
    {
        var pdf=Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_CONDITION_OUTPUT");
        if(string.IsNullOrWhiteSpace(pdf)||string.IsNullOrWhiteSpace(output))Assert.Inconclusive("Opt-in same-PDF source replay; no model inference.");
        var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
        using var baseline=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output,"baseline.json")));
        using var before=JsonDocument.Parse(await File.ReadAllTextAsync(baseline.RootElement.GetProperty("BaselineReport").GetString()!));
        var observation=before.RootElement.GetProperty("Observations").EnumerateArray().Single(o=>o.GetProperty("CaseId").GetString()=="Q02"&&o.GetProperty("ConfigurationId").GetString()=="Phi4Mini-Cpu-SQLite");
        var question=before.RootElement.GetProperty("Suite").GetProperty("Cases").EnumerateArray().Single(c=>c.GetProperty("Id").GetString()=="Q02").GetProperty("Question").GetString()!;
        var prior=observation.GetProperty("Execution").GetProperty("Pdf").GetProperty("Claims").EnumerateArray()
            .Select(c=>new AnswerClaim(c.GetProperty("EvidenceId").GetString()!,c.GetProperty("Quote").GetString()!)).ToArray();
        var root=Path.Combine(output,"source-replay-"+Guid.NewGuid().ToString("N"));
        using var app=ApplicationServices.CreateDefault(Path.Combine(root,"Config","settings.json"),Path.Combine(root,"Data","Documents"),Path.Combine(root,"Data","Index"),Path.Combine(root,"Data","RDF"));
        var snapshot=(await app.Documents!.RegisterAsync(new("stage11-local-document","Rev.7",pdf,10))).Snapshot;
        Assert.AreEqual(before.RootElement.GetProperty("FileSha256").GetString(),snapshot.FileSha256);
        var article=snapshot.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article&&c.ProvisionId.EndsWith("/main/article/50",StringComparison.Ordinal));
        var scope=new QueryScope("source-replay-no-approvals",snapshot.DocumentId);
        var validator=new EvidenceValidator(app.Documents,app.RdfWorkflow!);
        var verified=await validator.ValidateAsync([new("P01",article.Content,new(snapshot.DocumentId,snapshot.Revision,article.ProvisionId,snapshot.FileName,article.PageStart,article.PageEnd))],AnswerKind.Pdf,scope);
        var context=new RagContextBuilder().Build(AnswerKind.Pdf,verified,question);
        var selection=JsonSerializer.Serialize(new{claims=prior.Select(c=>new{evidenceId=c.EvidenceId,quote=c.Quote})});
        var original=validator.ValidateClaims(selection,context);
        var retained=SourceConditionRetention.Apply(question,context,selection,original);
        var result=validator.ValidateClaims(retained.Selection,context);
        using var criterion=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output,"q02-source-condition-criterion.json")));
        var span=criterion.RootElement.GetProperty("Span").GetString()!;
        Assert.IsFalse(original.Any(c=>c.Quote.Contains(span,StringComparison.Ordinal)));
        Assert.IsTrue(result.Any(c=>c.Quote.Contains(span,StringComparison.Ordinal)));
        Assert.IsTrue(original.All(c=>result.Any(r=>r.EvidenceId==c.EvidenceId&&r.Quote==c.Quote)));
        Assert.HasCount(1,retained.Additions);
        await validator.RevalidateAsync(verified,scope);
        await File.WriteAllTextAsync(Path.Combine(output,"replayed-phi-q02-selection.json"),JsonSerializer.Serialize(new{Method="Prior validated source selection replay; no new model call; no gold supplied to generation",Before=original,After=result,Operations=retained.Additions,Snapshot=snapshot.SnapshotId,PdfSha256=snapshot.FileSha256},new JsonSerializerOptions{WriteIndented=true}));
        Assert.AreEqual(snapshot.FileSha256,await DocumentHash.FileAsync(pdf));
        Assert.IsEmpty((await app.RdfWorkflow!.GetStateAsync(scope.DatasetId)).Candidates);
    }
}


using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalAnnualLeave"),DoNotParallelize]
public sealed class LocalAnnualLeaveTests
{
    [TestMethod]
    public async Task RealPdf_ConfirmedInputsAndMissingConditions_AreComputedLocallyWithoutApprovals()
    {
        var pdf=Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_ANNUAL_OUTPUT");
        if(string.IsNullOrWhiteSpace(pdf)||string.IsNullOrWhiteSpace(output))Assert.Inconclusive("Opt-in local annual-leave PDF verification.");
        Directory.CreateDirectory(output);
        var root=Path.Combine(output,"workspace-"+Guid.NewGuid().ToString("N"));
        using var app=ApplicationServices.CreateDefault(Path.Combine(root,"Config","settings.json"),Path.Combine(root,"Data","Documents"),Path.Combine(root,"Data","Index"),Path.Combine(root,"Data","RDF"));
        var hash=await DocumentHash.FileAsync(pdf);
        var document=(await app.Documents!.RegisterAsync(new("annual-local-source","Rev.7",pdf,10))).Snapshot;
        var scope=new QueryScope("annual-unapproved",document.DocumentId);
        var results=new List<TxSemanticLab.App.Base.Query.QueryExecution>();
        foreach(var input in new[]{AnnualLeaveTests.Input(rate:80),AnnualLeaveTests.Input(rate:79.99m),new AnnualLeaveInput(new DateTime(2023,3,1),new DateTime(2026,3,1),80,0),AnnualLeaveTests.Input(rate:50,used:0,perfect:2,hire:new DateTime(2026,1,1),reference:new DateTime(2026,4,1))})
            results.Add(await app.Queries!.ExecuteAsync(new("연차 계산",new(),annualLeave:input),scope));
        await File.WriteAllTextAsync(Path.Combine(output,"actual-pdf-calculations.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true,Converters={new JsonStringEnumConverter()}}));
        Assert.AreEqual(16m,results[0].AnnualLeave!.GrantedDays,string.Join(";",results[0].AnnualLeave!.Confirmations)+string.Join(",",results[0].Integrated.Warnings));
        Assert.AreEqual(13.5m,results[0].AnnualLeave!.RemainingDays);
        Assert.AreEqual("2025-03-01",results[0].AnnualLeave!.PolicyEffectiveDate);
        Assert.IsTrue(results[0].Pdf.Evidence.Any(e=>e.Source.PageStart==44 && e.Source.ProvisionId.Contains("/supplement/")));
        Assert.IsNull(results[1].AnnualLeave!.GrantedDays);Assert.IsNull(results[2].AnnualLeave!.GrantedDays);
        Assert.AreEqual(2m,results[3].AnnualLeave!.GrantedDays);
        Assert.IsTrue(results.All(r=>r.Conversation is null && r.GenerationSteps.Count==0));
        Assert.IsTrue(results.All(r=>r.Rdf.Evidence.Count==0));
        Assert.IsTrue(results.All(r=>r.Pdf.Evidence.Any(e=>e.Source.PageStart==21 && e.Source.ProvisionId.EndsWith("/main/article/45"))));
        Assert.IsEmpty((await app.RdfWorkflow!.GetStateAsync(scope.DatasetId)).Candidates);
        Assert.AreEqual(hash,await DocumentHash.FileAsync(pdf));
        Assert.HasCount(709,document.Chunks);
        await File.WriteAllTextAsync(Path.Combine(output,"verification.json"),JsonSerializer.Serialize(new{PdfSha256=hash,OriginalPdfUnchanged=true,Chunks=document.Chunks.Count,ApprovedCompanyRdf=0,UsedLlm=false,OriginalScreenPages=new[]{21,44},PolicyEffectiveDate="2025-03-01",PrivateDataLocalOnly=true}));
    }
}

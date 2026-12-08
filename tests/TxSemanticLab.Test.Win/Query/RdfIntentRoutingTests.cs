using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class RdfIntentRoutingTests
{
    [TestMethod]
    public async Task NoNamedArticle_UsesSameDocumentTemplateWithoutGuessingOrCallingExtractor()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var normal=new QueryFixture.ModelStub();
        f.Model.Respond=(p,t)=>p.StartsWith("Choose",StringComparison.Ordinal)?throw new InvalidOperationException("Unnecessary extractor"):normal.GenerateAsync(p,new(),t);
        var rdf=new QueryFixture.RdfStub();var result=await f.Orchestrator(rdf).ExecuteAsync(f.Request,f.Scope);
        Assert.AreEqual("NoExplicitArticle",result.RdfIntentStrategy);Assert.AreEqual("rules-by-document-v1",rdf.LastRequest!.TemplateId);
        Assert.IsFalse(f.Model.Calls.Any(c=>c.Prompt.StartsWith("Choose",StringComparison.Ordinal)));
    }

    [TestMethod,DataRow("제1조"),DataRow("제 1 조"),DataRow("ARTICLE 1"),DataRow("제1조 및 제1조")]
    public async Task OneDistinctExplicitArticle_IsValidatedAndUsesExistingProvisionTemplate(string reference)
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var rdf=new QueryFixture.RdfStub();
        var result=await f.Orchestrator(rdf).ExecuteAsync(new(reference+" 청록 휴가",new()),f.Scope);
        Assert.AreEqual("SingleExplicitArticle",result.RdfIntentStrategy);Assert.AreEqual("rules-by-provision-v1",rdf.LastRequest!.TemplateId);
        Assert.AreEqual(f.Document.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article&&c.ArticleNo==1).ProvisionId,rdf.LastRequest.Slots["provisionId"]);
        Assert.IsFalse(f.Model.Calls.Any(c=>c.Prompt.StartsWith("Choose",StringComparison.Ordinal)));
    }

    [TestMethod,DataRow(false),DataRow(true)]
    public async Task MultipleDistinctReferences_StillUseValidatedModelIntent(bool abstain)
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var normal=new QueryFixture.ModelStub();
        f.Model.Respond=(p,t)=>p.StartsWith("Choose",StringComparison.Ordinal)?Task.FromResult(abstain?"{\"articleNumber\":null}":"{\"articleNumber\":1}"):normal.GenerateAsync(p,new(),t);
        var rdf=new QueryFixture.RdfStub();var result=await f.Orchestrator(rdf).ExecuteAsync(new("제1조와 제2조의 청록 휴가",new()),f.Scope);
        Assert.AreEqual("ModelAmbiguousArticles",result.RdfIntentStrategy);
        Assert.AreEqual(abstain?"rules-by-document-v1":"rules-by-provision-v1",rdf.LastRequest!.TemplateId);
        Assert.HasCount(1,f.Model.Calls.Where(c=>c.Prompt.StartsWith("Choose",StringComparison.Ordinal)).ToArray());
    }

    [TestMethod,DataRow("제999조"),DataRow("제0조"),DataRow("제999999999999999999999999조")]
    public async Task UnknownOrOverflowSingleReference_FailsClosedWithoutInventingArticle(string reference)
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var rdf=new QueryFixture.RdfStub();
        var result=await f.Orchestrator(rdf).ExecuteAsync(new(reference+" 청록 휴가",new()),f.Scope);
        Assert.AreEqual(EvidenceStatus.Error,result.Rdf.Status);Assert.IsNull(rdf.LastRequest);Assert.IsNull(result.Conversation);
        Assert.IsFalse(f.Model.Calls.Any(c=>c.Prompt.StartsWith("Choose",StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task AmbiguousModelCannotChooseAnUnmentionedButOtherwiseAllowedArticle()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");var normal=new QueryFixture.ModelStub();
        f.Model.Respond=(p,t)=>p.StartsWith("Choose",StringComparison.Ordinal)?Task.FromResult("{\"articleNumber\":3}"):normal.GenerateAsync(p,new(),t);
        var rdf=new QueryFixture.RdfStub();var result=await f.Orchestrator(rdf).ExecuteAsync(new("제1조와 제2조의 청록 휴가",new()),f.Scope);
        Assert.AreEqual(EvidenceStatus.Error,result.Rdf.Status);Assert.IsNull(rdf.LastRequest);Assert.IsNull(result.Conversation);
        Assert.IsTrue(result.Rdf.Warnings.Any(w=>w.Contains("IntentArticleMismatch",StringComparison.Ordinal)));
    }
}

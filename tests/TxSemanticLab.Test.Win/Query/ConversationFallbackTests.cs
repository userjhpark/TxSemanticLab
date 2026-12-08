using System.Text.Json;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class ConversationFallbackTests
{
    private static bool General(string prompt) => prompt.StartsWith("Answer this basic", StringComparison.Ordinal);
    private static QueryRequest Ask(string question="RDF란 무엇인가요?") => new(question,new AppSettings());
    private static void CleanMiss(QueryFixture f) => f.Search.Rows=[];

    [TestMethod]
    public async Task CleanMiss_UsesLocalConversation_AndNeverPromotesPendingFacts()
    {
        using var f=new QueryFixture();CleanMiss(f);
        await f.Import("SYNTHETIC_PENDING_SECRET_731",approve:false);
        var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
        Assert.AreEqual(EvidenceStatus.NotFound,result.Pdf.Status);
        Assert.AreEqual(EvidenceStatus.NotFound,result.Rdf.Status);
        Assert.AreEqual("NoDocumentEvidence",result.Conversation?.Trigger);
        Assert.IsTrue(result.Conversation!.ModelGenerated);
        Assert.IsEmpty(result.Integrated.Claims);Assert.IsEmpty(result.Integrated.Evidence);Assert.IsEmpty(result.EvidenceBindings);
        Assert.AreEqual(EvidenceAgreement.NotCompared,result.Agreement);
        Assert.AreEqual(EvidenceStatus.NotFound,result.DocumentIntegrated!.Status);
        var expected = new EvaluationCase("Q01","Synthetic unanswerable question","synthetic",[1],false,
            ExpectedReviewStatus.Confirmed,"synthetic-reviewer","Synthetic source-only abstention test",[],"",[1]);
        var score = EvaluationScoring.Measure(expected,result.DocumentIntegrated,new HashSet<string>());
        Assert.IsFalse(score.Answered);Assert.IsTrue(score.ExpectedFactMatch);
        StringAssert.Contains(QueryPresenter.IntegratedText(result.Integrated),"LLM/SLM");
        var prompt=f.Model.Calls.Single(c=>General(c.Prompt)).Prompt;
        Assert.AreEqual(-1,prompt.IndexOf("SYNTHETIC_PENDING_SECRET_731",StringComparison.Ordinal));
        Assert.AreEqual(-1,prompt.IndexOf(f.Document.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article&&c.ArticleNo==1).Content,StringComparison.Ordinal));
        Assert.IsTrue((await f.Workflow.GetStateAsync(QueryFixture.Dataset)).Candidates.All(c=>c.Status==RuleReviewStatus.Pending));
    }

    [TestMethod]
    public async Task ValidEmptyClaims_CanFallback_ButMalformedOrForgedCitationsCannot()
    {
        foreach(var output in new[]{"{\"claims\":[]}","not-json","{\"claims\":[{\"evidenceId\":\"P99\",\"passageId\":\"S01\"}]}"})
        {
            using var f=new QueryFixture();var normal=new QueryFixture.ModelStub();
            f.Model.Respond=(p,t)=>p.StartsWith("Select",StringComparison.Ordinal)?Task.FromResult(output):normal.GenerateAsync(p,new(),t);
            var result=await f.Orchestrator().ExecuteAsync(f.Request,f.Scope);
            if(output=="{\"claims\":[]}")
            { Assert.IsTrue(result.Conversation?.ModelGenerated); }
            else
            { Assert.IsNull(result.Conversation);Assert.AreEqual(EvidenceStatus.Error,result.Pdf.Status); }
        }
    }

    [TestMethod]
    public async Task SearchErrorAndInvalidSearchTermOutput_DoNotFallback()
    {
        using(var f=new QueryFixture())
        {
            f.Search.Error=new InvalidOperationException("Synthetic search failure");
            var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
            Assert.IsNull(result.Conversation);Assert.AreEqual(EvidenceStatus.Error,result.Pdf.Status);
            Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
        }
        using(var f=new QueryFixture())
        {
            CleanMiss(f);var normal=new QueryFixture.ModelStub();
            f.Model.Respond=(p,t)=>p.StartsWith("Extract",StringComparison.Ordinal)?Task.FromResult("bad-json"):normal.GenerateAsync(p,new(),t);
            var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
            Assert.IsNull(result.Conversation);Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
        }
    }

    [TestMethod]
    public async Task RdfFailureAndConflict_NeverBecomeConversation()
    {
        using(var f=new QueryFixture())
        {
            CleanMiss(f);await f.Import("Synthetic approved rule");
            var rdf=new QueryFixture.RdfStub{Error=new InvalidOperationException("Synthetic RDF failure")};
            var result=await f.Orchestrator(rdf).ExecuteAsync(Ask(),f.Scope);
            Assert.IsNull(result.Conversation);Assert.AreEqual(EvidenceStatus.Error,result.Rdf.Status);
            Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
        }
        using(var f=new QueryFixture())
        {
            await f.Import("청록 사건은 9일이다.");
            var result=await f.Orchestrator().ExecuteAsync(f.Request,f.Scope);
            Assert.AreEqual(EvidenceAgreement.Conflict,result.Agreement);
            Assert.IsNull(result.Conversation);Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
        }
    }

    [TestMethod]
    public async Task CompanySpecificMiss_IsNotInventedByModel_AndCanceledQueryNeverFallsBack()
    {
        using var f=new QueryFixture();CleanMiss(f);
        var result=await f.Orchestrator().ExecuteAsync(Ask("우리 회사 경조휴가 기간은?"),f.Scope);
        Assert.IsTrue(result.Conversation!.CompanySourceRequired);Assert.IsFalse(result.Conversation.ModelGenerated);
        Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>f.Orchestrator().ExecuteAsync(Ask(),f.Scope,cancel.Token));
        Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
    }

    [TestMethod]
    public async Task SourceChangedDuringValidAbstention_PreventsFallback()
    {
        using var f=new QueryFixture();var normal=new QueryFixture.ModelStub();
        f.Model.Respond=(p,t)=>
        {
            if(p.StartsWith("Select",StringComparison.Ordinal))
            {
                f.Registry.Documents[f.Document.DocumentId]=TxSemanticLab.Test.Win.Search.SearchEngineTests.Snapshot(f.Document.DocumentId,"Synthetic changed revision");
                return Task.FromResult("{\"claims\":[]}");
            }
            return normal.GenerateAsync(p,new(),t);
        };
        var result=await f.Orchestrator().ExecuteAsync(f.Request,f.Scope);
        Assert.AreEqual(EvidenceStatus.Error,result.Integrated.Status);
        Assert.IsNull(result.Conversation);Assert.IsFalse(f.Model.Calls.Any(c=>General(c.Prompt)));
    }

    [TestMethod]
    public async Task FallbackFailure_RemainsVisible_AndDoesNotInventEvidence()
    {
        using var f=new QueryFixture();CleanMiss(f);var normal=new QueryFixture.ModelStub();
        f.Model.Respond=(p,t)=>General(p)?Task.FromResult("{\"answer\":\"fake [P99]\"}"):normal.GenerateAsync(p,new(),t);
        var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
        Assert.AreEqual(EvidenceStatus.Error,result.Integrated.Status);
        Assert.IsFalse(result.Conversation!.ModelGenerated);
        Assert.IsEmpty(result.Integrated.Claims);Assert.IsEmpty(result.Integrated.Evidence);
    }
    [TestMethod]
    public async Task OnlyConsecutiveGeneralConversationInSameScopeAndModel_IsCarried()
    {
        using var f=new QueryFixture();CleanMiss(f);
        var session=new QuerySession(f.Orchestrator().ExecuteAsync);
        var first=await session.SubmitAsync("RDF란 무엇인가요?",new(),f.Scope);
        var second=await session.SubmitAsync("그것의 특징은?",new(),f.Scope);
        Assert.HasCount(1,second.Request.Conversation);
        Assert.AreEqual(first.Request.Question,second.Request.Conversation[0].Question);
        Assert.AreEqual(first.Execution!.Conversation!.Text,second.Request.Conversation[0].Answer);
        var third=await session.SubmitAsync("RDF의 장점은?",new(),f.Scope);
        var fourth=await session.SubmitAsync("RDF의 다른 특징은?",new(),f.Scope);
        Assert.HasCount(2,third.Request.Conversation);
        Assert.HasCount(2,fourth.Request.Conversation);
        Assert.AreEqual(second.Request.Question,fourth.Request.Conversation[0].Question);
        var switched=await session.SubmitAsync("다른 설명은?",new(LlmModel.Phi4Mini),f.Scope);
        Assert.IsEmpty(switched.Request.Conversation);
        var otherScope=await session.SubmitAsync("RDF의 특징은?",new(LlmModel.Phi4Mini),new("synthetic-other-dataset",f.Scope.DocumentId));
        Assert.IsEmpty(otherScope.Request.Conversation);
        var original=(await f.Registry.LoadCurrentAsync(f.Scope.DocumentId))!;
        f.Search.Rows=[f.Pdf(original.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article&&c.ArticleNo==1))];
        await session.SubmitAsync("청록 사건 휴가",new(),f.Scope);
        CleanMiss(f);
        var afterDocument=await session.SubmitAsync("RDF란?",new(),f.Scope);
        Assert.IsEmpty(afterDocument.Request.Conversation);
    }
}

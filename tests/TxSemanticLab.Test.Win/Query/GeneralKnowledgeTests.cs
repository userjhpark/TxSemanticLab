using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class GeneralKnowledgeTests
{
    internal sealed class NoSources : IDocumentRegistry, IDocumentSearchService, IRdfQueryService
    {
        public int Calls;
        private Exception Unexpected() { Calls++; return new InvalidOperationException("Private source access forbidden in general mode."); }
        public Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default) => throw Unexpected();
        public Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default) => throw Unexpected();
        public Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default) => throw Unexpected();
        public Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default) => throw Unexpected();
        public Task<IReadOnlyList<Evidence>> QueryAsync(RdfQueryRequest request, CancellationToken cancellationToken = default) => throw Unexpected();
    }
    private sealed class Model : ILlmService
    {
        public string Output = JsonSerializer.Serialize(new { answer = "RDF는 주어·술어·목적어 관계로 데이터를 표현합니다." });
        public List<string> Prompts = [];
        public Task<string> GenerateAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default)
        { Prompts.Add(prompt); cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Output); }
    }
    private static QueryOrchestrator Orchestrator(NoSources source, Model model, string root) =>
        new(source, source, model, source, new RdfApprovalWorkflow(Path.Combine(root,"Workflow"),source));

    [TestMethod]
    public async Task GeneralKnowledge_NeverReadsDocumentsOrRdf_AndCannotBecomeCitedEvidence()
    {
        var root = Path.Combine(Path.GetTempPath(),"TxSemanticLab.Tests",Guid.NewGuid().ToString("N"));
        var source = new NoSources(); var model = new Model();
        var result = await Orchestrator(source,model,root).ExecuteAsync(new("RDF란 무엇인가요?",new(),QueryMode.GeneralKnowledge),new("general","general"));
        Assert.AreEqual(0,source.Calls);
        Assert.HasCount(1,model.Prompts);
        Assert.IsEmpty(result.Integrated.Claims); Assert.IsEmpty(result.Integrated.Evidence);
        Assert.IsEmpty(result.EvidenceBindings);
        Assert.AreEqual(EvidenceAgreement.NotCompared,result.Agreement);
        CollectionAssert.Contains(result.Integrated.Warnings.ToArray(),"GeneralKnowledgeOnly");
        StringAssert.Contains(QueryPresenter.IntegratedText(result.Integrated),"회사 자료로 검증한 답변이 아닙니다.");
        Assert.IsFalse(Directory.Exists(root));
    }

    [TestMethod]
    [DataRow("우리 회사 경조휴가 규정은?")]
    [DataRow("입사 3개월인 직원도 육아휴직을 신청할 수 있나요?")]
    public async Task CompanyRuleQuestion_InGeneralMode_RequiresDocumentChannelWithoutCallingModel(string question)
    {
        var source = new NoSources(); var model = new Model();
        var result = await Orchestrator(source,model,Path.GetTempPath()).ExecuteAsync(
            new(question,new(),QueryMode.GeneralKnowledge),new("general","general"));
        Assert.AreEqual(0,source.Calls); Assert.IsEmpty(model.Prompts);
        Assert.AreEqual(EvidenceStatus.NotFound,result.Integrated.Status);
        Assert.IsTrue(result.Integrated.Warnings.Contains("CompanySourceRequired"));
    }

    [TestMethod]
    public async Task FakeSourceIdsOrAdditionalFields_AreRejected_WithoutDocumentFallback()
    {
        foreach(var output in new[] { """{"answer":"RDF는 관계입니다. [P01]"}""", """{"answer":"관계입니다.","evidenceId":"R01"}""" })
        {
            var source = new NoSources(); var model = new Model { Output=output };
            var result = await Orchestrator(source,model,Path.GetTempPath()).ExecuteAsync(
                new("RDF란?",new(),QueryMode.GeneralKnowledge),new("general","general"));
            Assert.AreEqual(EvidenceStatus.Error,result.Integrated.Status);
            Assert.IsEmpty(result.Integrated.Evidence);
            Assert.AreEqual(0,source.Calls);
        }
    }

    [TestMethod]
    public async Task ModeSnapshot_IsImmutable_AndCancellationStopsBeforeAnySourceOrModel()
    {
        var source = new NoSources(); var model = new Model();
        var orchestrator = Orchestrator(source,model,Path.GetTempPath());
        var session = new QuerySession(orchestrator.ExecuteAsync);
        var turn = await session.SubmitAsync("RDF란?",new AppSettings(),new("general","general"),mode:QueryMode.GeneralKnowledge);
        Assert.AreEqual(QueryMode.GeneralKnowledge,turn.Request.Mode);
        using var cancel = new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>orchestrator.ExecuteAsync(new("RDF란?",new(),QueryMode.GeneralKnowledge),new("general","general"),cancel.Token));
        Assert.HasCount(1,model.Prompts);Assert.AreEqual(0,source.Calls);
    }

    [TestMethod]
    public void IntegratedPresentation_PreservesConditionExceptionAndQuantity_WithoutDocumentListingOrNewInference()
    {
        var source = new SourceReference("synthetic","Rev.1","synthetic/main/article/1","synthetic-private.pdf",1,1);
        var quote = "① 신청하면 7일이다.\n다만 4개월 미만은 제외한다.";
        var evidence = new Evidence("P01",quote,source);
        var answer = new QueryAnswer(AnswerKind.Integrated,EvidenceStatus.Partial,"자료를 나열합니다.",[new("P01",quote)],[evidence],[]);
        var text = QueryPresenter.IntegratedText(answer);
        StringAssert.Contains(text,"신청하면 7일이다. 다만 4개월 미만은 제외한다.");
        Assert.AreEqual(-1,text.IndexOf("synthetic-private.pdf",StringComparison.Ordinal)); Assert.AreEqual(-1,text.IndexOf("자료를 나열",StringComparison.Ordinal));
        var compact = QueryPresenter.IntegratedSummary(answer);
        StringAssert.StartsWith(compact, "① 신청하면 7일이다. 다만 4개월 미만은 제외한다.");
        StringAssert.Contains(compact, "[P01]");
        Assert.AreEqual("처리 1.25초", QueryPresenter.CardTiming(TimeSpan.FromMilliseconds(1250)));
        Assert.AreEqual("처리 <0.01초", QueryPresenter.CardTiming(TimeSpan.FromMilliseconds(1)));
        Assert.AreEqual("처리 시간 미기록", QueryPresenter.CardTiming(null));
        Assert.AreEqual(quote,answer.Claims.Single().Quote);
        var conflict = new QueryAnswer(AnswerKind.Integrated,EvidenceStatus.Conflict,"충돌로 결론을 보류합니다.",answer.Claims,answer.Evidence,[]);
        Assert.AreEqual(conflict.Message,QueryPresenter.IntegratedText(conflict));
        Assert.AreEqual(conflict.Message,QueryPresenter.IntegratedSummary(conflict));
    }
}

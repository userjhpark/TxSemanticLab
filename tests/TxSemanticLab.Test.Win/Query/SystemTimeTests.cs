using System.Text.Json;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class SystemTimeTests
{
    [TestMethod]
    [DataRow("현재 시간은?")]
    [DataRow("오늘 날짜 알려줘")]
    [DataRow("오늘 무슨 요일인가요?")]
    public async Task ClockQuestion_IsDeterministic_NoModelOrDocumentEvidence(string question)
    {
        using var f = new QueryFixture();
        var instant = new DateTimeOffset(2026, 12, 31, 23, 59, 58, TimeSpan.FromHours(9));
        var request = new QueryRequest(question, new(), capturedAt: instant, timeZoneId: "Korea Standard Time");
        var result = await f.Orchestrator().ExecuteAsync(request, f.Scope);
        Assert.IsEmpty(f.Model.Calls);
        Assert.IsNull(result.Conversation);
        Assert.IsEmpty(result.Integrated.Evidence);
        Assert.IsEmpty(result.Integrated.Claims);
        Assert.AreEqual(EvidenceStatus.NotFound, result.DocumentIntegrated!.Status);
        var expected = new EvaluationCase("Q01", "Synthetic source question", "synthetic", [1], true,
            ExpectedReviewStatus.Confirmed, "synthetic-reviewer", "System information is not a document answer", [], "", [1]);
        Assert.IsFalse(EvaluationScoring.Measure(expected, result.DocumentIntegrated, new HashSet<string>()).Answered);
        StringAssert.Contains(QueryPresenter.IntegratedText(result.Integrated), "2026-12-31 23:59:58 +09:00 (목요일)");
        StringAssert.Contains(result.Integrated.Message, "Korea Standard Time");
        var saved = JsonSerializer.Serialize(result);
        StringAssert.Contains(saved, "CapturedAt");
        Assert.AreEqual(instant, request.CapturedAt);
    }

    [TestMethod]
    public async Task ExplicitDate_StaysInQuestion_ClockIsSeparateContext()
    {
        using var f = new QueryFixture();
        var q = new QueryRequest("2025-01-01 기준으로 RDF란 무엇인가요?", new(), QueryMode.GeneralKnowledge,
            capturedAt: new DateTimeOffset(2027,1,1,0,0,1,TimeSpan.FromHours(9)), timeZoneId: "Korea Standard Time");
        await f.Orchestrator().ExecuteAsync(q, f.Scope);
        Assert.HasCount(1, f.Model.Calls);
        StringAssert.Contains(f.Model.Calls[0].Prompt, "2025-01-01");
        StringAssert.Contains(f.Model.Calls[0].Prompt, "2027-01-01T00:00:01");
        StringAssert.Contains(f.Model.Calls[0].Prompt, "explicit date in the question takes priority");
    }

    [TestMethod]
    public async Task PolicyQuestion_IsNotClockAnswer_AndCanceledClockQueryDoesNotRun()
    {
        using var f = new QueryFixture();
        var result = await f.Orchestrator().ExecuteAsync(new("오늘 기준 내 연차는 며칠인가요?",new(),QueryMode.GeneralKnowledge),f.Scope);
        CollectionAssert.Contains(result.Integrated.Warnings.ToArray(), "CompanySourceRequired");
        Assert.IsFalse(result.Integrated.Warnings.Contains("SystemClockOnly"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => f.Orchestrator().ExecuteAsync(new("현재 시간은?",new()),f.Scope,new CancellationToken(true)));
        var now = DateTimeOffset.Now;
        var request = new QueryRequest("현재 시간은?", new());
        Assert.IsTrue(request.CapturedAt >= now && request.CapturedAt <= DateTimeOffset.Now);
        Assert.AreEqual(TimeZoneInfo.Local.Id,request.TimeZoneId);
    }
}



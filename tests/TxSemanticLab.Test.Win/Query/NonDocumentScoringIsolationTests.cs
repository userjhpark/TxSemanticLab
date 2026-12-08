using System.Text.Json;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class NonDocumentScoringIsolationTests
{
    private static EvaluationCase Expected(string fact)=>new("Q01","Synthetic scoring isolation","synthetic",[1],true,
        ExpectedReviewStatus.Confirmed,"synthetic-reviewer","Computed/model/system strings are not document facts",[new([fact])],"synthetic source",[1]);

    [TestMethod]
    public async Task CalculationValue_IsNotCountedAsQuotedDocumentFact_WhileActualRuleRemainsScorable()
    {
        using var f=new QueryFixture(AnnualLeaveTests.RulesText(),singlePage:true);
        var result=await f.Orchestrator().ExecuteAsync(new("연차 계산",new(),annualLeave:AnnualLeaveTests.Input()),f.Scope);
        Assert.AreEqual(18m,result.AnnualLeave!.GrantedDays);
        StringAssert.Contains(result.Integrated.Message,"발생: 18일");
        var source=result.DocumentIntegrated ?? result.Integrated;
        Assert.IsNotNull(result.DocumentIntegrated);
        var ids=result.EvidenceBindings.Select(e=>e.EvidenceId).ToHashSet();
        Assert.IsFalse(EvaluationScoring.Measure(Expected("18일"),source,ids).ExpectedFactMatch);
        Assert.IsTrue(EvaluationScoring.Measure(Expected("17일"),source,ids).ExpectedFactMatch);
        Assert.IsFalse(source.Message.Contains("발생: 18일",StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task GeneralConversationOnlyString_IsNotDocumentAnswerOrFact()
    {
        using var f=new QueryFixture();
        f.Model.Respond=(_,_)=>Task.FromResult(JsonSerializer.Serialize(new{answer="합성 대화 표식 7319"}));
        var result=await f.Orchestrator().ExecuteAsync(new("일반 지식이란 무엇인가요?",new(),QueryMode.GeneralKnowledge),f.Scope);
        Assert.IsTrue(result.Conversation!.ModelGenerated);
        var measurement=EvaluationScoring.Measure(Expected("7319"),result.DocumentIntegrated ?? result.Integrated,new HashSet<string>());
        Assert.IsFalse(measurement.Answered);Assert.IsFalse(measurement.ExpectedFactMatch);
        Assert.IsNotNull(result.DocumentIntegrated);Assert.IsNull(f.Search.LastRequest);
    }

    [TestMethod]
    public async Task SystemClockOnlyDate_IsNotDocumentAnswerOrFact()
    {
        using var f=new QueryFixture();
        var result=await f.Orchestrator().ExecuteAsync(new("현재 시간은?",new(),capturedAt:new DateTimeOffset(2026,12,31,23,59,58,TimeSpan.FromHours(9)),timeZoneId:"Korea Standard Time"),f.Scope);
        StringAssert.Contains(result.Integrated.Message,"2026-12-31");
        var measurement=EvaluationScoring.Measure(Expected("2026-12-31"),result.DocumentIntegrated ?? result.Integrated,new HashSet<string>());
        Assert.IsFalse(measurement.Answered);Assert.IsFalse(measurement.ExpectedFactMatch);
        Assert.IsNotNull(result.DocumentIntegrated);Assert.IsEmpty(f.Model.Calls);
    }
}


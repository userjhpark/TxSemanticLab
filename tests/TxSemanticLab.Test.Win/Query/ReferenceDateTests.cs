using System.Text.Json;
using TxSemanticLab.Core.Models;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Evaluation;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class ReferenceDateTests
{
    private static readonly DateTimeOffset Instant = new(2027,1,1,0,0,1,TimeSpan.FromHours(9));

    [TestMethod]
    [DataRow("2000-02-29 기준으로 알려줘", "2000-02-29", "Explicit")]
    [DataRow("기준일: 2026.3.1", "2026-03-01", "Explicit")]
    [DataRow("2025년 1월 2일을 기준일로 지정", "2025-01-02", "Explicit")]
    [DataRow("2024/2/29 기준", "2024-02-29", "Explicit")]
    [DataRow("입사일은 2020-03-01이고 오늘 기준 내 연차는?", "2027-01-01", "SystemDate")]
    [DataRow("입사일 2020-03-01, 2025-03-01 기준으로", "2025-03-01", "Explicit")]
    [DataRow("기준일을 2025-03-01로 해줘", "2025-03-01", "Explicit")]
    [DataRow("오늘 날짜", "2027-01-01", "SystemDate")]
    public void Resolve_ValidBaselineAndOtherDates(string question,string date,string source)
    {
        var r = new QueryRequest(question,new(),capturedAt:Instant).ReferenceDate;
        Assert.IsTrue(r.IsValid); Assert.AreEqual(date,r.Date); Assert.AreEqual(source,r.Source);
    }

    [TestMethod]
    [DataRow("2025-02-29 기준", "Invalid")]
    [DataRow("2025-13-01 기준", "Invalid")]
    [DataRow("2월 3일 기준", "Invalid")]
    [DataRow("내일 기준", "Invalid")]
    [DataRow("기준일은 2월 3일", "Invalid")]
    [DataRow("기준일은 내일", "Invalid")]
    [DataRow("기준일을 2월 3일로 해줘", "Invalid")]
    [DataRow("2025-01-01 또는 2026-01-01 기준", "Ambiguous")]
    [DataRow("2025-01-01 기준, 2026-01-01 기준", "Ambiguous")]
    [DataRow("2025-01-01 기준, 오늘 기준", "Ambiguous")]
    [DataRow("2025-01-01 기준, 내일 기준", "Invalid")]
    public async Task InvalidOrAmbiguous_DoesNotBecomeTodayOrRunModel(string question,string status)
    {
        using var f=new QueryFixture();
        var request=new QueryRequest(question,new(),capturedAt:Instant);
        Assert.AreEqual(status,request.ReferenceDate.Status);
        Assert.IsNull(request.ReferenceDate.Date);
        var result=await f.Orchestrator().ExecuteAsync(request,f.Scope);
        Assert.AreEqual(EvidenceStatus.Error,result.Integrated.Status);
        Assert.IsEmpty(f.Model.Calls);Assert.IsNull(f.Search.LastRequest);
        Assert.IsNull(result.Conversation);
    }

    [TestMethod]
    public async Task StructuredModelValues_MustMatchCodeContext_AndStayOutsideDocumentScore()
    {
        foreach(var bad in new[]{false,true})
        {
            using var f=new QueryFixture();
            var request=new QueryRequest("2001-02-03을 기준일로 지정합니다. 기준일과 질문 접수 시각의 날짜를 구분해서 알려주세요.",new(),QueryMode.GeneralKnowledge,capturedAt:Instant,timeZoneId:"Korea Standard Time");
            f.Model.Respond=(_,_)=>Task.FromResult(JsonSerializer.Serialize(new {referenceDate=bad?"2027-01-01":"2001-02-03",capturedAt="2027-01-01 00:00:01",timeZoneId="Korea Standard Time"}));
            var result=await f.Orchestrator().ExecuteAsync(request,f.Scope);
            Assert.AreEqual(!bad,result.StructuredDate!.Validated);
            Assert.AreEqual(bad?EvidenceStatus.Error:EvidenceStatus.Partial,result.Integrated.Status);
            Assert.IsNull(result.Conversation);Assert.IsEmpty(result.Integrated.Claims);Assert.IsEmpty(result.Integrated.Evidence);
            Assert.AreEqual(EvidenceStatus.NotFound,result.DocumentIntegrated!.Status);
            var expected=new EvaluationCase("Q01","Synthetic source question","synthetic",[1],true,ExpectedReviewStatus.Confirmed,"synthetic","system info excluded",[],"",[1]);
            Assert.IsFalse(EvaluationScoring.Measure(expected,result.DocumentIntegrated,new HashSet<string>()).Answered);
            Assert.IsNull(f.Search.LastRequest);
        }
    }
}


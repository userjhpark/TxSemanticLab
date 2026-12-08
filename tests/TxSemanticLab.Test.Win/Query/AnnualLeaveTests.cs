using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class AnnualLeaveTests
{
    // Synthetic numeric thresholds deliberately differ from the company PDF. No company fact is approved by these tests.
    internal static string RulesText(int threshold=81,int baseDays=17,int cap=27)=>
        $"제1조 (연차유급휴가)\n① 회사는 1년간 {threshold}퍼센트 이상 출근한 직원에게 {baseDays}일의 유급휴가를 주어야 한다.\n"+
        $"② 회사는 계속하여 근로한 기간이 1년 미만인 직원 또는 1년간 {threshold}퍼센트 미만 출근한 직원에게 1개월 개근 시 1일의 유급휴가를 주어야 한다.\n"+
        $"③ 회사는 3년 이상 계속하여 근로한 직원에게는 제1항에 따른 휴가에 최초 1년을 초과하는 계속 근로 연수 매 2년에 대하여 1일을 가산한 유급휴가를 주어야 한다. 이 경우 가산휴가를 포함한 총 휴가 일수는 {cap}일을 한도로 한다.\n"+
        "④ 회사는 제1항부터 제3항까지의 규정에 따른 휴가를 직원이 청구한 시기에 주어야 하고, 합성 조건에서는 그 시기를 변경할 수 있다.\n"+
        "⑤ 제1항부터 제2항까지의 규정을 적용하는 경우 다음 각 호의 어느 하나에 해당하는 기간은 출근한 것으로 본다. 1. 합성 휴업 기간 2. 합성 휴가 기간 3. 합성 휴직 기간\n"+
        "⑥ 제1항부터 제3항까지의 규정에 따른 휴가는 1년간(계속하여 근로한 기간이 1년 미만인 근로자의 제2항에 따른 유급휴가는 최초 1년의 근로가 끝날 때까지의 기간을 말함) 행사하지 아니하면 소멸된다. 다만, 회사의 귀책사유로 사용하지 못한 경우에는 그러하지 아니하다.\n제137조 (일부적용제외자)\n① 일용직, 기간을 정한 계약직 등의 경우 개별근로계약의 내용을 우선적으로 적용하되, 개별근로계약 내용에 정함이 없는 사항에 관하여는 본 규칙 등 회사의 제 규정 및 관계법령에 따른다.\n② 기타 법령에 의하여 휴직중인 자에 대하여는 그 기간 중 본 규칙을 적용하지 아니한다.\n부 칙\n제99조 (시행일)\n본 규칙은 2000년 1월 1일부터 시행한다.";
    internal static string RuleSummary(int baseDays=17)=>RulesText(baseDays:baseDays).Split("제137조")[0].Trim();
    internal static AnnualLeaveInput Input(int year=2026,decimal rate=81,decimal used=2.5m,bool? adjusted=true,int? perfect=null,DateTime? hire=null,DateTime? reference=null)=>
        new(hire??new DateTime(2023,3,1),reference??new DateTime(year,3,1),rate,used,new DateTime(year-1,3,1),new DateTime(year,3,1),perfect,true,adjusted,true,true,true);
    private static QueryRequest Request(AnnualLeaveInput input)=>new("연차 계산",new(),annualLeave:input);

    [TestMethod]
    [DataRow(2024,17)]
    [DataRow(2025,17)]
    [DataRow(2026,18)]
    [DataRow(2028,19)]
    [DataRow(2050,27)]
    public async Task GroundedSyntheticRules_CalculateSeniorityCapAndDecimalUsage(int year,int expected)
    {
        using var f=new QueryFixture(RulesText(),singlePage:true);var result=await f.Orchestrator().ExecuteAsync(Request(Input(year)),f.Scope);
        Assert.AreEqual("Calculated",result.AnnualLeave!.Status,string.Join(";",result.AnnualLeave.Confirmations)+" "+string.Join(",",result.Integrated.Warnings));
        Assert.AreEqual((decimal)expected,result.AnnualLeave.GrantedDays);Assert.AreEqual(expected-2.5m,result.AnnualLeave.RemainingDays);
        Assert.AreEqual(year-2023,result.AnnualLeave.CalendarYears);
        Assert.HasCount(3,result.Integrated.Evidence);Assert.IsNull(result.Conversation);Assert.IsEmpty(f.Model.Calls);
        Assert.AreEqual(f.Document.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article && c.ArticleNo==1).Content,result.Integrated.Claims.Single(c=>c.EvidenceId=="P01").Quote);
        Assert.HasCount(3,result.EvidenceBindings);
    }

    [TestMethod]
    public async Task AttendanceThresholdBelow_PerfectMonthMissing_AndUnknownFactsNeverBecomeZero()
    {
        using var f=new QueryFixture(RulesText(),singlePage:true);
        foreach(var input in new[]{Input(rate:80.99m),Input(adjusted:null),new AnnualLeaveInput(),Input(used:99),Input(rate:101),Input(rate:-1),Input(used:-1)})
        {
            var r=await f.Orchestrator().ExecuteAsync(Request(input),f.Scope);
            Assert.AreEqual("NeedsConfirmation",r.AnnualLeave!.Status);
            Assert.IsNull(r.AnnualLeave.GrantedDays);Assert.IsNull(r.AnnualLeave.RemainingDays);Assert.IsNotEmpty(r.AnnualLeave.Confirmations);
            Assert.IsNull(r.Conversation);
        }
        Assert.IsEmpty(f.Model.Calls);
    }

    [TestMethod]
    public async Task FirstYear_UsesConfirmedCompletedPerfectMonths_NotAnnualAttendance()
    {
        using var f=new QueryFixture(RulesText(),singlePage:true);
        var hire=new DateTime(2026,1,1);var reference=new DateTime(2026,4,1);
        var r=await f.Orchestrator().ExecuteAsync(Request(Input(rate:50,used:0,perfect:2,hire:hire,reference:reference)),f.Scope);
        Assert.AreEqual(2m,r.AnnualLeave!.GrantedDays);Assert.AreEqual(2m,r.AnnualLeave.RemainingDays);Assert.AreEqual(3,r.AnnualLeave.CalendarMonths);
        foreach(var count in new int?[]{null,4,-1})
        {
            var missing=await f.Orchestrator().ExecuteAsync(Request(Input(used:0,perfect:count,hire:hire,reference:reference)),f.Scope);
            Assert.IsNull(missing.AnnualLeave!.GrantedDays);
        }
    }

    [TestMethod]
    public async Task MissingAssessmentPeriod_LeapHire_FutureHireAndWrongPeriod_AreNotGuessed()
    {
        using var f=new QueryFixture(RulesText(),singlePage:true);
        foreach(var input in new[]{new AnnualLeaveInput(new DateTime(2023,3,1),new DateTime(2026,3,1),81,0,continuousServiceConfirmed:true,adjustedAttendanceConfirmed:true,usageBucketConfirmed:true,serviceYearScopeConfirmed:true),
            Input(hire:new DateTime(2024,2,29)),Input(hire:new DateTime(2030,1,1)),Input(hire:new DateTime(2026,1,31),reference:new DateTime(2026,4,1),perfect:2)})
        {
            var r=await f.Orchestrator().ExecuteAsync(Request(input),f.Scope);Assert.IsNull(r.AnnualLeave!.GrantedDays);Assert.IsNotEmpty(r.AnnualLeave.Confirmations);
        }
        var beforeAnniversary=await f.Orchestrator().ExecuteAsync(Request(Input(year:2026,reference:new DateTime(2026,2,28))),f.Scope);
        Assert.AreEqual(2,beforeAnniversary.AnnualLeave!.CalendarYears);
        Assert.IsNull(beforeAnniversary.AnnualLeave.GrantedDays); // submitted attendance interval belongs to a different grant year
    }

    [TestMethod]
    public async Task PendingRdfExcluded_ApprovedEquivalentAccepted_ApprovedConflictStopsCalculation()
    {
        using var f=new QueryFixture(RulesText(),singlePage:true);
        await f.Import(RuleSummary(baseDays:19),approve:false);
        var pending=await f.Orchestrator().ExecuteAsync(Request(Input()),f.Scope);Assert.AreEqual(18m,pending.AnnualLeave!.GrantedDays);Assert.IsEmpty(pending.Rdf.Evidence);
        await f.Import(RuleSummary(),id:"same",approve:true);
        var same=await f.Orchestrator().ExecuteAsync(Request(Input()),f.Scope);Assert.AreEqual(18m,same.AnnualLeave!.GrantedDays,string.Join(",",same.Integrated.Warnings)+"; "+string.Join(";",same.AnnualLeave.Confirmations));Assert.HasCount(1,same.Rdf.Evidence);
        await f.Import(RuleSummary(baseDays:19),id:"conflict",approve:true);
        var conflict=await f.Orchestrator().ExecuteAsync(Request(Input()),f.Scope);Assert.AreEqual(EvidenceStatus.Conflict,conflict.Integrated.Status);Assert.IsNull(conflict.AnnualLeave!.GrantedDays);Assert.IsNull(conflict.Conversation);
    }

    [TestMethod]
    public async Task UnmappedApprovedRdf_UnsupportedPdfAndRdfFailure_BlockInsteadOfChat()
    {
        using(var f=new QueryFixture(RulesText(),singlePage:true))
        {
            await f.Import("Synthetic approved summary without executable policy mapping");
            var r=await f.Orchestrator().ExecuteAsync(Request(Input()),f.Scope);Assert.IsNull(r.AnnualLeave!.GrantedDays);
            var error=await f.Orchestrator(rdf:new QueryFixture.RdfStub{Error=new IOException("synthetic failure")}).ExecuteAsync(Request(Input()),f.Scope);
            Assert.AreEqual(EvidenceStatus.Error,error.Integrated.Status);Assert.IsNull(error.Conversation);Assert.IsNull(error.AnnualLeave!.GrantedDays);
        }
        using(var f=new QueryFixture(RulesText().Replace("개근 시 1일","개근 시 2일"),singlePage:true))
        {var r=await f.Orchestrator().ExecuteAsync(Request(Input()),f.Scope);Assert.IsNull(r.AnnualLeave!.GrantedDays);}
    }

    [TestMethod]
    public async Task TypedReferenceDatePriority_ConflictsCanceledQueryAndUnstructuredRequest()
    {
        using var f=new QueryFixture(RulesText(),singlePage:true);
        var request=Request(Input());Assert.AreEqual("2026-03-01",request.ReferenceDate.Date);Assert.AreEqual("Explicit",request.ReferenceDate.Source);
        var conflict=new QueryRequest("2025-03-01 기준 연차 계산",new(),annualLeave:Input());Assert.IsFalse(conflict.ReferenceDate.IsValid);
        var stopped=await f.Orchestrator().ExecuteAsync(conflict,f.Scope);Assert.AreEqual(EvidenceStatus.Error,stopped.Integrated.Status);Assert.IsEmpty(f.Model.Calls);
        await Assert.ThrowsAsync<OperationCanceledException>(()=>f.Orchestrator().ExecuteAsync(Request(Input()),f.Scope,new CancellationToken(true)));
        var unstructured=await f.Orchestrator().ExecuteAsync(new("내 연차 계산해줘",new()),f.Scope);Assert.IsNull(unstructured.AnnualLeave!.GrantedDays);Assert.IsNull(unstructured.Conversation);
        var snapshot=Request(new AnnualLeaveInput());Assert.AreEqual("SystemDate",snapshot.ReferenceDate.Source);
    }
}



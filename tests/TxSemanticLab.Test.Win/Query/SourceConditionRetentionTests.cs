using System.Text.Json;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class SourceConditionRetentionTests
{
    internal const string Source = "제1조 (합성 경조휴가)\n① 신청한 직원에게 경조휴가를 부여한다.\n1. 배우자의 부모 사망: 7일\n2. 자녀 결혼: 2일\n② 전후에 연속 사용하는 것을 사용 원칙으로 한다.\n③ 사망으로 인한 경조휴가는 사유가 발생한 날 또는 다음날에 사용할 수 있다.\n평일 근무시간 종료 후에는 다음날부터 시작한다.\n④ 별도 증빙 서류를 확인한다.";
    private static void Select(QueryFixture f,bool timing=false,bool empty=false,bool forged=false)
    {
        f.Model.Respond=(prompt,_)=>
        {
            if(prompt.StartsWith("Extract",StringComparison.Ordinal))return Task.FromResult("{\"keywords\":[\"부모\",\"사망\"]}");
            if(prompt.StartsWith("Choose",StringComparison.Ordinal))return Task.FromResult("{\"articleNumber\":1}");
            if(prompt.StartsWith("Answer this basic",StringComparison.Ordinal))return Task.FromResult("{\"answer\":\"합성 일반 응답\"}");
            using var json=JsonDocument.Parse(prompt[(prompt.IndexOf('\n')+1)..]);
            var e=json.RootElement.GetProperty("evidence")[0];
            var parents=e.GetProperty("passages").EnumerateArray().Where(p=>p.GetProperty("text").GetString()!.Contains("7일")).Take(1);
            if(timing)parents=parents.Concat(e.GetProperty("passages").EnumerateArray().Where(p=>p.GetProperty("text").GetString()!.StartsWith("③")));
            return Task.FromResult(JsonSerializer.Serialize(new{claims=parents.Where(_=>!empty).Select(p=>new{evidenceId=forged?"P99":e.GetProperty("id").GetString(),passageId=p.GetProperty("passageId").GetString()}).ToArray()}));
        };
    }
    private static QueryRequest Ask(string text="배우자의 부모가 돌아가셔도 휴가를 받을 수 있나요?")=>new(text,new());

    [TestMethod]
    public async Task ValidParentOnly_PreservesWholeOriginalTimingAndException_WithAuditAndSameValidator()
    {
        using var f=new QueryFixture(Source,singlePage:true);Select(f);
        var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
        Assert.HasCount(2,result.Pdf.Claims);var added=result.Pdf.Claims.Single(c=>c.Quote.StartsWith("③"));
        StringAssert.Contains(added.Quote,"근무시간 종료 후에는 다음날부터 시작한다.");
        Assert.IsTrue(f.Document.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article).Content.Contains(added.Quote,StringComparison.Ordinal));
        Assert.HasCount(1,result.SourceConditionRetentions);var audit=result.SourceConditionRetentions.Single();
        Assert.AreEqual(AnswerKind.Pdf,audit.Kind);Assert.AreEqual("P01",audit.EvidenceId);
        using var raw=JsonDocument.Parse(audit.ModelSelection);Assert.AreEqual(1,raw.RootElement.GetProperty("claims").GetArrayLength());
        Assert.AreEqual(added.Quote,Source.Substring(audit.SourceStart,added.Quote.Length));
        Assert.HasCount(1,f.Model.Calls.Where(c=>c.Prompt.StartsWith("Select up to",StringComparison.Ordinal)).ToArray());
        Assert.IsNull(result.Conversation);
    }

    [TestMethod]
    public async Task AlreadySelectedTiming_IsNotDuplicated_AndWeddingQuestionDoesNotAcquireDeathCondition()
    {
        using var f=new QueryFixture(Source,singlePage:true);Select(f,timing:true);
        var complete=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);Assert.HasCount(2,complete.Pdf.Claims);Assert.IsEmpty(complete.SourceConditionRetentions);
        Select(f);
        var wedding=await f.Orchestrator().ExecuteAsync(Ask("자녀 결혼 휴가를 받을 수 있나요?"),f.Scope);Assert.HasCount(1,wedding.Pdf.Claims);Assert.IsEmpty(wedding.SourceConditionRetentions);
    }

    [TestMethod]
    public async Task EmptySelectionAndForgedId_AreNeverRepairedIntoAnAnswer()
    {
        using var f=new QueryFixture(Source,singlePage:true);Select(f,empty:true);
        var abstain=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);Assert.AreEqual(EvidenceStatus.NotFound,abstain.Pdf.Status);Assert.IsEmpty(abstain.SourceConditionRetentions);
        Select(f,forged:true);
        var invalid=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);Assert.AreEqual(EvidenceStatus.Error,invalid.Pdf.Status);Assert.IsEmpty(invalid.SourceConditionRetentions);Assert.IsNull(invalid.Conversation);
    }

    [TestMethod]
    public async Task ApprovedRdfSelection_RemainsSeparate_NoPdfConditionGraftedIntoRdf()
    {
        using var f=new QueryFixture(Source,singlePage:true);await f.Import(Source);Select(f);
        var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
        Assert.HasCount(2,result.Pdf.Claims);Assert.HasCount(1,result.Rdf.Claims);
        Assert.IsTrue(result.SourceConditionRetentions.All(r=>r.Kind==AnswerKind.Pdf));
        Assert.IsTrue(result.Rdf.Claims.All(c=>c.EvidenceId.StartsWith('R')));
    }

    [TestMethod]
    public async Task AmbiguousOrOversizedSourceCondition_FailsClosed()
    {
        foreach(var text in new[]{Source+"\n⑤ 사망으로 인한 경조휴가는 발생한 날 다음날에 시작하지만 별도 확인한다.",
            Source.Replace("\n④", " "+new string('가',260)+"\n④")})
        {
            using var f=new QueryFixture(text,singlePage:true);Select(f);
            var result=await f.Orchestrator().ExecuteAsync(Ask(),f.Scope);
            Assert.AreEqual(EvidenceStatus.Error,result.Pdf.Status);Assert.IsNull(result.Conversation);Assert.IsEmpty(result.SourceConditionRetentions);
        }
    }

    [TestMethod]
    public void MissingContextSpanOrThreeClaimLimit_IsNotBypassed()
    {
        using var f=new QueryFixture(Source,singlePage:true);
        var article=f.Document.Chunks.Single(c=>c.Kind==DocumentChunkKind.Article);
        var verified=new VerifiedEvidence(f.Pdf(article),f.Document.SnapshotId,f.Document.FileSha256,null);
        var context=new RagContextBuilder().Build(AnswerKind.Pdf,[verified],Ask().Question);
        var item=context.Items.Single();var parent=item.Passages.Single(p=>p.Text.Contains("7일"));
        var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var raw=JsonSerializer.Serialize(new{claims=new[]{new{evidenceId="P01",passageId=parent.Id}}});
        var withoutTiming=context with{Items=new[]{item with{Excerpt=parent.Text,Passages=new[]{parent}}}};
        var claims=validator.ValidateClaims(raw,withoutTiming);
        Assert.ThrowsExactly<QueryValidationException>(()=>SourceConditionRetention.Apply(Ask().Question,withoutTiming,raw,claims));
        var selected=item.Passages.Where(p=>!p.Text.StartsWith("③")).Take(3).ToArray();Assert.HasCount(3,selected);
        raw=JsonSerializer.Serialize(new{claims=selected.Select(p=>new{evidenceId="P01",passageId=p.Id})});
        claims=validator.ValidateClaims(raw,context);
        Assert.ThrowsExactly<QueryValidationException>(()=>SourceConditionRetention.Apply(Ask().Question,context,raw,claims));
    }
}

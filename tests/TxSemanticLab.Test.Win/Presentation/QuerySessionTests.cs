using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Presentation;

[TestClass]
public sealed class QuerySessionTests
{
    private static readonly QueryScope Scope = new("synthetic-ui-data", "synthetic-ui-doc");
    internal static QueryExecution Result(QueryRequest request, QueryScope scope, bool measured = true)
    {
        var source = new SourceReference(scope.DocumentId, "Rev.1", scope.DocumentId + "/main/article/50", "synthetic.pdf", 21, 23);
        var p = new Evidence("P01", "합성 PDF 인용", source);
        var r = new Evidence("R01", "합성 RDF 인용", source, [], new(scope.DatasetId, "v1", "rule", "urn:synthetic:rule", "approved.ttl", "ontology.ttl"));
        QueryAnswer Answer(AnswerKind kind, params Evidence[] evidence) => new(kind, EvidenceStatus.Partial, "합성 검증",
            evidence.Select(e => new AnswerClaim(e.Id, e.Content)).ToArray(), evidence, []);
        IReadOnlyList<QueryGenerationStep> steps = measured ? [new("synthetic", new(LlmModel.Phi4Mini, "synthetic", "r1", "hash",
            LlmExecutionDevice.Cpu, "CPUExecutionProvider", true, "synthetic failure", 10, 10, "EndOfSequence", TimeSpan.FromHours(1)))] : [];
        return new(request, scope, Answer(AnswerKind.Pdf, p), Answer(AnswerKind.Rdf, r), Answer(AnswerKind.Integrated, p, r),
            EvidenceAgreement.Unverified, DatasetStatus.Partial, TimeSpan.FromHours(2), steps, ["합성"], "And");
    }

    [TestMethod]
    public async Task SnapshotChangesWhileRunning_AreNextTurnOnly_AndSummaryUsesActualExecution()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        QueryRequest? submitted = null;
        var session = new QuerySession(async (r, s, t) => { submitted = r; await release.Task.WaitAsync(t); return Result(r, s); });
        var next = new AppSettings();
        var pending = session.SubmitAsync("첫 질문", next, Scope);
        next = new(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred, SearchEngine.Lucene);
        Assert.AreEqual(LlmModel.Qwen3, submitted!.Options.Model);
        Assert.AreEqual(SearchEngine.SQLite, submitted.Options.Search);
        release.SetResult();
        var first = await pending;
        var second = await session.SubmitAsync("다음 질문", next, Scope);
        Assert.AreEqual(SearchEngine.SQLite, session.History[0].Request.Options.Search);
        Assert.AreEqual(SearchEngine.Lucene, second.Request.Options.Search);
        var text = QueryPresenter.Summary(first);
        StringAssert.Contains(text, "Phi-4-mini"); // actual metadata differs deliberately from requested Qwen
        StringAssert.Contains(text, "CPU 대체");
        Assert.IsFalse(text.Contains("Qwen", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("SQLite", StringComparison.Ordinal) || text.Contains("Lucene", StringComparison.Ordinal));
        Assert.AreSame(first, session.History[0]);
    }

    [TestMethod]
    public async Task CancelDoesNotPublishReturnedSuccess_AndBusyIsReleased()
    {
        using var canceled = new CancellationTokenSource();
        var session = new QuerySession((r, s, _) => { canceled.Cancel(); return Task.FromResult(Result(r, s)); });
        var turn = await session.SubmitAsync("취소 질문", new(), Scope, canceled.Token);
        Assert.AreEqual(TurnState.Canceled, turn.State);
        Assert.IsNull(turn.Execution);
        Assert.IsFalse(session.IsBusy);
        StringAssert.Contains(QueryPresenter.Summary(turn), "실제 모델 미확인");
    }

    [TestMethod]
    public async Task ConcurrentSubmissionIsRejected_ThenNextQuestionCanRun()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new QuerySession(async (r, s, t) => { await release.Task.WaitAsync(t); return Result(r, s); });
        var first = session.SubmitAsync("처리 중", new(), Scope);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => session.SubmitAsync("중복", new(), Scope));
        release.SetResult(); await first;
        await session.SubmitAsync("다음", new(), Scope);
        Assert.HasCount(2, session.History);
    }

    [TestMethod]
    public async Task UnexpectedResponseIdentity_IsNeverPublished()
    {
        var session = new QuerySession((r, s, _) => Task.FromResult(Result(new("다른 질문", r.Options), s)));
        var turn = await session.SubmitAsync("원래 질문", new(), Scope);
        Assert.AreEqual(TurnState.Failed, turn.State);
        Assert.IsNull(turn.Execution);
        Assert.AreEqual("TurnIdentityMismatch", turn.ErrorCode);
    }

    [TestMethod]
    public async Task FailedExecutionDoesNotInventActualModelDeviceOrSensitiveErrorText()
    {
        var session = new QuerySession((_, _, _) => Task.FromException<QueryExecution>(new IOException("private-path-or-text")));
        var turn = await session.SubmitAsync("실패 질문", new(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred), Scope);
        var summary = QueryPresenter.Summary(turn);
        Assert.AreEqual(TurnState.Failed, turn.State);
        StringAssert.Contains(summary, "실제 모델 미확인"); StringAssert.Contains(summary, "실제 장치 미확인");
        Assert.IsFalse(summary.Contains("private-path", StringComparison.Ordinal));
        Assert.AreEqual("QueryFailed", turn.ErrorCode);
    }

    [TestMethod]
    public async Task WallClockDoesNotUseSumOfStepDurationsOrBackendReportedDuration()
    {
        var session = new QuerySession((r, s, _) => Task.FromResult(Result(r, s)));
        var turn = await session.SubmitAsync("시간 검증", new(), Scope);
        Assert.IsTrue(turn.Elapsed < TimeSpan.FromMinutes(1));
        StringAssert.Contains(QueryPresenter.Summary(turn), QueryPresenter.Seconds(turn.Elapsed));
        Assert.AreEqual(TimeSpan.FromHours(2), turn.Execution!.Elapsed);
    }

    [TestMethod]
    [DataRow(AnswerKind.Pdf)]
    [DataRow(AnswerKind.Rdf)]
    [DataRow(AnswerKind.Integrated)]
    public void SourceRenderingStaysWithinAnswerEvidence_AndRetainsPdfRdfOntologyNames(AnswerKind kind)
    {
        var result = Result(new("합성", new()), Scope);
        var answer = kind switch { AnswerKind.Pdf => result.Pdf, AnswerKind.Rdf => result.Rdf, _ => result.Integrated };
        var text = QueryPresenter.AnswerText(answer);
        StringAssert.Contains(text, "synthetic.pdf"); StringAssert.Contains(text, "제50조"); StringAssert.Contains(text, "21–23쪽");
        if (kind == AnswerKind.Pdf) Assert.IsFalse(text.Contains("R01", StringComparison.Ordinal));
        else { StringAssert.Contains(text, "approved.ttl"); StringAssert.Contains(text, "ontology.ttl"); }
    }

    [TestMethod]
    public async Task CompletedWithoutObservedModelCalls_IsExplicitlyUnknown()
    {
        var session = new QuerySession((r, s, _) => Task.FromResult(Result(r, s, measured: false)));
        var turn = await session.SubmitAsync("근거 없음", new(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred), Scope);
        StringAssert.Contains(QueryPresenter.Summary(turn), "실제 장치 미확인");
        Assert.IsFalse(QueryPresenter.Summary(turn).Contains("GPU", StringComparison.Ordinal));
    }
}

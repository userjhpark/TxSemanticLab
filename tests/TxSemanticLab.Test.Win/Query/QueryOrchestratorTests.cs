using System.Text.Json;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class QueryOrchestratorTests
{
    [TestMethod]
    public async Task AndNoHits_UsesBoundedKeywordUnion_AndRecordsBroaderMatching()
    {
        using var f = new QueryFixture("제1장 합성\n제1조 (첫 규칙)\n청록 사건이다.\n제4조 (둘째 규칙)\n청록 사건은 별도 검토한다.");
        var index = new TxSemanticLab.App.Base.Search.DocumentSearchIndex(Path.Combine(f.Root, "Data", "Index"));
        await index.RebuildAsync([f.Document]);
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = (p, t) => p.StartsWith("Extract", StringComparison.Ordinal)
            ? Task.FromResult("{\"keywords\":[\"청록\",\"누락\"]}") : normal.GenerateAsync(p, new AppSettings(), t);
        var result = await f.Orchestrator(search: new TxSemanticLab.App.Base.Search.SqliteDocumentSearchService(index, f.Registry))
            .ExecuteAsync(new("청록 누락", new AppSettings()), f.Scope);
        Assert.AreEqual("KeywordUnion", result.PdfSearchStrategy);
        Assert.HasCount(2, result.PdfSearchTerms);
        Assert.IsNotEmpty(result.Pdf.Claims);
        Assert.IsTrue(result.Pdf.Warnings.Any(w => w.StartsWith("KeywordUnionFallback", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task ConcurrentQuestions_SerializeModelCalls_AndRetainIndependentEvidence()
    {
        using var f = new QueryFixture();
        var active = 0; var maximum = 0;
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = async (p, t) =>
        {
            maximum = Math.Max(maximum, Interlocked.Increment(ref active));
            try { await Task.Delay(20, t); return await normal.GenerateAsync(p, new AppSettings(), t); }
            finally { Interlocked.Decrement(ref active); }
        };
        var query = f.Orchestrator();
        var results = await Task.WhenAll(query.ExecuteAsync(f.Request, f.Scope), query.ExecuteAsync(f.Request, f.Scope));
        Assert.AreEqual(1, maximum);
        Assert.IsTrue(results.All(r => r.Pdf.Claims.Count > 0));
        Assert.AreNotSame(results[0].Pdf, results[1].Pdf);
    }

    [TestMethod]
    [DataRow("{\"keywords\":[\"invented\"]}")]
    [DataRow("{\"keywords\":[]}")]
    [DataRow("{\"keywords\":[\"청록\"],\"sparql\":\"DELETE\"}")]
    public async Task DocumentPlan_DoesNotUseInventedModelTerms_WhileApprovedRdfSurvives(string output)
    {
        using var f = new QueryFixture();
        await f.Import("청록 사건은 4일이다.");
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = (p, t) => p.StartsWith("Extract", StringComparison.Ordinal) ? Task.FromResult(output) : normal.GenerateAsync(p, new AppSettings(), t);
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.IsNotEmpty(result.Pdf.Claims);
        Assert.IsFalse(f.Model.Calls.Any(c => c.Prompt.StartsWith("Extract", StringComparison.Ordinal)));
        Assert.IsFalse(result.PdfSearchTerms.Contains("invented"));
        Assert.IsNotEmpty(result.Rdf.Claims);
    }

    [TestMethod]
    public async Task ThreeAnswers_IsolatePromptsAndCitations_OnlyAdoptUsedEvidence_AndPreserveOptions()
    {
        using var f = new QueryFixture();
        await f.Import("RDF 전용 승인 요약. 청록 사건은 4일이다.");
        await f.Import("미승인 비밀 후보", "pending", false);
        var options = new AppSettings(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred, SearchEngine.Lucene);
        var request = new QueryRequest("청록 사건", options);
        var result = await f.Orchestrator().ExecuteAsync(request, f.Scope);
        Assert.AreSame(request, result.Request);
        Assert.AreSame(options, f.Search.LastRequest!.Options);
        Assert.IsTrue(f.Model.Calls.All(c => ReferenceEquals(c.Options, options)));
        var pdfPrompt = f.Model.Calls.Single(c => c.Prompt.Contains("only this Pdf evidence", StringComparison.Ordinal)).Prompt;
        var rdfPrompt = f.Model.Calls.Single(c => c.Prompt.Contains("only this Rdf evidence", StringComparison.Ordinal)).Prompt;
        StringAssert.Contains(pdfPrompt, "\"id\":\"P01\"");
        StringAssert.Contains(rdfPrompt, "\"id\":\"R01\"");
        using var pdfData = JsonDocument.Parse(pdfPrompt[(pdfPrompt.IndexOf('\n') + 1)..]);
        using var rdfData = JsonDocument.Parse(rdfPrompt[(rdfPrompt.IndexOf('\n') + 1)..]);
        var pdfText = string.Join("\n", pdfData.RootElement.GetProperty("evidence").EnumerateArray().SelectMany(e => e.GetProperty("passages").EnumerateArray()).Select(p => p.GetProperty("text").GetString()));
        var rdfText = string.Join("\n", rdfData.RootElement.GetProperty("evidence").EnumerateArray().SelectMany(e => e.GetProperty("passages").EnumerateArray()).Select(p => p.GetProperty("text").GetString()));
        StringAssert.Contains(pdfPrompt, "신청한 경우에만 유급");
        Assert.IsFalse(pdfText.Contains("RDF 전용 승인 요약", StringComparison.Ordinal));
        Assert.IsFalse(rdfText.Contains("신청한 경우에만 유급", StringComparison.Ordinal));
        Assert.IsTrue(f.Model.Calls.All(c => !c.Prompt.Contains("미승인 비밀 후보", StringComparison.Ordinal)));
        Assert.IsTrue(result.Pdf.Evidence.All(e => e.RdfSource is null && e.Id.StartsWith('P')));
        Assert.IsTrue(result.Rdf.Evidence.All(e => e.RdfSource?.RuleId == "approved" && e.Id.StartsWith('R')));
        CollectionAssert.AreEquivalent(result.Pdf.Claims.Concat(result.Rdf.Claims).Select(c => c.EvidenceId).ToArray(),
            result.Integrated.Evidence.Select(e => e.Id).ToArray());
        Assert.AreEqual(EvidenceAgreement.Unverified, result.Agreement);
        Assert.AreEqual(DatasetStatus.Partial, result.RdfDatasetStatus);
        Assert.IsTrue(result.Elapsed >= TimeSpan.Zero);
    }

    [TestMethod]
    [DataRow("청록 사건은 9일이다.")]
    [DataRow("신청한 경우에만 무급이다.")]
    public async Task ClearNumericOrPolarityConflict_IsNotUnified_AndKeepsPdfFirst(string rdfSummary)
    {
        using var f = new QueryFixture();
        await f.Import(rdfSummary);
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual(EvidenceAgreement.Conflict, result.Agreement);
        Assert.AreEqual(EvidenceStatus.Conflict, result.Integrated.Status);
        StringAssert.Contains(result.Integrated.Message, "통합 결론을 보류");
        Assert.AreEqual('P', result.Integrated.Evidence[0].Id[0]);
    }

    [TestMethod]
    public async Task IdenticalFullText_IsExplicitTextMatch_NotSemanticEntailment()
    {
        using var f = new QueryFixture();
        await f.Import(f.Search.Rows[0].Content);
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual(EvidenceAgreement.ExactTextMatch, result.Agreement);
        StringAssert.Contains(result.Integrated.Message, "전체 텍스트가 동일");
        StringAssert.Contains(result.Integrated.Message, "별도 검토");
    }

    [TestMethod]
    public async Task NoRdfMaintainsPdfOnly_AndCleanMissUsesMarkedGeneralConversation()
    {
        using var f = new QueryFixture();
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual(DatasetStatus.NotBuilt, result.RdfDatasetStatus);
        Assert.AreEqual(EvidenceStatus.NotFound, result.Rdf.Status);
        Assert.AreEqual(EvidenceAgreement.NotCompared, result.Agreement);
        StringAssert.Contains(result.Integrated.Message, "PDF만 사용됨");
        Assert.IsFalse(result.Integrated.Evidence.Any(e => e.Id.StartsWith('R')));
        f.Search.Rows = [];
        result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual(EvidenceStatus.Partial, result.Integrated.Status);
        Assert.AreEqual("NoDocumentEvidence", result.Conversation?.Trigger);
        Assert.IsEmpty(result.Integrated.Claims);
    }

    [TestMethod]
    [DataRow("{\"articleNumber\":1,\"sparql\":\"DELETE WHERE {}\"}")]
    [DataRow("{\"articleNumber\":999}")]
    [DataRow("{\"articleNumber\":1,\"articleNumber\":2}")]
    [DataRow("{\"articleNumber\":1.5}")]
    public async Task UnsafeOrUnknownIntent_IsRejected_WhilePdfContinues(string intent)
    {
        using var f = new QueryFixture();
        await f.Import("승인 요약");
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = (p, t) => p.StartsWith("Choose", StringComparison.Ordinal) ? Task.FromResult(intent) : normal.GenerateAsync(p, new AppSettings(), t);
        var rdf = new QueryFixture.RdfStub();
        var result = await f.Orchestrator(rdf).ExecuteAsync(new QueryRequest("제1조와 제2조의 청록 사건",new AppSettings()), f.Scope);
        Assert.IsNull(rdf.LastRequest);
        Assert.AreEqual(EvidenceStatus.Error, result.Rdf.Status);
        Assert.IsNotEmpty(result.Pdf.Claims);
        StringAssert.Contains(result.Integrated.Message, "PDF만 사용됨");
    }

    [TestMethod]
    public async Task NullIntent_UsesOnlyDocumentTemplate_AndRdfFailureDoesNotErasePdf()
    {
        using var f = new QueryFixture();
        await f.Import("승인 요약");
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = (p, t) => p.StartsWith("Choose", StringComparison.Ordinal) ? Task.FromResult("{\"articleNumber\":null}") : normal.GenerateAsync(p, new AppSettings(), t);
        var rdf = new QueryFixture.RdfStub { Error = new IOException("synthetic") };
        var result = await f.Orchestrator(rdf).ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual("rules-by-document-v1", rdf.LastRequest!.TemplateId);
        Assert.AreEqual(f.Scope.DocumentId, rdf.LastRequest.Slots["documentId"]);
        Assert.IsNotEmpty(result.Pdf.Claims);
        Assert.AreEqual(EvidenceStatus.Error, result.Rdf.Status);
        f.Search.Error = new IOException("synthetic");
        result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual(EvidenceStatus.Error, result.Pdf.Status);
        Assert.IsNotEmpty(result.Rdf.Claims);
        StringAssert.Contains(result.Integrated.Message, "RDF만 사용됨");
    }

    [TestMethod]
    public async Task InvalidGeneratedCitationOrParaphrase_IsNeverExposed_AndSiblingAnswerSurvives()
    {
        using var f = new QueryFixture();
        await f.Import("청록 사건은 4일이다.");
        foreach (var output in new[] { QueryFixture.Claims("R01", "청록 사건은 4일이다."), QueryFixture.Claims("P99", "4일"),
            QueryFixture.Claims("P01", "없던 사실 99일"), "{\"claims\":[],\"fileName\":\"invented.pdf\"}" })
        {
            var normal = new QueryFixture.ModelStub();
            f.Model.Respond = (p, t) => p.Contains("only this Pdf evidence", StringComparison.Ordinal) ? Task.FromResult(output) : normal.GenerateAsync(p, new AppSettings(), t);
            var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
            Assert.AreEqual(EvidenceStatus.Error, result.Pdf.Status);
            Assert.IsEmpty(result.Pdf.Claims);
            Assert.IsEmpty(result.Pdf.Evidence);
            Assert.IsNotEmpty(result.Rdf.Claims);
            Assert.IsTrue(result.Integrated.Evidence.All(e => e.Id.StartsWith('R')));
        }
    }

    [TestMethod]
    public async Task RevokedApprovalDuringGeneration_IsRemovedFromAllFinalAnswers()
    {
        using var f = new QueryFixture();
        await f.Import("청록 사건은 4일이다.");
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = async (p, t) =>
        {
            if (p.Contains("only this Rdf evidence", StringComparison.Ordinal))
            {
                var candidate = (await f.Workflow.GetStateAsync(QueryFixture.Dataset, t)).Candidates.Single();
                await f.Workflow.InvalidateAsync(QueryFixture.Dataset, candidate.Draft.RuleId, candidate.Version, "test", "synthetic revocation", t);
            }
            return await normal.GenerateAsync(p, new AppSettings(), t);
        };
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.AreEqual(EvidenceStatus.Error, result.Rdf.Status);
        Assert.IsEmpty(result.Rdf.Evidence);
        Assert.IsTrue(result.Integrated.Evidence.All(e => e.RdfSource is null));
        StringAssert.Contains(result.Integrated.Message, "PDF만 사용됨");
    }

    [TestMethod]
    public async Task SourceChangeDuringGeneration_InvalidatesPdfAndRdf_WithoutReturningOldCitations()
    {
        using var f = new QueryFixture();
        await f.Import("청록 사건은 4일이다.");
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = (p, t) =>
        {
            if (p.Contains("only this Pdf evidence", StringComparison.Ordinal))
                f.Registry.Documents[f.Document.DocumentId] = Search.SearchEngineTests.Snapshot(f.Document.DocumentId, "Rev.2");
            return normal.GenerateAsync(p, new AppSettings(), t);
        };
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.IsEmpty(result.Pdf.Evidence);
        Assert.IsEmpty(result.Rdf.Evidence);
        Assert.IsEmpty(result.Integrated.Evidence);
        Assert.AreEqual(EvidenceStatus.Error, result.Integrated.Status);
    }

    [TestMethod]
    public async Task RetrievalsStartIndependently_AndCancellationPropagates()
    {
        using var f = new QueryFixture();
        await f.Import("승인 요약");
        var intentStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var normal = new QueryFixture.ModelStub();
        f.Search.Before = t => intentStarted.Task.WaitAsync(t);
        f.Model.Respond = (p, t) =>
        {
            if (p.StartsWith("Choose", StringComparison.Ordinal)) intentStarted.TrySetResult();
            return normal.GenerateAsync(p, new AppSettings(), t);
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await f.Orchestrator().ExecuteAsync(new QueryRequest("제1조와 제2조의 청록 사건",new AppSettings()), f.Scope, deadline.Token);
        Assert.IsNotEmpty(result.Pdf.Claims);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => f.Orchestrator().ExecuteAsync(f.Request, f.Scope, canceled.Token));
        var services = ApplicationServices.CreateDefault(Path.Combine(f.Root, "Config", "settings.json"));
        Assert.IsNotNull(services.Queries);
        Assert.IsInstanceOfType<TxSemanticLab.App.Base.Knowledge.ApprovedRdfQueryService>(services.RdfQuery);
    }
}

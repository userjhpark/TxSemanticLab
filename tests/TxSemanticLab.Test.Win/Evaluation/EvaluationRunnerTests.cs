using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using TxSemanticLab.Test.Win.Query;

namespace TxSemanticLab.Test.Win.Evaluation;

[TestClass]
public sealed class EvaluationRunnerTests
{
    [TestMethod]
    public async Task LocalRun_CheckpointsAllQuestions_AndNeverApprovesPendingFacts()
    {
        using var f = new Fixture(); await f.Prepare();
        var report = await f.Run();
        Assert.HasCount(15, report.Observations); Assert.HasCount(3, report.Summaries);
        Assert.IsTrue(report.Observations.All(o => o.Execution is not null));
        Assert.IsTrue(report.Summaries.All(s => s.ConfirmedFactAccuracy.Value is null));
        Assert.IsGreaterThan(0d, report.Summaries.Single(s => s.Kind == AnswerKind.Pdf).CitationIntegrity.Value!.Value);
        Assert.IsTrue(File.Exists(Path.Combine(f.Output, "summary.csv")));
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(f.Output, "results.json")));
        Assert.AreEqual(f.Document.FileSha256, json.RootElement.GetProperty("FileSha256").GetString());
        Assert.AreEqual(report.CorpusFingerprint, json.RootElement.GetProperty("CorpusFingerprint").GetString());
        Assert.IsTrue((await f.Workflow.GetStateAsync("pending")).Candidates.All(c => c.Status == RuleReviewStatus.Pending));
        var refreshed = await EvaluationReportStore.RefreshSummaryAsync(Path.Combine(f.Output, "results.json"), Path.Combine(f.Output, "results-refreshed.json"));
        Assert.HasCount(3, refreshed);
        using var refreshedJson = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(f.Output, "results-refreshed.json")));
        Assert.AreEqual(report.SuiteSha256, refreshedJson.RootElement.GetProperty("SuiteSha256").GetString());
        Assert.IsTrue(JsonElement.DeepEquals(json.RootElement.GetProperty("Observations"), refreshedJson.RootElement.GetProperty("Observations")));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => EvaluationReportStore.RefreshSummaryAsync(Path.Combine(f.Output, "results.json"), Path.Combine(f.Output, "results.json")));
        await Assert.ThrowsExactlyAsync<IOException>(() => f.Run());
    }
    [TestMethod]
    public async Task CancelledRun_PreservesCompletedCheckpoint_WithoutInventingMissingRows()
    {
        using var f = new Fixture(); await f.Prepare(); using var cts = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => f.Run(_ => cts.Cancel(), cts.Token));
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(f.Output, "results.json")));
        Assert.AreEqual(1, saved.RootElement.GetProperty("Observations").GetArrayLength());
    }
    [TestMethod]
    public async Task ChangedDocumentStopsComparison_AndRetainsPriorObservation()
    {
        using var f = new Fixture(); await f.Prepare();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => f.Run(_ =>
            f.Registry.RegisterAsync(new("doc", "Rev.2", f.Input, 1)).GetAwaiter().GetResult()));
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(f.Output, "results.json")));
        Assert.AreEqual(1, saved.RootElement.GetProperty("Observations").GetArrayLength());
    }
    [TestMethod]
    public async Task WrongPdfHashOrNonDataDestination_IsRejectedBeforeOutput()
    {
        using var f = new Fixture(); await f.Prepare();
        var suite = JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(f.Suite))!;
        await File.WriteAllTextAsync(f.Suite, JsonSerializer.Serialize(suite with { FileSha256 = new string('0', 64) }));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => f.Run());
        Assert.IsFalse(Directory.Exists(f.Output));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => f.Runner.RunAsync(f.Suite, Path.Combine(f.Root, "outside"), new("pending", "doc"), f.Configs));
    }
    [TestMethod]
    public async Task QueryTimeoutIsRecordedAndDoesNotEraseOrSkipRemainingCases()
    {
        using var f = new Fixture(); await f.Prepare();
        f.Model.Respond = (_, _) => Task.FromException<string>(new OperationCanceledException("synthetic internal timeout"));
        var report = await f.Run();
        Assert.HasCount(15, report.Observations);
        Assert.IsTrue(report.Observations.All(o => o.ErrorCode == "QueryTimeout" && o.Execution is null));
        Assert.IsTrue(report.Summaries.All(s => s.Errors == 15 && s.CitationIntegrity.Value is null));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        internal string Input => Path.Combine(Root, "synthetic.pdf");
        internal string Suite => Path.Combine(Root, "Data", "suite.json");
        internal string Output => Path.Combine(Root, "Data", "Results");
        internal FileDocumentRegistry Registry = null!;
        internal DocumentSnapshot Document = null!;
        internal RdfApprovalWorkflow Workflow = null!;
        internal LocalEvaluationRunner Runner = null!;
        internal readonly QueryFixture.ModelStub Model = new();
        internal EvaluationConfiguration[] Configs = [new("synthetic-stub", new AppSettings())];
        internal async Task Prepare()
        {
            Directory.CreateDirectory(Root); await File.WriteAllTextAsync(Input, "%PDF-synthetic hash fixture; not a native render test");
            Registry = new(Path.Combine(Root, "Data", "Documents"), new Extractor(), new ProvisionChunker());
            Document = (await Registry.RegisterAsync(new("doc", "Rev.1", Input, 1))).Snapshot;
            var indexes = new DocumentSearchIndex(Path.Combine(Root, "Data", "Index")); await indexes.RebuildAsync([Document]);
            Workflow = new(Path.Combine(Root, "Data", "Workflow"), Registry);
            var pendingPath = Path.Combine(Root, "Data", "pending.json");
            await File.WriteAllTextAsync(pendingPath, JsonSerializer.Serialize(new CandidateJson(1,
                [Knowledge.RdfWorkflowTests.Draft(Document, "pending", 1, "Pending synthetic reference")])));
            await Workflow.ImportCandidatesAsync("pending", pendingPath, "synthetic", "Test only");
            var search = new SqliteDocumentSearchService(indexes, Registry);
            var queries = new QueryOrchestrator(search, new ApprovedRdfQueryService(Workflow), Model, Registry, Workflow);
            Runner = new(queries, search, new(Registry, Registry, Workflow), Registry, indexes, Workflow);
            var suite = new EvaluationSuite(1, Document.FileSha256, "Synthetic test only", "Independent synthetic fixture", Enumerable.Range(1, 15).Select(i =>
                new EvaluationCase($"Q{i:00}", "청록 사건 휴가", "청록", [1], true, ExpectedReviewStatus.PendingHumanReview, "", "Pending", [], "청록 사건 휴가", [1])).ToArray());
            await File.WriteAllTextAsync(Suite, JsonSerializer.Serialize(suite));
        }
        internal Task<EvaluationReport> Run(Action<string>? progress = null, CancellationToken token = default) => Runner.RunAsync(Suite, Output, new("pending", "doc"), Configs, progress: progress, token: token);
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    private sealed class Extractor : IPdfTextExtractor
    {
        public string Version => "stage11-synthetic-fixture";
        public IReadOnlyList<PdfPageText> Extract(Stream pdf, CancellationToken token = default) =>
            [new(1, "제1장 합성\n제1조 (합성 휴가)\n청록 사건 휴가 5일을 부여한다.")];
    }
}

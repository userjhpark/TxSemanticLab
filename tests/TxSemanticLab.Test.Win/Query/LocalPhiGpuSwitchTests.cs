using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass, TestCategory("LocalLlm"), DoNotParallelize]
public sealed class LocalPhiGpuSwitchTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [TestMethod, TestCategory("LocalPhiGpuSwitch")]
    public async Task EvaluateModelProcessBoundary()
    {
        var root = Required("TXSEMANTICLAB_PERFORMANCE_ROOT");
        var output = Required("TXSEMANTICLAB_SWITCH_OUTPUT");
        var mode = Required("TXSEMANTICLAB_SWITCH_MODE");
        var order = Required("TXSEMANTICLAB_SWITCH_ORDER").Split(',');
        var input = Path.Combine(root, "Data/verification/rdf-subject-context/20261115");
        var data = Path.Combine(input, "local-inputs/article58-conditions-review-20261114/Data");
        var suitePath = Path.Combine(root, "Data/Evaluation/current/q01-q15.json");
        var suite = JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(suitePath), Json)!;
        using var app = ApplicationServices.CreateDefault(Path.Combine(output, "settings.json"),
            Path.Combine(data, "Documents"), Path.Combine(data, "Index/PdfSearch"), Path.Combine(data, "RDF"),
            Path.Combine(root, "Models"), Path.Combine(input, "read-group.json"));
        var queries = app.Queries!;
        var scope = new QueryScope("employment-approved-45-50-58", "stage11-local-document");
        var fingerprint = await queries.ApprovedReadScope.FingerprintAsync(scope);
        var document = await app.Documents!.LoadCurrentAsync(scope.DocumentId);
        var index = await app.SearchIndexes!.GetInfoAsync();
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "inputs.json"), JsonSerializer.Serialize(new
        {
            Pid = Environment.ProcessId, Mode = mode, Document = document!.FileSha256, document.SnapshotId,
            Approval = fingerprint, Index = index.GenerationId, index.CorpusFingerprint,
            Suite = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(suitePath)))
        }, Json));
        Mark("ready");
        if (mode is "switch" or "qwen-only" or "switch-full")
        {
            foreach (var id in new[] { "Q01", "Q14", "Q15" })
            {
                Mark("qwen-start", id);
                var warmup = await queries.ExecuteAsync(new(suite.Cases.Single(c => c.Id == id).Question, Options(LlmModel.Qwen3)), scope);
                Check(warmup, LlmModel.Qwen3);
                Mark("qwen-end", id);
            }
            if (mode == "qwen-only")
            {
                Mark("dispose-start");
                app.Dispose();
                Mark("dispose-end");
                return;
            }
            // Sample the retained Qwen allocation before the automatic backend transition.
            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        if (mode is "switch-full" or "fresh-full")
        {
            var runner = new LocalEvaluationRunner(queries, app.DocumentSearch!, app.Explorer!,
                app.Documents!, app.SearchIndexes!, app.RdfWorkflow!);
            Mark("phi-suite-start");
            var report = await runner.RunAsync(suitePath, Path.Combine(output, "evaluation"), scope,
                [new("Phi4Mini-GpuPreferred-SQLite", Options(LlmModel.Phi4Mini))],
                progress: message => Mark("phi-suite-progress", message));
            Assert.HasCount(15, report.Observations);
            foreach (var row in report.Observations)
            {
                Assert.IsNull(row.ErrorCode);
                Assert.IsEmpty(row.SourceValidationFailures);
                Assert.IsNotNull(row.Execution);
                Check(row.Execution, LlmModel.Phi4Mini);
            }
            Mark("phi-suite-end");
        }
        else
        {
            var rows = new List<object>();
            foreach (var id in order)
            {
                var @case = suite.Cases.Single(c => c.Id == id);
                var started = DateTimeOffset.UtcNow;
                Mark("phi-start", id);
                var watch = Stopwatch.StartNew();
                var execution = await queries.ExecuteAsync(new(@case.Question, Options(LlmModel.Phi4Mini)), scope);
                watch.Stop();
                var ended = DateTimeOffset.UtcNow;
                Mark("phi-end", id);
                Check(execution, LlmModel.Phi4Mini);
                var verified = new HashSet<string>();
                foreach (var evidence in execution.Integrated.Claims.Select(c => c.EvidenceId).Distinct())
                {
                    await app.Explorer!.InspectAsync(execution, evidence);
                    verified.Add(evidence);
                }
                var scores = new[] { execution.Pdf, execution.Rdf, execution.Integrated }
                    .Select(answer => EvaluationScoring.Measure(@case, answer, verified)).ToArray();
                rows.Add(new { CaseId = id, StartedAt = started, EndedAt = ended,
                    EndToEndMilliseconds = watch.Elapsed.TotalMilliseconds, Execution = execution, Answers = scores });
                await File.WriteAllTextAsync(Path.Combine(output, "observations.json"), JsonSerializer.Serialize(rows, Json));
            }
        }
        Assert.AreEqual(fingerprint, await queries.ApprovedReadScope.FingerprintAsync(scope));
        Mark("dispose-start");
        app.Dispose();
        Mark("dispose-end");

        void Mark(string stage, string? id = null) =>
            File.AppendAllText(Path.Combine(output, "events.jsonl"), JsonSerializer.Serialize(new
            {
                Stage = stage, Case = id, At = DateTimeOffset.UtcNow, Pid = Environment.ProcessId
            }) + Environment.NewLine);
    }

    private static AppSettings Options(LlmModel model) => new(model, DevicePolicy.GpuPreferred, SearchEngine.SQLite);
    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException("Explicit " + name + " required.");

    private static void Check(QueryExecution execution, LlmModel model)
    {
        Assert.HasCount(2, execution.GenerationSteps);
        Assert.IsTrue(execution.GenerationSteps.All(s => s.Execution is
            { Device: LlmExecutionDevice.Cuda, ExecutionProvider: "CUDAExecutionProvider", CpuFallback: false } actual
            && actual.Model == model));
        Assert.IsNull(execution.Conversation);
        Assert.IsFalse(execution.Integrated.Status is EvidenceStatus.Error or EvidenceStatus.Conflict);
        Assert.IsFalse(execution.Rdf.Evidence.Any(e => e.RdfSource?.RuleId is "a58-p3-split" or "a58-p4-business-exception"));
    }
}

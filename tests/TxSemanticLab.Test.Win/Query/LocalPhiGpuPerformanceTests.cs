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
public sealed class LocalPhiGpuPerformanceTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [TestMethod, TestCategory("LocalPhiGpuPerformance")]
    public async Task MeasurePhiGpuAndProfileWithoutChangingEvaluationInputs()
    {
        var root = Required("TXSEMANTICLAB_PERFORMANCE_ROOT");
        var output = Required("TXSEMANTICLAB_PHI_GPU_OUTPUT");
        var mode = Required("TXSEMANTICLAB_PHI_GPU_MODE");
        var input = Path.Combine(root, "Data/verification/rdf-subject-context/20261115");
        var workspace = Path.Combine(input, "local-inputs/article58-conditions-review-20261114");
        var suiteFile = Path.Combine(root, "Data/Evaluation/current/q01-q15.json");
        using var app = ApplicationServices.CreateDefault(Path.Combine(output, "settings.json"),
            Path.Combine(workspace, "Data/Documents"), Path.Combine(workspace, "Data/Index/PdfSearch"),
            Path.Combine(workspace, "Data/RDF"), Path.Combine(root, "Models"), Path.Combine(input, "read-group.json"));
        var scope = new QueryScope("employment-approved-45-50-58", "stage11-local-document");
        Directory.CreateDirectory(output);
        if (mode is "full" or "threads-full")
        {
            using var tunedBackend = mode == "threads-full"
                ? new GenAiLlmBackend(retainGpuModel: true, retainCpuModel: true)
                : null;
            var queries = tunedBackend is null ? app.Queries! : new QueryOrchestrator(app.DocumentSearch!,
                app.RdfQuery!, new LocalLlmService(new LocalModelCatalog(Path.Combine(root, "Models")), tunedBackend,
                    new LlmGenerationOptions(384, 4096, cpuThreads: 8)), app.Documents!, app.RdfWorkflow!, app.Queries!.ApprovedReadScope);
            var runner = new LocalEvaluationRunner(queries, app.DocumentSearch!, app.Explorer!,
                app.Documents!, app.SearchIndexes!, app.RdfWorkflow!);
            var report = await runner.RunAsync(suiteFile, Path.Combine(output, "evaluation"), scope,
                [new("Phi4Mini-GpuPreferred-SQLite", new AppSettings(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred, SearchEngine.SQLite))],
                progress: WriteProgress);
            Assert.HasCount(15, report.Observations);
            foreach (var row in report.Observations)
            {
                Assert.IsNull(row.ErrorCode);
                Assert.IsEmpty(row.SourceValidationFailures);
                Assert.IsNotNull(row.Execution);
                AssertCuda(row.Execution);
            }
            return;
        }

        var suite = JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(suiteFile), Json)!;
        var variants = mode switch
        {
            "probe" => new[] { ("baseline", 4, DevicePolicy.GpuPreferred),
                ("threads8", 8, DevicePolicy.GpuPreferred) },
            "switch" => new[] { ("after-qwen-switch", 4, DevicePolicy.GpuPreferred) },
            "profile" => new[] { ("cuda-profile", 4, DevicePolicy.GpuPreferred), ("cpu-profile", 4, DevicePolicy.Cpu) },
            _ => throw new ArgumentException("Expected probe, profile, switch, full or threads-full.")
        };
        var ids = mode == "profile" ? new[] { "Q13" } : new[] { "Q09", "Q13", "Q15" };
        var retainedRows = new List<object>();
        foreach (var (label, threads, policy) in variants)
        {
            var profile = mode == "profile" ? Path.Combine(output, label) : null;
            using var backend = new GenAiLlmBackend(profilingDirectory: profile, retainGpuModel: true,
                retainCpuModel: true);
            var llm = new LocalLlmService(new LocalModelCatalog(Path.Combine(root, "Models")), backend,
                new LlmGenerationOptions(384, 4096, threads));
            var queries = new QueryOrchestrator(app.DocumentSearch!, app.RdfQuery!, llm, app.Documents!,
                app.RdfWorkflow!, app.Queries!.ApprovedReadScope);
            if (mode == "switch")
            {
                foreach (var warmup in suite.Cases.Where(c => c.Id is "Q01" or "Q14" or "Q15"))
                {
                    WriteProgress("qwen-before-switch/" + warmup.Id + " start");
                    var prior = await queries.ExecuteAsync(new(warmup.Question,
                        new AppSettings(LlmModel.Qwen3, DevicePolicy.GpuPreferred, SearchEngine.SQLite)), scope);
                    AssertCuda(prior);
                    WriteProgress("qwen-before-switch/" + warmup.Id + " saved");
                }
            }
            foreach (var c in suite.Cases.Where(c => ids.Contains(c.Id)))
            {
                WriteProgress(label + "/" + c.Id + " start");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var execution = await queries.ExecuteAsync(new(c.Question,
                    new AppSettings(LlmModel.Phi4Mini, policy, SearchEngine.SQLite)), scope);
                watch.Stop();
                retainedRows.Add(new { Variant = label, CaseId = c.Id, StartedAt = DateTimeOffset.UtcNow - watch.Elapsed,
                    EndedAt = DateTimeOffset.UtcNow, WallSeconds = watch.Elapsed.TotalSeconds, Execution = execution });
                await File.WriteAllTextAsync(Path.Combine(output, mode + ".json"), JsonSerializer.Serialize(retainedRows, Json));
                WriteProgress(label + "/" + c.Id + " saved");
            }
        }

        void WriteProgress(string message) => File.AppendAllText(Path.Combine(output, "progress.log"),
            DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine);
    }

    private static void AssertCuda(QueryExecution execution)
    {
        Assert.HasCount(2, execution.GenerationSteps);
        Assert.IsTrue(execution.GenerationSteps.All(s => s.Execution is
            { Device: LlmExecutionDevice.Cuda, ExecutionProvider: "CUDAExecutionProvider", CpuFallback: false }));
        Assert.IsNull(execution.Conversation);
        Assert.IsFalse(execution.Rdf.Evidence.Any(e =>
            e.RdfSource?.RuleId is "a58-p3-split" or "a58-p4-business-exception"));
    }

    private static string Required(string key) =>
        Environment.GetEnvironmentVariable(key) ?? throw new InvalidOperationException("Explicit " + key + " required.");
}


using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Win;

internal static class GpuSwitchVerification
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    internal static int Run(string[] args)
    {
        try { RunAsync(args).GetAwaiter().GetResult(); return 0; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine("GPU switch verification failed: " + ex.GetType().Name);
            return 1;
        }
    }

    private static async Task RunAsync(string[] args)
    {
        string Required(string name)
        {
            var index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Missing verification argument: " + name);
            return args[index + 1];
        }

        var workspace = Path.GetFullPath(Required("--workspace"));
        var output = Path.GetFullPath(Required("--output"));
        if (workspace.StartsWith(@"\\", StringComparison.Ordinal) || output.StartsWith(@"\\", StringComparison.Ordinal)
            || !output.Split(Path.DirectorySeparatorChar).Contains("Data", StringComparer.OrdinalIgnoreCase)
            || Directory.Exists(output))
            throw new ArgumentException("Use a local workspace and a new output directory under Data.");

        var suitePath = Required("--suite");
        var suite = JsonSerializer.Deserialize<EvaluationSuite>(File.ReadAllText(suitePath), Json)!;
        EvaluationScoring.Validate(suite);
        var scope = new QueryScope(Required("--dataset-id"), Required("--document-id"));
        var events = new List<GpuWorkerEvent>();
        Directory.CreateDirectory(output);
        using var backend = new ProcessLlmBackend(e =>
        {
            events.Add(e);
            Mark("worker-" + e.Stage, pid: e.Pid, model: e.Model, at: e.At);
        });
        using var app = ApplicationServices.CreateDefault(Path.Combine(output, "settings.json"),
            Path.Combine(workspace, "Data", "Documents"), Path.Combine(workspace, "Data", "Index", "PdfSearch"),
            Path.Combine(workspace, "Data", "RDF"), Required("--model-root"), Required("--approved-read-group"), backend, retainVerifiedModels: true);
        if (args.Contains("--window", StringComparer.Ordinal))
        {
            var snapshotAtStart = app.Documents!.LoadCurrentAsync(scope.DocumentId).GetAwaiter().GetResult();
            if (!string.Equals(snapshotAtStart?.FileSha256, suite.FileSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Evaluation PDF hash differs from the reviewed source.");
            GpuSwitchWindowVerification.Run(app, scope, suite, output, events, args.Contains("--fallback-only", StringComparer.Ordinal),
                args.Contains("--phi-first", StringComparer.Ordinal), args.Contains("--phi-after-qwen", StringComparer.Ordinal),
                args.Contains("--q14-details", StringComparer.Ordinal));
            return;
        }

        if (args.Contains("--cuda-regression", StringComparer.Ordinal))
        {
            await CudaRegressionAsync(app, scope, suite, suitePath, output, events,
                args.Contains("--force-cuda-failure", StringComparer.Ordinal)).ConfigureAwait(false);
            return;
        }

        var snapshot = await app.Documents!.LoadCurrentAsync(scope.DocumentId);
        if (!string.Equals(snapshot?.FileSha256, suite.FileSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Evaluation PDF hash differs from the reviewed source.");

        var queries = app.Queries!;
        var approval = await queries.ApprovedReadScope.FingerprintAsync(scope);
        Mark("ready");
        foreach (var id in new[] { "Q01", "Q14", "Q15" })
        {
            Mark("qwen-start", id);
            var run = await queries.ExecuteAsync(new(suite.Cases.Single(c => c.Id == id).Question, Options(LlmModel.Qwen3)), scope);
            Mark("qwen-end", id);
            Check(run, LlmModel.Qwen3);
        }
        // Match the sampling pause of the same-process baseline.
        await Task.Delay(TimeSpan.FromSeconds(2));
        Mark("phi-suite-start");
        var runner = new LocalEvaluationRunner(queries, app.DocumentSearch!, app.Explorer!, app.Documents!,
            app.SearchIndexes!, app.RdfWorkflow!);
        var report = await runner.RunAsync(suitePath, Path.Combine(output, "evaluation"), scope,
            [new("Phi4Mini-GpuPreferred-SQLite", Options(LlmModel.Phi4Mini))],
            progress: message => Mark("phi-suite-progress", message));
        Mark("phi-suite-end");

        if (report.Observations.Length != 15 || report.ApprovalGeneration != approval)
            throw new InvalidOperationException("The full suite must use the same approved read group.");
        foreach (var row in report.Observations)
        {
            if (row.ErrorCode is not null || row.SourceValidationFailures.Count != 0 || row.Execution is null)
                throw new InvalidOperationException("A question or source verification failed.");
            Check(row.Execution, LlmModel.Phi4Mini);
        }
        app.Dispose();
        if (events.Count != 4 || (events[0].Stage, events[0].Model) != ("started", LlmModel.Qwen3) ||
            (events[1].Stage, events[1].Model) != ("exited", LlmModel.Qwen3) ||
            (events[2].Stage, events[2].Model) != ("started", LlmModel.Phi4Mini) ||
            (events[3].Stage, events[3].Model) != ("exited", LlmModel.Phi4Mini) ||
            events[0].Pid != events[1].Pid || events[2].Pid != events[3].Pid || events[0].Pid == events[2].Pid ||
            events.Any(e => e.Pid == Environment.ProcessId))
            throw new InvalidOperationException("The expected two GPU process lifetimes were not observed.");
        Mark("verified");

        void Mark(string stage, string? detail = null, int? pid = null, LlmModel? model = null, DateTimeOffset? at = null) =>
            File.AppendAllText(Path.Combine(output, "events.jsonl"), JsonSerializer.Serialize(new
            {
                Stage = stage, Detail = detail, At = at ?? DateTimeOffset.UtcNow,
                HostPid = Environment.ProcessId, WorkerPid = pid, Model = model
            }, Json) + Environment.NewLine);
    }

    private static async Task CudaRegressionAsync(ApplicationServices app, QueryScope scope, EvaluationSuite suite,
        string suitePath, string output, List<GpuWorkerEvent> events, bool forceFailure)
    {
        var visibility = Environment.GetEnvironmentVariable("CUDA_VISIBLE_DEVICES");
        var queries = app.Queries!;
        var runner = new LocalEvaluationRunner(queries, app.DocumentSearch!, app.Explorer!, app.Documents!, app.SearchIndexes!, app.RdfWorkflow!);
        var recovery = new List<object>();
        try
        {
            foreach (var model in Enum.GetValues<LlmModel>())
            {
                var start = events.Count;
                if (forceFailure) Environment.SetEnvironmentVariable("CUDA_VISIBLE_DEVICES", "-1");
                var report = await runner.RunAsync(suitePath, Path.Combine(output, model.ToString()), scope,
                    [new($"{model}-GpuPreferred-SQLite", Options(model))]).ConfigureAwait(false);
                if (report.Observations.Length != 15) throw new InvalidOperationException("Incomplete evaluation suite.");
                foreach (var row in report.Observations)
                {
                    if (row.ErrorCode is not null || row.SourceValidationFailures.Count != 0 || row.Execution is null)
                        throw new InvalidOperationException("A question or source verification failed.");
                    Check(row.Execution, model, forceFailure);
                }
                var starts = events.Skip(start).Count(e => e.Stage == "started" && e.Model == model);
                if (starts != (forceFailure ? 15 : 1))
                    throw new InvalidOperationException("Unexpected number of CUDA process starts.");
                if (!forceFailure) continue;
                Environment.SetEnvironmentVariable("CUDA_VISIBLE_DEVICES", visibility);
                var c = suite.Cases[0];
                var probe = await queries.ExecuteAsync(new(c.Question, Options(model)), scope).ConfigureAwait(false);
                Check(probe, model);
                foreach (var id in probe.Integrated.Claims.Select(c => c.EvidenceId).Distinct())
                    await app.Explorer!.InspectAsync(probe, id).ConfigureAwait(false);
                recovery.Add(new { Model = model, CaseId = c.Id, probe.Elapsed, probe.GenerationSteps, WorkerPid = events.Last(e => e.Stage == "started").Pid });
                await File.WriteAllTextAsync(Path.Combine(output, "recovery.json"), JsonSerializer.Serialize(recovery, Json)).ConfigureAwait(false);
            }
        }
        finally { Environment.SetEnvironmentVariable("CUDA_VISIBLE_DEVICES", visibility); }
    }

    private static AppSettings Options(LlmModel model) => new(model, DevicePolicy.GpuPreferred, SearchEngine.SQLite);

    private static void Check(QueryExecution run, LlmModel model, bool fallback = false)
    {
        if (run.GenerationSteps.Count != 2 || run.GenerationSteps.Any(s =>
            s.Execution is not { } e || e.Model != model || e.CpuFallback != fallback ||
            e.Device != (fallback ? LlmExecutionDevice.Cpu : LlmExecutionDevice.Cuda) ||
            e.ExecutionProvider != (fallback ? "CPUExecutionProvider" : "CUDAExecutionProvider") ||
            (fallback && e.FallbackReason != "GpuAttemptFailed:InitializationFailed")) || run.Conversation is not null ||
            run.Integrated.Status is EvidenceStatus.Error or EvidenceStatus.Conflict ||
            run.Rdf.Evidence.Any(e => e.RdfSource?.RuleId is "a58-p3-split" or "a58-p4-business-exception"))
            throw new InvalidOperationException("CUDA, source isolation or approved rule verification failed.");
        if (fallback && run.GenerationSteps[1].Execution?.BackendTiming?.ModelReused != true)
            throw new InvalidOperationException("The second CPU call did not reuse the model.");
    }
}

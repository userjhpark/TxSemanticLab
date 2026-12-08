using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass, TestCategory("LocalLlm"), TestCategory("GpuLatencyProbe"), DoNotParallelize]
public sealed class GpuLatencyProbeTests
{
    // Diagnostic ablation, not a gold-driven answer path. Inputs remain local and fixed per case.
    [TestMethod]
    public async Task FixedContexts_RecordGpuPhaseTimesAndGuidanceVariants()
    {
        var reportPath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_LATENCY_REPORT");
        var output = Environment.GetEnvironmentVariable("TXSEMANTICLAB_LATENCY_OUTPUT");
        var models = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(reportPath) || string.IsNullOrWhiteSpace(output) || string.IsNullOrWhiteSpace(models))
            Assert.Inconclusive("Opt-in local latency experiment required.");
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath));
        var suite = report.RootElement.GetProperty("Suite").Deserialize<EvaluationSuite>(json)!;
        var directory = Path.Combine(Path.GetFullPath(output), "latency-" + Guid.NewGuid().ToString("N"));
        Assert.IsFalse(directory.StartsWith(@"\\", StringComparison.Ordinal));
        Directory.CreateDirectory(directory);
        using var fixture = new QueryFixture();
        var validator = new EvidenceValidator(fixture.Registry, fixture.Workflow);
        var builder = new RagContextBuilder();
        var rows = new List<object>();
        var modes = new[] { "Unconstrained", "Schema", "SchemaFastForward" };
        for (var round = 0; round < 2; round++)
        foreach (var id in new[] { "Q01", "Q09", "Q12" })
        {
            var c = suite.Cases.Single(c => c.Id == id);
            var recorded = report.RootElement.GetProperty("Observations").EnumerateArray().Single(o => o.GetProperty("CaseId").GetString() == id && o.GetProperty("ConfigurationId").GetString() == "Qwen3-GpuPreferred-SQLite");
            var evidence = recorded.GetProperty("Execution").GetProperty("Pdf").GetProperty("Evidence").EnumerateArray().Select(e =>
                new VerifiedEvidence(new Evidence(e.GetProperty("Id").GetString()!,e.GetProperty("Content").GetString()!,e.GetProperty("Source").Deserialize<SourceReference>()!),
                    report.RootElement.GetProperty("SnapshotId").GetString()!, report.RootElement.GetProperty("FileSha256").GetString()!,null)).ToArray();
            var context = builder.Build(AnswerKind.Pdf,evidence,c.Question);
            var request = new QueryRequest(c.Question,new AppSettings(LlmModel.Qwen3,DevicePolicy.GpuPreferred));
            var prompt = builder.CreatePrompt(request,context);
            var schema = builder.CreateSelectionSchema(context);
            foreach (var mode in modes.Skip(round).Concat(modes.Take(round)))
            {
                var service = new LocalLlmService(new LocalModelCatalog(models),new GenAiLlmBackend(guidanceFastForward:mode=="SchemaFastForward"),new(384,4096));
                LlmGenerationResult? result = null; string? error = null; string? validation = null;
                try
                {
                    result = mode=="Unconstrained" ? await service.GenerateDetailedAsync(prompt,request.Options) : await service.GenerateJsonAsync(prompt,request.Options,schema);
                    Assert.IsFalse(result.CpuFallback,result.FallbackReason);
                    Assert.AreEqual(LlmExecutionDevice.Cuda,result.Device);
                    try { validator.ValidateClaims(result.Text,context); }
                    catch(QueryValidationException ex) { validation=ex.Code; }
                }
                catch(LlmException ex) { error=ex.Code+":"+ex.InnerException?.InnerException?.Message; }
                rows.Add(new { Round=round+1,CaseId=id,Mode=mode,Result=result,Error=error,ValidationError=validation });
                await File.WriteAllTextAsync(Path.Combine(directory,"observations.json"),JsonSerializer.Serialize(rows,json));
            }
        }
        await File.WriteAllTextAsync(Path.Combine(output,"latest-latency-probe.json"),JsonSerializer.Serialize(new { Directory=directory },json));
    }
}

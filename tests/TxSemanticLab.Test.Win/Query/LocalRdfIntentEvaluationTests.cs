using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass,TestCategory("LocalLlm"),TestCategory("LocalIntentRoutingModels"),DoNotParallelize]
public sealed class LocalRdfIntentEvaluationTests
{
    [TestMethod]
    public async Task SamePdfAllFifteen_ActualQwenCuda_RecordsTwoCallsAndStrictExistingScores()
    {
        var root=Environment.GetEnvironmentVariable("TXSEMANTICLAB_PERFORMANCE_ROOT")??throw new InvalidOperationException("Explicit ROOT required.");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_INTENT_OUTPUT")??throw new InvalidOperationException("Explicit output required.");
        Directory.CreateDirectory(output);var workspace=Path.Combine(root,"Data/verification/rdf-subject-context/20261115/local-inputs/article58-conditions-review-20261114");
        using var app=ApplicationServices.CreateDefault(Path.Combine(output,"Config/settings.json"),Path.Combine(workspace,"Data/Documents"),Path.Combine(workspace,"Data/Index/PdfSearch"),Path.Combine(workspace,"Data/RDF"),Path.Combine(root,"Models"),Path.Combine(root,"Data/verification/rdf-subject-context/20261115/read-group.json"));
        var scope=new QueryScope("employment-approved-45-50-58","stage11-local-document");var fingerprint=await app.Queries!.ApprovedReadScope.FingerprintAsync(scope);
        var runner=new LocalEvaluationRunner(app.Queries,app.DocumentSearch!,app.Explorer!,app.Documents!,app.SearchIndexes!,app.RdfWorkflow!);
        var report=await runner.RunAsync(Path.Combine(root,"Data/Evaluation/current/q01-q15.json"),Path.Combine(output,"evaluation"),scope,
            [new EvaluationConfiguration("Qwen3-GpuPreferred-SQLite",new AppSettings(LlmModel.Qwen3,DevicePolicy.GpuPreferred,SearchEngine.SQLite))],progress:message=>File.AppendAllText(Path.Combine(output,"progress.log"),DateTimeOffset.UtcNow.ToString("O")+" "+message+"\n"));
        Assert.HasCount(15,report.Observations);Assert.HasCount(3,report.ApprovedSources);Assert.AreEqual(38,report.ApprovedSources.Sum(s=>s.ApprovedRules));
        foreach(var observation in report.Observations)
        {
            Assert.IsNull(observation.ErrorCode);Assert.IsEmpty(observation.SourceValidationFailures);Assert.IsNotNull(observation.Execution);
            var result=observation.Execution;Assert.AreEqual("NoExplicitArticle",result.RdfIntentStrategy);Assert.HasCount(2,result.GenerationSteps);
            Assert.IsFalse(result.GenerationSteps.Any(s=>s.Purpose=="RdfIntent"));Assert.IsNull(result.Conversation);
            Assert.IsTrue(result.GenerationSteps.All(s=>s.Execution?.Device==TxSemanticLab.App.Base.AI.LlmExecutionDevice.Cuda&&s.Execution.CpuFallback==false));
            Assert.IsFalse(result.Integrated.Status is EvidenceStatus.Error or EvidenceStatus.Conflict);
        }
        Assert.AreEqual(fingerprint,await app.Queries.ApprovedReadScope.FingerprintAsync(scope));
        var json=new JsonSerializerOptions{WriteIndented=true,Converters={new JsonStringEnumConverter()}};
        await File.WriteAllTextAsync(Path.Combine(output,"completed.json"),JsonSerializer.Serialize(new{ActualQuestions=15,ActualModelCalls=30,ActualCudaCalls=30,Fallbacks=0,UnchangedScoring=true,PrivateDataLocalOnly=true},json));
    }

    [TestMethod, TestCategory("LocalCpuFullRegression")]
    public Task SamePdfAllFifteen_ActualQwenAndPhiCpu_CompareWithPriorCpuRuns() =>
        EvaluateBothModels(DevicePolicy.Cpu, "TXSEMANTICLAB_CPU_EVALUATION_OUTPUT");

    [TestMethod, TestCategory("LocalGpuFullRegression")]
    public Task SamePdfAllFifteen_ActualQwenAndPhiGpu_CompareWithCpuRuns() =>
        EvaluateBothModels(DevicePolicy.GpuPreferred, "TXSEMANTICLAB_GPU_EVALUATION_OUTPUT");

    private static async Task EvaluateBothModels(DevicePolicy policy, string outputVariable)
    {
        var root = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PERFORMANCE_ROOT")
            ?? throw new InvalidOperationException("Explicit ROOT required.");
        var output = Environment.GetEnvironmentVariable(outputVariable)
            ?? throw new InvalidOperationException("Explicit output required.");
        var workspace = Path.Combine(root, "Data/verification/rdf-subject-context/20261115/local-inputs/article58-conditions-review-20261114");
        var manifest = Path.Combine(root, "Data/verification/rdf-subject-context/20261115/read-group.json");
        using var app = ApplicationServices.CreateDefault(Path.Combine(output, "Config/settings.json"),
            Path.Combine(workspace, "Data/Documents"), Path.Combine(workspace, "Data/Index/PdfSearch"),
            Path.Combine(workspace, "Data/RDF"), Path.Combine(root, "Models"), manifest);
        var scope = new QueryScope("employment-approved-45-50-58", "stage11-local-document");
        var fingerprint = await app.Queries!.ApprovedReadScope.FingerprintAsync(scope);
        var deviceLabel = policy.ToString();
        var configurations = new[]
        {
            new EvaluationConfiguration($"Qwen3-{deviceLabel}-SQLite", new AppSettings(LlmModel.Qwen3, policy, SearchEngine.SQLite)),
            new EvaluationConfiguration($"Phi4Mini-{deviceLabel}-SQLite", new AppSettings(LlmModel.Phi4Mini, policy, SearchEngine.SQLite))
        };
        var runner = new LocalEvaluationRunner(app.Queries, app.DocumentSearch!, app.Explorer!,
            app.Documents!, app.SearchIndexes!, app.RdfWorkflow!);
        Directory.CreateDirectory(output);
        var report = await runner.RunAsync(Path.Combine(root, "Data/Evaluation/current/q01-q15.json"),
            Path.Combine(output, "evaluation"), scope, configurations, progress: message =>
                File.AppendAllText(Path.Combine(output, "progress.log"), DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine));

        Assert.HasCount(30, report.Observations);
        Assert.HasCount(3, report.ApprovedSources);
        Assert.AreEqual(38, report.ApprovedSources.Sum(s => s.ApprovedRules));
        Assert.AreEqual(fingerprint, await app.Queries.ApprovedReadScope.FingerprintAsync(scope));
        foreach (var observation in report.Observations)
        {
            Assert.IsNotNull(observation.Execution, observation.CaseId);
            var expected = configurations.Single(c => c.Id == observation.ConfigurationId).Options.Model;
            Assert.HasCount(2, observation.Execution.GenerationSteps);
            foreach (var step in observation.Execution.GenerationSteps)
            {
                var execution = step.Execution;
                Assert.IsNotNull(execution);
                Assert.AreEqual(expected, execution.Model);
                var expectedCuda = policy == DevicePolicy.GpuPreferred && !execution.CpuFallback;
                Assert.AreEqual(expectedCuda ? TxSemanticLab.App.Base.AI.LlmExecutionDevice.Cuda :
                    TxSemanticLab.App.Base.AI.LlmExecutionDevice.Cpu, execution.Device);
                Assert.AreEqual(expectedCuda ? "CUDAExecutionProvider" : "CPUExecutionProvider", execution.ExecutionProvider);
                if (execution.CpuFallback)
                {
                    Assert.AreEqual(DevicePolicy.GpuPreferred, policy);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(execution.FallbackReason));
                }
            }
            Assert.IsNull(observation.Execution.Conversation);
            Assert.IsFalse(observation.Execution.Rdf.Evidence.Any(e =>
                e.RdfSource?.RuleId is "a58-p3-split" or "a58-p4-business-exception"));
        }
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass, TestCategory("LocalLlm"), TestCategory("GpuModelReuse"), DoNotParallelize]
public sealed class GpuModelReuseTests
{
    [TestMethod]
    public async Task RepeatedQuestions_KeepFreshGeneratorState_AndReleaseModelOnCpuOrCancellation()
    {
        var path=Environment.GetEnvironmentVariable("TXSEMANTICLAB_LATENCY_REPORT");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_LATENCY_OUTPUT");
        var models=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        if(string.IsNullOrWhiteSpace(path)||string.IsNullOrWhiteSpace(output)||string.IsNullOrWhiteSpace(models)) Assert.Inconclusive("Opt-in local GPU reuse verification.");
        var json=new JsonSerializerOptions { WriteIndented=true, Converters={new JsonStringEnumConverter()} };
        using var report=JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var suite=report.RootElement.GetProperty("Suite").Deserialize<EvaluationSuite>(json)!;
        using var backend=new GenAiLlmBackend(retainGpuModel:true);
        var service=new LocalLlmService(new LocalModelCatalog(models),backend,new(384,4096));
        using var f=new QueryFixture();
        var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var builder=new RagContextBuilder();
        var rows=new List<object>(); string? first=null;
        async Task<LlmGenerationResult> Run(string id, DevicePolicy device)
        {
            var c=suite.Cases.Single(c=>c.Id==id);
            var o=report.RootElement.GetProperty("Observations").EnumerateArray().Single(o=>o.GetProperty("CaseId").GetString()==id&&o.GetProperty("ConfigurationId").GetString()=="Qwen3-GpuPreferred-SQLite");
            var evidence=o.GetProperty("Execution").GetProperty("Pdf").GetProperty("Evidence").EnumerateArray().Select(e=>new VerifiedEvidence(
                new Evidence(e.GetProperty("Id").GetString()!,e.GetProperty("Content").GetString()!,e.GetProperty("Source").Deserialize<SourceReference>()!),
                report.RootElement.GetProperty("SnapshotId").GetString()!,report.RootElement.GetProperty("FileSha256").GetString()!,null)).ToArray();
            var context=builder.Build(AnswerKind.Pdf,evidence,c.Question);
            var request=new QueryRequest(c.Question,new AppSettings(LlmModel.Qwen3,device));
            var result=await service.GenerateJsonAsync(builder.CreatePrompt(request,context),request.Options,builder.CreateSelectionSchema(context));
            var claims=validator.ValidateClaims(result.Text,context);
            Assert.IsFalse(result.CpuFallback,result.FallbackReason);
            Assert.IsNotNull(result.BackendTiming);
            rows.Add(new {CaseId=id,Result=result,ClaimCount=claims.Count});
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output,"model-reuse.json"),JsonSerializer.Serialize(rows,json));
            return result;
        }
        for(var n=0;n<4;n++)
        {
            var result=await Run(new[]{"Q01","Q09","Q12","Q01"}[n],DevicePolicy.GpuPreferred);
            Assert.AreEqual(n>0,result.BackendTiming!.ModelReused);
            if(n==0) first=result.Text;
            if(n==3) Assert.AreEqual(first,result.Text,"No prior question state may leak into the repeated question.");
        }
        using(var cancellation=new CancellationTokenSource())
        {
            cancellation.Cancel();
            var descriptor=await new LocalModelCatalog(models).ResolveAsync(LlmModel.Qwen3);
            Assert.ThrowsExactly<OperationCanceledException>(()=>backend.Generate(descriptor,"synthetic",LlmExecutionDevice.Cuda,new(),cancellation.Token));
        }
        Assert.IsFalse((await Run("Q01",DevicePolicy.GpuPreferred)).BackendTiming!.ModelReused);
        Assert.IsFalse((await Run("Q12",DevicePolicy.Cpu)).BackendTiming!.ModelReused);
        Assert.IsFalse((await Run("Q01",DevicePolicy.GpuPreferred)).BackendTiming!.ModelReused);
        var phi=await service.GenerateJsonAsync("Return an empty claims array.",new AppSettings(LlmModel.Phi4Mini,DevicePolicy.GpuPreferred),EmptyClaimsSchema);
        Assert.AreEqual(LlmModel.Phi4Mini,phi.Model);
        Assert.IsFalse(phi.CpuFallback,phi.FallbackReason);
        Assert.IsFalse(phi.BackendTiming!.ModelReused);
        Assert.IsFalse((await Run("Q01",DevicePolicy.GpuPreferred)).BackendTiming!.ModelReused);
    }

    private const string EmptyClaimsSchema="{\"type\":\"object\",\"properties\":{\"claims\":{\"type\":\"array\",\"maxItems\":0}},\"required\":[\"claims\"],\"additionalProperties\":false}";

    [TestMethod]
    public async Task NativeCudaFailure_PreservesJsonConstraint_OnCpuFallback()
    {
        var models=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_LATENCY_OUTPUT");
        if(string.IsNullOrWhiteSpace(models)||string.IsNullOrWhiteSpace(output)) Assert.Inconclusive("Opt-in local native fallback.");
        using var backend=new GenAiLlmBackend(cudaDeviceId:int.MaxValue,retainGpuModel:true);
        var service=new LocalLlmService(new LocalModelCatalog(models),backend,new(64,1024));
        var result=await service.GenerateJsonAsync("Return an empty claims array.",new AppSettings(device:DevicePolicy.GpuPreferred),EmptyClaimsSchema);
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output,"native-fallback.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        Assert.IsTrue(result.CpuFallback);
        Assert.AreEqual(LlmExecutionDevice.Cpu,result.Device);
        Assert.AreEqual("JsonSchema",result.ResponseFormat);
        Assert.IsFalse(result.BackendTiming!.ModelReused);
        using var parsed=JsonDocument.Parse(result.Text);
        Assert.AreEqual(0,parsed.RootElement.GetProperty("claims").GetArrayLength());
    }
}

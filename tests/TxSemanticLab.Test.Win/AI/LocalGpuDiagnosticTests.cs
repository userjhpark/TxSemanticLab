using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass,TestCategory("LocalLlm"),TestCategory("LocalGpuDiagnostic"),DoNotParallelize]
public sealed class LocalGpuDiagnosticTests
{
    [TestMethod]
    public async Task SyntheticOnly_CurrentDistributionReportsCudaAttemptAndActualFallback()
    {
        var root=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT")??throw new InvalidOperationException("Explicit local model root required.");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_GPU_DIAGNOSTIC_OUTPUT")??throw new InvalidOperationException("Explicit local diagnostic output required.");
        Directory.CreateDirectory(output);var catalog=new LocalModelCatalog(root);var descriptor=await catalog.ResolveAsync(LlmModel.Qwen3);
        var limits=new LlmGenerationOptions(8,256,4,TimeSpan.FromMinutes(2));
        var prompt=LocalLlmService.FormatPrompt("Reply with exactly OK and nothing else.",LlmModel.Qwen3);
        string? directError=null;string? directCode=null;
        using(var direct=new GenAiLlmBackend(profilingDirectory:Path.Combine(output,"profiles-direct")))
        {
            try{direct.Generate(descriptor,prompt,LlmExecutionDevice.Cuda,limits,default);}
            catch(LlmBackendException ex){directCode=ex.Code;directError=ex.ToString();}
        }
        using var backend=new GenAiLlmBackend(profilingDirectory:Path.Combine(output,"profiles-policy"));
        var service=new LocalLlmService(catalog,backend,limits);
        var result=await service.GenerateDetailedAsync("Reply with exactly OK and nothing else.",new AppSettings(device:DevicePolicy.GpuPreferred));
        var cudaEvents=0;var cudaMatMul=0;
        foreach(var file in Directory.GetFiles(Path.Combine(output,"profiles-policy"),"*.json",SearchOption.AllDirectories))
        {
            using var profile=JsonDocument.Parse(await File.ReadAllTextAsync(file));
            foreach(var e in profile.RootElement.EnumerateArray())
                if(e.TryGetProperty("args",out var args)&&args.TryGetProperty("provider",out var provider)&&provider.GetString()=="CUDAExecutionProvider")
                {cudaEvents++;if(args.TryGetProperty("op_name",out var op)&&op.GetString()!.Contains("MatMul",StringComparison.OrdinalIgnoreCase))cudaMatMul++;}
        }
        var json=new JsonSerializerOptions{WriteIndented=true,Converters={new JsonStringEnumConverter()}};
        await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{SyntheticOnly=true,NoPrivatePdfInput=true,ExecutableDirectory=AppContext.BaseDirectory,
            DirectCudaCode=directCode,DirectCudaError=directError,Result=result,CudaKernelEvents=cudaEvents,CudaMatMulEvents=cudaMatMul},json));
        Assert.AreEqual(directError is not null,result.CpuFallback);Assert.AreEqual(directError is null?LlmExecutionDevice.Cuda:LlmExecutionDevice.Cpu,result.Device);
        Assert.IsTrue(result.Text.Contains("OK",StringComparison.OrdinalIgnoreCase));
        if(Environment.GetEnvironmentVariable("TXSEMANTICLAB_EXPECT_CUDA")=="1")
        {Assert.IsFalse(result.CpuFallback,directError);Assert.IsGreaterThan(0,cudaMatMul,"Actual GPU matrix computation must be present.");}
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass,TestCategory("LocalLlm"),TestCategory("LocalCpuRetention"),DoNotParallelize]
public sealed class LocalCpuModelRetentionTests
{
    private const string Prompt="Reply with exactly OK and nothing else.";
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    private static string Root=>Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT")??throw new InvalidOperationException("Explicit model root required.");
    private static async Task Save(string name,object value)
    {
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_CPU_RETENTION_OUTPUT")??throw new InvalidOperationException("Explicit output required.");
        Directory.CreateDirectory(output);await File.WriteAllTextAsync(Path.Combine(output,name+".json"),JsonSerializer.Serialize(value,Json));
        await File.AppendAllTextAsync(Path.Combine(output,"progress.log"),DateTimeOffset.UtcNow.ToString("O")+" "+name+" saved\n");
    }
    private static string Schema(string value)=>JsonSerializer.Serialize(new{type="object",properties=new{token=new{type="string",@enum=new[]{value}}},required=new[]{"token"},additionalProperties=false});

    [TestMethod,DataRow(LlmModel.Qwen3),DataRow(LlmModel.Phi4Mini)]
    public async Task ActualCpuReuse_PreservesFreshJsonGrammarAndGeneratorState(LlmModel model)
    {
        using var backend=new GenAiLlmBackend(retainCpuModel:true);var catalog=new LocalModelCatalog(Root);
        var service=new LocalLlmService(catalog,backend,new LlmGenerationOptions(32,256));
        using var scope=service.BeginModelValidationScope();var records=new List<LlmGenerationResult>();
        records.Add(await service.GenerateDetailedAsync(Prompt,new AppSettings(model)));
        foreach(var value in new[]{"ALPHA","BETA"})
        {
            var result=await service.GenerateJsonAsync("Return a JSON object whose token is "+value+".",new AppSettings(model),Schema(value));
            records.Add(result);using var json=JsonDocument.Parse(result.Text);Assert.AreEqual(value,json.RootElement.GetProperty("token").GetString());
        }
        await Save("cpu-json-"+model,new{SyntheticOnly=true,Model=model,Results=records});
        CollectionAssert.AreEqual(new[]{false,true,true},records.Select(r=>r.BackendTiming!.ModelReused).ToArray());
        Assert.IsTrue(records.All(r=>r.Device==LlmExecutionDevice.Cpu&&!r.CpuFallback));
        Assert.IsTrue(records[0].Text.Contains("OK",StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task ActualCpuKeys_ThreadsManifestIdentityAndModelSwitchForceReload()
    {
        var catalog=new LocalModelCatalog(Root);using var scope=catalog.BeginValidationScope();
        var q=await catalog.ResolveAsync(LlmModel.Qwen3);var p=await catalog.ResolveAsync(LlmModel.Phi4Mini);
        var tagged=q with{AssetManifestHash=DocumentHash.Text(q.AssetManifestHash+"synthetic key generation")};
        using var backend=new GenAiLlmBackend(retainCpuModel:true);var rows=new List<object>();var flags=new List<bool>();
        foreach(var entry in new[]{(q,4),(q,4),(q,2),(tagged,2),(tagged,2),(p,2),(q,4)})
        {
            var result=backend.Generate(entry.Item1,LocalLlmService.FormatPrompt(Prompt,entry.Item1.Model),LlmExecutionDevice.Cpu,new(8,256,entry.Item2),default);
            flags.Add(result.Timing!.ModelReused);rows.Add(new{Model=entry.Item1.Model,Threads=entry.Item2,SyntheticManifestKey=entry.Item1==tagged,Result=result});
            Assert.IsTrue(result.Text.Contains("OK",StringComparison.OrdinalIgnoreCase));
        }
        await Save("cpu-key-switch",new{SyntheticPromptOnly=true,RealModelFilesUnmodified=true,Rows=rows});
        CollectionAssert.AreEqual(new[]{false,true,false,false,true,false,false},flags);
    }

    [TestMethod]
    public async Task ActualDeviceSwitch_CpuAndCudaNeverReuseEachOthersSessions()
    {
        using var backend=new GenAiLlmBackend(retainGpuModel:true,retainCpuModel:true);
        var service=new LocalLlmService(new LocalModelCatalog(Root),backend,new(8,256));using var scope=service.BeginModelValidationScope();
        var rows=new List<LlmGenerationResult>();
        foreach(var device in new[]{DevicePolicy.Cpu,DevicePolicy.Cpu,DevicePolicy.GpuPreferred,DevicePolicy.GpuPreferred,DevicePolicy.Cpu,DevicePolicy.Cpu})
        {
            var result=await service.GenerateDetailedAsync(Prompt,new AppSettings(device:device));rows.Add(result);
            Assert.AreEqual(device==DevicePolicy.Cpu?LlmExecutionDevice.Cpu:LlmExecutionDevice.Cuda,result.Device);Assert.IsFalse(result.CpuFallback,result.FallbackReason);
        }
        await Save("cpu-cuda-switch",rows);
        CollectionAssert.AreEqual(new[]{false,true,false,true,false,true},rows.Select(r=>r.BackendTiming!.ModelReused).ToArray());
    }

    [TestMethod]
    public async Task ActualCancellationAndGenerationError_DropCache_AndMissingHashNeverRetains()
    {
        var catalog=new LocalModelCatalog(Root);using var scope=catalog.BeginValidationScope();var model=await catalog.ResolveAsync(LlmModel.Qwen3);
        var backend=new GenAiLlmBackend(retainCpuModel:true);var prompt=LocalLlmService.FormatPrompt(Prompt,model.Model);var options=new LlmGenerationOptions(8,256);
        try
        {
            var prime=backend.Generate(model,prompt,LlmExecutionDevice.Cpu,options,default);Assert.IsFalse(prime.Timing!.ModelReused);
            using var cancel=new CancellationTokenSource();cancel.Cancel();
            Assert.ThrowsExactly<OperationCanceledException>(()=>backend.Generate(model,prompt,LlmExecutionDevice.Cpu,options,cancel.Token));
            var afterCancel=backend.Generate(model,prompt,LlmExecutionDevice.Cpu,options,default);Assert.IsFalse(afterCancel.Timing!.ModelReused);
            Assert.AreEqual("PromptTooLong",Assert.ThrowsExactly<LlmException>(()=>backend.Generate(model,prompt,LlmExecutionDevice.Cpu,new(8,1),default)).Code);
            var afterError=backend.Generate(model,prompt,LlmExecutionDevice.Cpu,options,default);Assert.IsFalse(afterError.Timing!.ModelReused);
            var unhashed=model with{AssetManifestHash=""};var first=backend.Generate(unhashed,prompt,LlmExecutionDevice.Cpu,options,default);var second=backend.Generate(unhashed,prompt,LlmExecutionDevice.Cpu,options,default);
            Assert.IsFalse(first.Timing!.ModelReused);Assert.IsFalse(second.Timing!.ModelReused);
            await Save("cpu-error-cancel",new{AfterCancel=afterCancel,AfterError=afterError,MissingHashResults=new[]{first,second}});
        }
        finally{backend.Dispose();backend.Dispose();}
        Assert.ThrowsExactly<ObjectDisposedException>(()=>backend.Generate(model,prompt,LlmExecutionDevice.Cpu,options,default));
    }

    [TestMethod]
    public async Task ActualGpuFailure_FallsBackToCpu_ThenExplicitCpuReusesThatCpuModel()
    {
        using var backend=new GenAiLlmBackend(cudaDeviceId:99,retainGpuModel:true,retainCpuModel:true);
        var service=new LocalLlmService(new LocalModelCatalog(Root),backend,new(8,256));using var scope=service.BeginModelValidationScope();
        var fallback=await service.GenerateDetailedAsync(Prompt,new AppSettings(device:DevicePolicy.GpuPreferred));
        var cpu=await service.GenerateDetailedAsync(Prompt,new AppSettings(device:DevicePolicy.Cpu));
        await Save("cpu-after-gpu-failure",new{ForcedInvalidCudaDeviceId=99,Fallback=fallback,ExplicitCpu=cpu});
        Assert.IsTrue(fallback.CpuFallback);Assert.AreEqual(LlmExecutionDevice.Cpu,fallback.Device);Assert.IsFalse(fallback.BackendTiming!.ModelReused);
        Assert.IsFalse(cpu.CpuFallback);Assert.AreEqual(LlmExecutionDevice.Cpu,cpu.Device);Assert.IsTrue(cpu.BackendTiming!.ModelReused);
        Assert.AreEqual(fallback.Model,cpu.Model);Assert.IsTrue(cpu.Text.Contains("OK",StringComparison.OrdinalIgnoreCase));
    }
}

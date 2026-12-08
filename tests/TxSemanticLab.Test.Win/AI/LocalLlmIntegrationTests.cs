using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass]
[TestCategory("LocalLlm")]
[DoNotParallelize]
public sealed class LocalLlmIntegrationTests
{
    private const string Prompt = "Reply with exactly OK and nothing else.";
    private static string ModelRoot()
    {
        var root = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(root)) Assert.Inconclusive("Opt-in complete local model root is required.");
        return Path.GetFullPath(root);
    }
    private static LocalLlmService Service(string root) => new(new LocalModelCatalog(root), new GenAiLlmBackend(), new LlmGenerationOptions(16, 256, 4, TimeSpan.FromMinutes(3)));
    private static async Task Save(string root, string name, object data)
    {
        var output = Path.Combine(Path.GetDirectoryName(root)!, "Data", "verification", "llm-stage07");
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, name + ".json"), JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }

    [TestMethod]
    public async Task QwenCpu_UsesRealGenAiAndLocalInt4Weights_WithSyntheticInputOnly()
    {
        var root = ModelRoot();
        var result = await Service(root).GenerateDetailedAsync(Prompt, new AppSettings());
        await Save(root, "qwen-cpu", result);
        Assert.AreEqual(LlmModel.Qwen3, result.Model);
        Assert.AreEqual(LlmExecutionDevice.Cpu, result.Device);
        Assert.IsFalse(result.CpuFallback);
        Assert.IsGreaterThan(0, result.GeneratedTokens);
        Assert.IsLessThanOrEqualTo(16, result.GeneratedTokens);
        Assert.IsTrue(result.Text.Contains("OK", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task PhiCpu_UsesRealGenAiAndLocalInt4Weights_WithSyntheticInputOnly()
    {
        var root = ModelRoot();
        var result = await Service(root).GenerateDetailedAsync(Prompt, new AppSettings(model: LlmModel.Phi4Mini));
        await Save(root, "phi-cpu", result);
        Assert.AreEqual(LlmModel.Phi4Mini, result.Model);
        Assert.AreEqual(LlmExecutionDevice.Cpu, result.Device);
        Assert.IsFalse(result.CpuFallback);
        Assert.IsTrue(result.Text.Contains("OK", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task ModelSwitch_QwenToPhiToQwen_RecreatesNativeSessionsWithoutMixedModelMetadata()
    {
        var root = ModelRoot();
        var service = Service(root);
        var results = new List<LlmGenerationResult>();
        foreach (var model in new[] { LlmModel.Qwen3, LlmModel.Phi4Mini, LlmModel.Qwen3 })
        {
            var result = await service.GenerateDetailedAsync(Prompt, new AppSettings(model));
            results.Add(result);
            Assert.AreEqual(model, result.Model);
            Assert.IsTrue(result.Text.Contains("OK", StringComparison.OrdinalIgnoreCase));
        }
        Assert.AreNotEqual(results[0].Repository, results[1].Repository);
        Assert.AreEqual(results[0].ConfigurationHash, results[2].ConfigurationHash);
        await Save(root, "model-switch", results);
    }

    [TestMethod]
    public async Task KoreanSyntheticText_RoundTripsThroughBothRealCpuTokenizersAndGenerators()
    {
        var root = ModelRoot();
        var service = Service(root);
        var results = new List<LlmGenerationResult>();
        foreach (var model in new[] { LlmModel.Qwen3, LlmModel.Phi4Mini })
        {
            var result = await service.GenerateDetailedAsync("Repeat exactly this Korean greeting: 안녕하세요", new AppSettings(model));
            results.Add(result);
            Assert.IsTrue(result.Text.Contains("안녕하세요", StringComparison.Ordinal));
            Assert.IsLessThanOrEqualTo(16, result.GeneratedTokens);
        }
        await Save(root, "korean-synthetic", results);
    }

    [TestMethod]
    public async Task GpuPreferred_MatchesNativeCudaAttempt_AndReportsActualPolicyOutcome()
    {
        var root = ModelRoot();
        var catalog = new LocalModelCatalog(root);
        var model = await catalog.ResolveAsync(LlmModel.Qwen3);
        LlmBackendException? gpuError = null;
        try
        {
            new GenAiLlmBackend().Generate(model, LocalLlmService.FormatPrompt(Prompt, LlmModel.Qwen3),
                LlmExecutionDevice.Cuda, new LlmGenerationOptions(16, 256), default);
        }
        catch (LlmBackendException ex) { gpuError = ex; }
        if (Environment.GetEnvironmentVariable("TXSEMANTICLAB_REQUIRE_CUDA") == "1")
            Assert.IsNull(gpuError, gpuError?.InnerException?.Message);
        var result = await Service(root).GenerateDetailedAsync(Prompt, new AppSettings(device: DevicePolicy.GpuPreferred));
        await Save(root, "gpu-policy", new { NativeGpuError = gpuError?.InnerException?.Message, result });
        Assert.AreEqual(gpuError is not null, result.CpuFallback);
        Assert.AreEqual(DevicePolicy.GpuPreferred, result.RequestedDevice);
        Assert.AreEqual(gpuError is null ? LlmExecutionDevice.Cuda : LlmExecutionDevice.Cpu, result.Device);
        Assert.AreEqual(gpuError is null ? "CUDAExecutionProvider" : "CPUExecutionProvider", result.ExecutionProvider);
        Assert.IsTrue(result.Text.Contains("OK", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task InvalidCudaDevice_NativeInitializationFailure_ThenSameModelCpuGenerationSucceeds()
    {
        var root = ModelRoot();
        var catalog = new LocalModelCatalog(root);
        var backend = new GenAiLlmBackend(cudaDeviceId: int.MaxValue);
        var model = await catalog.ResolveAsync(LlmModel.Qwen3);
        var gpuError = Assert.ThrowsExactly<LlmBackendException>(() => backend.Generate(model,
            LocalLlmService.FormatPrompt(Prompt, LlmModel.Qwen3), LlmExecutionDevice.Cuda, new LlmGenerationOptions(16, 256), default));
        var service = new LocalLlmService(catalog, backend, new LlmGenerationOptions(16, 256));
        var result = await service.GenerateDetailedAsync(Prompt, new AppSettings(device: DevicePolicy.GpuPreferred));
        await Save(root, "invalid-device-fallback", new { CudaDeviceId = int.MaxValue, NativeGpuError = gpuError.InnerException?.Message, result });
        Assert.IsTrue(result.CpuFallback);
        Assert.AreEqual(LlmModel.Qwen3, result.Model);
        Assert.AreEqual(LlmExecutionDevice.Cpu, result.Device);
        Assert.AreEqual("CPUExecutionProvider", result.ExecutionProvider);
        Assert.IsNotNull(result.FallbackReason);
        Assert.IsTrue(result.Text.Contains("OK", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    [TestCategory("LocalGpu")]
    public async Task Cuda_ModelSwitchAndKoreanGeneration_HaveActualCudaKernelProfileEvents()
    {
        if (Environment.GetEnvironmentVariable("TXSEMANTICLAB_REQUIRE_CUDA") != "1")
            Assert.Inconclusive("Opt-in CUDA build and compatible GPU dependencies are required.");
        var root = ModelRoot();
        var diagnosticOutput = Environment.GetEnvironmentVariable("TXSEMANTICLAB_CUDA_PROFILE_OUTPUT");
        var profiles = diagnosticOutput is null
            ? Path.Combine(Path.GetDirectoryName(root)!, "Data", "verification", "llm-stage07-gpu", Guid.NewGuid().ToString("N"))
            : Path.Combine(diagnosticOutput, "profiles");
        var service = new LocalLlmService(new LocalModelCatalog(root), new GenAiLlmBackend(profilingDirectory: profiles),
            new LlmGenerationOptions(16, 256, 4, TimeSpan.FromMinutes(3)));
        var records = new List<object>();
        foreach (var model in new[] { LlmModel.Qwen3, LlmModel.Phi4Mini, LlmModel.Qwen3 })
        {
            var result = await service.GenerateDetailedAsync("Repeat exactly this Korean greeting: 안녕하세요",
                new AppSettings(model, DevicePolicy.GpuPreferred));
            Assert.IsFalse(result.CpuFallback, result.FallbackReason);
            Assert.AreEqual(LlmExecutionDevice.Cuda, result.Device);
            Assert.AreEqual("CUDAExecutionProvider", result.ExecutionProvider);
            Assert.IsTrue(result.Text.Contains("안녕하세요", StringComparison.Ordinal));
            var profile = Directory.GetFiles(profiles, $"{model}-Cuda-*.json").OrderBy(File.GetLastWriteTimeUtc).Last();
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(profile));
            var nodes = document.RootElement.EnumerateArray()
                .Where(e => e.TryGetProperty("cat", out var cat) && cat.GetString() == "Node")
                .Where(e => e.TryGetProperty("args", out var args) && args.TryGetProperty("provider", out _))
                .Select(e => e.GetProperty("args")).ToArray();
            var events = nodes.Select(e => e.GetProperty("provider").GetString()!).ToArray();
            var counts = events.GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count());
            Assert.IsTrue(counts.TryGetValue("CUDAExecutionProvider", out var count) && count > 0,
                "A configured CUDA provider alone is insufficient: require actual CUDA kernel events.");
            var cudaMatMul = nodes.Count(e => e.GetProperty("provider").GetString() == "CUDAExecutionProvider" &&
                e.TryGetProperty("op_name", out var op) && op.GetString() == "MatMulNBits");
            var cpuAttention = nodes.Count(e => e.GetProperty("provider").GetString() == "CPUExecutionProvider" &&
                e.TryGetProperty("op_name", out var op) && op.GetString() == "GroupQueryAttention");
            Assert.IsGreaterThan(0, cudaMatMul, "Require GPU matrix computation, not only memory-copy events.");
            records.Add(new { result, Profile = profile, KernelEventsByProvider = counts,
                CudaMatMulNBitsEvents = cudaMatMul, CpuGroupQueryAttentionEvents = cpuAttention });
        }
        if (diagnosticOutput is null)
            await Save(root, "cuda-profiled-model-switch", records);
        else
            await File.WriteAllTextAsync(Path.Combine(diagnosticOutput, "cuda-profiled-model-switch.json"),
                JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }));
    }
}

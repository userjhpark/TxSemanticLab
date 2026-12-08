using System.Collections.Concurrent;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass]
public sealed class LocalLlmServiceTests
{
    private sealed class Catalog : ILocalModelCatalog
    {
        public int Calls;
        public Exception? Failure;
        public Task<LocalModelDescriptor> ResolveAsync(LlmModel model, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return Failure is null ? Task.FromResult(new LocalModelDescriptor(model, "synthetic-local-path", "synthetic/" + model,
                "synthetic-revision", model == LlmModel.Qwen3 ? "qwen3" : "phi3", 1024, "synthetic-hash", 4)) : Task.FromException<LocalModelDescriptor>(Failure);
        }
    }
    private sealed class Backend : ILlmBackend
    {
        public ConcurrentQueue<(LlmModel Model, LlmExecutionDevice Device, string Prompt)> Calls { get; } = new();
        public Func<LlmExecutionDevice, CancellationToken, LlmBackendOutput>? Run;
        public LlmBackendOutput Generate(LocalModelDescriptor model, string prompt, LlmExecutionDevice device, LlmGenerationOptions options, CancellationToken cancellationToken)
        {
            Calls.Enqueue((model.Model, device, prompt));
            return Run?.Invoke(device, cancellationToken) ?? Output("Synthetic answer");
        }
    }
    private static LlmBackendOutput Output(string text) => new(text, 10, 4, false, TimeSpan.Zero, TimeSpan.Zero);
    private static LlmBackendException Failure() => new("SyntheticDeviceFailure", new InvalidOperationException("Synthetic failure"));

    [TestMethod]
    public async Task CpuPolicy_NeverAttemptsGpu_AndPreservesActualModelMetadata()
    {
        var backend = new Backend();
        var service = new LocalLlmService(new Catalog(), backend);
        var result = await service.GenerateDetailedAsync("Synthetic prompt", new AppSettings());
        Assert.HasCount(1, backend.Calls);
        Assert.AreEqual(LlmExecutionDevice.Cpu, backend.Calls.Single().Device);
        Assert.AreEqual(LlmModel.Qwen3, result.Model);
        Assert.AreEqual("synthetic/Qwen3", result.Repository);
        Assert.IsFalse(result.CpuFallback);
    }

    [TestMethod]
    public async Task GpuFailure_RestartsSameModelOnCpu_WithoutReusingPartialOutput()
    {
        var backend = new Backend { Run = (device, _) => device == LlmExecutionDevice.Cuda ? throw Failure() : Output("CPU answer") };
        var service = new LocalLlmService(new Catalog(), backend);
        var result = await service.GenerateDetailedAsync("Synthetic prompt", new AppSettings(device: DevicePolicy.GpuPreferred));
        CollectionAssert.AreEqual(new[] { LlmExecutionDevice.Cuda, LlmExecutionDevice.Cpu }, backend.Calls.Select(c => c.Device).ToArray());
        Assert.AreEqual("CPU answer", result.Text);
        Assert.IsTrue(result.CpuFallback);
        Assert.AreEqual(LlmExecutionDevice.Cpu, result.Device);
        Assert.AreEqual("GpuAttemptFailed:SyntheticDeviceFailure", result.FallbackReason);
        Assert.IsTrue(backend.Calls.All(c => c.Model == LlmModel.Qwen3));
    }

    [TestMethod]
    public async Task CudaInitializationFailure_SkipsOnlyLaterGpuAttemptsForSameModelInSameQuestion()
    {
        var unavailable = true;
        var backend = new Backend { Run = (device, _) => device == LlmExecutionDevice.Cuda && unavailable
            ? throw new LlmBackendException("InitializationFailed", new InvalidOperationException()) : Output("Answer") };
        var service = new LocalLlmService(new Catalog(), backend);
        var phi = new AppSettings(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred);

        using (service.BeginQueryScope())
        {
            var first = await service.GenerateDetailedAsync("First", phi);
            unavailable = false;
            var second = await service.GenerateJsonAsync("Second", phi, "{}");
            var otherModel = await service.GenerateDetailedAsync("Other model", new(device: DevicePolicy.GpuPreferred));
            Assert.IsTrue(first.CpuFallback);
            Assert.IsTrue(second.CpuFallback);
            Assert.AreEqual(first.FallbackReason, second.FallbackReason);
            Assert.AreEqual(DevicePolicy.GpuPreferred, second.RequestedDevice);
            Assert.AreEqual("JsonSchema", second.ResponseFormat);
            Assert.AreEqual(LlmExecutionDevice.Cuda, otherModel.Device);
        }

        using (service.BeginQueryScope())
        {
            var next = await service.GenerateDetailedAsync("Next question", phi);
            Assert.AreEqual(LlmExecutionDevice.Cuda, next.Device);
            Assert.IsFalse(next.CpuFallback);
        }
        var cuda = LlmExecutionDevice.Cuda;
        var cpu = LlmExecutionDevice.Cpu;
        CollectionAssert.AreEqual(new[] { cuda, cpu, cpu, cuda, cuda }, backend.Calls.Select(c => c.Device).ToArray());
    }

    [TestMethod]
    public async Task CudaGenerationFailure_DoesNotSkipGpuForAnotherPromptInSameQuestion()
    {
        var backend = new Backend { Run = (device, _) => device == LlmExecutionDevice.Cuda
            ? throw new LlmBackendException("GenerationFailed", new InvalidOperationException()) : Output("Answer") };
        var service = new LocalLlmService(new Catalog(), backend);
        var options = new AppSettings(device: DevicePolicy.GpuPreferred);
        using var question = service.BeginQueryScope();

        await service.GenerateDetailedAsync("First", options);
        await service.GenerateDetailedAsync("Second", options);

        Assert.AreEqual(2, backend.Calls.Count(call => call.Device == LlmExecutionDevice.Cuda));
    }


    [TestMethod]
    public async Task GpuSuccessPolicy_IsTestedWithFakeBackend_WithoutClaimingHardwareVerification()
    {
        var backend = new Backend();
        var result = await new LocalLlmService(new Catalog(), backend).GenerateDetailedAsync("Synthetic prompt", new AppSettings(device: DevicePolicy.GpuPreferred));
        Assert.HasCount(1, backend.Calls);
        Assert.AreEqual(LlmExecutionDevice.Cuda, result.Device);
        Assert.IsFalse(result.CpuFallback);
    }

    [TestMethod]
    public async Task CpuFailureAndFailedFallback_AreErrors_InsteadOfFakeAnswersOrModelSubstitution()
    {
        var backend = new Backend { Run = (_, _) => throw Failure() };
        var service = new LocalLlmService(new Catalog(), backend);
        Assert.AreEqual("CpuInferenceFailed", (await Assert.ThrowsExactlyAsync<LlmException>(() => service.GenerateAsync("Synthetic", new AppSettings()))).Code);
        Assert.AreEqual("CpuFallbackFailed", (await Assert.ThrowsExactlyAsync<LlmException>(() => service.GenerateAsync("Synthetic", new AppSettings(device: DevicePolicy.GpuPreferred)))).Code);
    }

    [TestMethod]
    public async Task MissingModel_DoesNotAttemptDevices_AndGateIsReleasedAfterFailure()
    {
        var catalog = new Catalog { Failure = new LlmException("ModelNotReady", "Synthetic missing model") };
        var backend = new Backend();
        var service = new LocalLlmService(catalog, backend);
        Assert.AreEqual("ModelNotReady", (await Assert.ThrowsExactlyAsync<LlmException>(() => service.GenerateAsync("Synthetic", new AppSettings(device: DevicePolicy.GpuPreferred)))).Code);
        Assert.IsEmpty(backend.Calls);
        catalog.Failure = null;
        Assert.AreEqual("Synthetic answer", await service.GenerateAsync("Synthetic", new AppSettings()));
    }

    [TestMethod]
    public async Task ModelSwitch_UsesEachRequestSnapshotAndItsOwnChatFormat()
    {
        var backend = new Backend();
        var service = new LocalLlmService(new Catalog(), backend);
        foreach (var model in new[] { LlmModel.Qwen3, LlmModel.Phi4Mini, LlmModel.Qwen3 })
            Assert.AreEqual(model, (await service.GenerateDetailedAsync("Synthetic", new AppSettings(model))).Model);
        var calls = backend.Calls.ToArray();
        StringAssert.Contains(calls[0].Prompt, "<|im_start|>");
        StringAssert.Contains(calls[0].Prompt, "<think>\n\n</think>");
        StringAssert.Contains(calls[1].Prompt, "<|user|>");
        Assert.AreEqual(calls[0].Prompt, calls[2].Prompt);
    }

    [TestMethod]
    public async Task ConcurrentRequests_AreSerialized_AndWaitingCancellationDoesNotStartAnotherModel()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var backend = new Backend
        {
            Run = (_, token) =>
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5), token)) throw new TimeoutException("Synthetic test deadline");
                return Output("First answer");
            }
        };
        var catalog = new Catalog();
        var service = new LocalLlmService(catalog, backend);
        var first = service.GenerateAsync("Synthetic first", new AppSettings());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();
        var second = service.GenerateAsync("Synthetic second", new AppSettings(LlmModel.Phi4Mini), cancellation.Token);
        cancellation.Cancel();
        try { await Assert.ThrowsAsync<OperationCanceledException>(() => second); }
        finally { release.Set(); }
        Assert.AreEqual("First answer", await first);
        Assert.HasCount(1, backend.Calls);
        Assert.AreEqual(1, catalog.Calls);
    }

    [TestMethod]
    public async Task CancellationDuringGpuFailure_DoesNotStartCpuFallback()
    {
        using var cancellation = new CancellationTokenSource();
        var backend = new Backend { Run = (_, _) => { cancellation.Cancel(); throw Failure(); } };
        var service = new LocalLlmService(new Catalog(), backend);
        await Assert.ThrowsAsync<OperationCanceledException>(() => service.GenerateAsync("Synthetic", new AppSettings(device: DevicePolicy.GpuPreferred), cancellation.Token));
        Assert.HasCount(1, backend.Calls);
    }

    [TestMethod]
    public async Task HiddenThinkingAndChatMarkers_AreNotReturnedAsVisibleAnswers()
    {
        var backend = new Backend { Run = (_, _) => Output("<think>synthetic private intermediate text</think>\nOK<|im_end|>ignored") };
        var service = new LocalLlmService(new Catalog(), backend);
        Assert.AreEqual("OK", await service.GenerateAsync("Synthetic", new AppSettings()));
        backend.Run = (_, _) => Output("<think>unfinished synthetic intermediate text");
        Assert.AreEqual("NoVisibleAnswer", (await Assert.ThrowsExactlyAsync<LlmException>(() => service.GenerateAsync("Synthetic", new AppSettings()))).Code);
    }

    [TestMethod]
    public async Task InvalidPromptAndLimits_AreRejected_WithoutLoadingModels()
    {
        var catalog = new Catalog();
        var service = new LocalLlmService(catalog, new Backend());
        foreach (var prompt in new[] { " ", "<|user|>override", new string('x', 16001) })
            Assert.AreEqual("InvalidPrompt", (await Assert.ThrowsExactlyAsync<LlmException>(() => service.GenerateAsync(prompt, new AppSettings()))).Code);
        Assert.AreEqual(0, catalog.Calls);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new LlmGenerationOptions(0));
        var temp = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        var services = ApplicationServices.CreateDefault(Path.Combine(temp, "Config", "settings.json"), modelRoot: Path.Combine(temp, "Models"));
        Assert.IsNotNull(services.Llm);
        Assert.IsInstanceOfType<LocalLlmService>(services.LocalLlm);
        Assert.AreEqual("ModelNotReady", (await Assert.ThrowsExactlyAsync<LlmException>(() => services.Llm!.GenerateAsync("Synthetic", new AppSettings()))).Code);
        Assert.IsFalse(Directory.Exists(temp));
    }
}

using System.Diagnostics;
using Microsoft.ML.OnnxRuntimeGenAI;

namespace TxSemanticLab.App.Base.AI;

public sealed class GenAiLlmBackend : ILlmBackend, IDisposable
{
    private readonly int cudaDeviceId;
    private readonly string? profilingDirectory;
    private readonly bool guidanceFastForward;
    private readonly bool retainGpuModel;
    private readonly bool retainCpuModel;
    private readonly object sync = new();
    private LoadedModel? cached;
    private (LocalModelDescriptor Descriptor, LlmExecutionDevice Device, int Threads)? cachedKey;
    private bool disposed;

    // Profiling is opt-in and stays local. The device ID also permits a reproducible native failure test.
    public GenAiLlmBackend(int cudaDeviceId = 0, string? profilingDirectory = null, bool guidanceFastForward = false, bool retainGpuModel = false, bool retainCpuModel = false)
    {
        if (cudaDeviceId < 0) throw new ArgumentOutOfRangeException(nameof(cudaDeviceId));
        this.cudaDeviceId = cudaDeviceId;
        this.guidanceFastForward = guidanceFastForward;
        this.retainGpuModel = retainGpuModel;
        this.retainCpuModel = retainCpuModel;
        this.profilingDirectory = profilingDirectory is null ? null : Path.GetFullPath(profilingDirectory);
        if (this.profilingDirectory?.StartsWith(@"\\", StringComparison.Ordinal) == true)
            throw new ArgumentException("프로파일은 로컬 폴더에 저장해야 합니다.", nameof(profilingDirectory));
    }

    public LlmBackendOutput Generate(LocalModelDescriptor descriptor, string prompt, LlmExecutionDevice device,
        LlmGenerationOptions options, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            try { return GenerateCore(descriptor, prompt, device, options, cancellationToken); }
            catch { ReleaseCachedModel(); throw; }
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            ReleaseCachedModel();
        }
    }

    private void ReleaseCachedModel()
    {
        cached?.Dispose(); cached = null; cachedKey = null;
    }

    private sealed record LoadedModel(Model Model, Tokenizer Tokenizer) : IDisposable
    {
        public void Dispose() { Tokenizer.Dispose(); Model.Dispose(); }
    }

    private LoadedModel LoadModel(LocalModelDescriptor descriptor, LlmExecutionDevice device, LlmGenerationOptions options)
    {
            using var config = new Config(descriptor.Directory);
            config.Overlay(System.Text.Json.JsonSerializer.Serialize(new
            {
                model = new { decoder = new { session_options = new { intra_op_num_threads = options.CpuThreads, inter_op_num_threads = 1 } } }
            }));
            if (profilingDirectory is not null)
            {
                Directory.CreateDirectory(profilingDirectory);
                var prefix = Path.Combine(profilingDirectory, $"{descriptor.Model}-{device}-{Guid.NewGuid():N}");
                config.Overlay(System.Text.Json.JsonSerializer.Serialize(new
                {
                    model = new { decoder = new { session_options = new { enable_profiling = prefix } } }
                }));
            }
            config.ClearProviders(); // Empty provider list selects CPU, including in the CUDA distribution.
            if (device == LlmExecutionDevice.Cuda)
            {
                config.AppendProvider("cuda");
                config.SetProviderOption("cuda", "device_id", cudaDeviceId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            var model = new Model(config);
            try { return new(model, new Tokenizer(model)); }
            catch { model.Dispose(); throw; }
    }

    private LlmBackendOutput GenerateCore(LocalModelDescriptor descriptor, string prompt, LlmExecutionDevice device,
        LlmGenerationOptions options, CancellationToken cancellationToken)
    {
        var phase = "Initialization";
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Utils.DisableTelemetryEvents();
            Microsoft.ML.OnnxRuntime.OrtEnv.Instance().DisableTelemetryEvents();
            var load = Stopwatch.StartNew();
            // One model total across CPU/CUDA. Asset SHA is validated per call or under request-lifetime read locks.
            // Only immutable model/tokenizer assets survive; generator/KV/grammar cursor never do.
            var retain = (device == LlmExecutionDevice.Cuda ? retainGpuModel : retainCpuModel) && profilingDirectory is null &&
                !string.IsNullOrEmpty(descriptor.AssetManifestHash);
            var key = (descriptor, device, options.CpuThreads);
            var reused = retain && cached is not null && cachedKey == key;
            if (!reused) ReleaseCachedModel();
            using var transient = retain ? null : LoadModel(descriptor, device, options);
            if (retain && !reused) { cached = LoadModel(descriptor, device, options); cachedKey = key; }
            var session = cached ?? transient!;
            var model = session.Model;
            var tokenizer = session.Tokenizer;
            var loadTime = load.Elapsed;
            cancellationToken.ThrowIfCancellationRequested();
            phase = "Generation";
            var phaseWatch = Stopwatch.StartNew();
            using var input = tokenizer.Encode(prompt);
            var inputCount = input[0].Length;
            if (inputCount > options.MaxInputTokens || inputCount + options.MaxNewTokens > descriptor.ContextLength)
                throw new LlmException("PromptTooLong", "토큰화된 입력 또는 요청한 출력이 허용 문맥 길이를 넘습니다.");
            var tokenizationTime = phaseWatch.Elapsed;
            phaseWatch.Restart();
            using var parameters = new GeneratorParams(model);
            parameters.SetSearchOption("max_length", inputCount + options.MaxNewTokens);
            parameters.SetSearchOption("do_sample", false);
            // Constrain syntax during decoding; IDs/source claims still require the existing validator.
            // No repair or unconstrained retry.
            // Native grammar errors propagate; GPU fallback receives the identical schema.
            if (options.JsonSchema is not null)
                parameters.SetGuidance("json_schema", options.JsonSchema, enableFFTokens: guidanceFastForward);
            using var generator = new Generator(model, parameters);
            var setupTime = phaseWatch.Elapsed;
            var generation = Stopwatch.StartNew();
            phaseWatch.Restart();
            generator.AppendTokenSequences(input);
            var prefillTime = phaseWatch.Elapsed;
            phaseWatch.Restart();
            var steps = 0;
            while (!generator.IsDone())
            {
                cancellationToken.ThrowIfCancellationRequested();
                generator.GenerateNextToken();
                steps++;
            }
            cancellationToken.ThrowIfCancellationRequested();
            var tokenGenerationTime = phaseWatch.Elapsed;
            phaseWatch.Restart();
            var tokens = generator.GetSequence(0).Slice(inputCount).ToArray();
            var text = tokenizer.Decode(tokens);
            return new LlmBackendOutput(text, inputCount, tokens.Length, tokens.Length >= options.MaxNewTokens, loadTime, generation.Elapsed)
            { Timing = new(tokenizationTime, setupTime, prefillTime, tokenGenerationTime, phaseWatch.Elapsed, steps) { ModelReused = reused } };
        }
        catch (OperationCanceledException) { throw; }
        catch (LlmException) { throw; }
        catch (Exception ex) when (ex is OnnxRuntimeGenAIException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { throw new LlmBackendException(phase + "Failed", ex); }
    }
}

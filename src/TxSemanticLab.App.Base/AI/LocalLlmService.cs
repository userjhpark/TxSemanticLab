using System.Diagnostics;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.AI;

public sealed class LocalLlmService : ILlmService
{
    private readonly ILocalModelCatalog catalog;
    private readonly ILlmBackend backend;
    private readonly LlmGenerationOptions limits;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly AsyncLocal<QueryGenerationScope?> queryGeneration = new();
    public LocalLlmService(ILocalModelCatalog catalog, ILlmBackend backend, LlmGenerationOptions? limits = null)
    {
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
        this.limits = limits ?? new LlmGenerationOptions();
    }

    // Explicit request lifetime; direct standalone calls retain full-per-call validation.
    public IDisposable? BeginModelValidationScope() => (catalog as LocalModelCatalog)?.BeginValidationScope();

    // A CUDA initialization failure applies only to this question and the verified model.
    public IDisposable BeginQueryScope()
    {
        var previous = queryGeneration.Value;
        var scope = new QueryGenerationScope(BeginModelValidationScope(), () => queryGeneration.Value = previous);
        queryGeneration.Value = scope;
        return scope;
    }

    private sealed class QueryGenerationScope(IDisposable? validation, Action restore) : IDisposable
    {
        internal Dictionary<LocalModelDescriptor, LlmBackendException> CudaInitializationFailures { get; } = new();
        internal ModelPreparation? Preparation { get; set; }

        public void Dispose()
        {
            try { validation?.Dispose(); }
            finally { restore(); }
        }
    }

    // Only the desktop catalog can prepare a model while its document retrieval is running.
    // This reads and locks the assets, but never launches a worker or loads a model.
    internal IAsyncDisposable? PrepareModel(LlmModel model, CancellationToken token)
    {
        if (catalog is not LocalModelCatalog { SupportsQuestionPreparation: true } || queryGeneration.Value is not { } scope)
            return null;
        var preparation = new ModelPreparation(catalog, model, token);
        scope.Preparation = preparation;
        return preparation;
    }

    private sealed class ModelPreparation : IAsyncDisposable
    {
        private readonly CancellationTokenSource cancellation;
        internal LlmModel Model { get; }
        internal Task<(LocalModelDescriptor Descriptor, TimeSpan Elapsed)> Result { get; }

        internal ModelPreparation(ILocalModelCatalog catalog, LlmModel model, CancellationToken token)
        {
            Model = model;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var validationToken = cancellation.Token;
            Result = Task.Run(async () =>
            {
                var watch = Stopwatch.StartNew();
                var descriptor = await catalog.ResolveAsync(model, validationToken).ConfigureAwait(false);
                return (descriptor, watch.Elapsed);
            }, validationToken);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await cancellation.CancelAsync().ConfigureAwait(false);
                await Result.ConfigureAwait(false);
            }
            // A validation error reaches generation through Result. Queries that never
            // generate an answer merely observe and release the unused preparation.
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
            finally { cancellation.Dispose(); }
        }
    }

    public async Task<string> GenerateAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default) =>
        (await GenerateDetailedAsync(prompt, options, cancellationToken).ConfigureAwait(false)).Text;

    public Task<LlmGenerationResult> GenerateDetailedAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default) =>
        GenerateCoreAsync(prompt, options, limits, cancellationToken);

    public Task<LlmGenerationResult> GenerateJsonAsync(string prompt, AppSettings options, string schema, CancellationToken cancellationToken = default) =>
        GenerateCoreAsync(prompt, options, limits.WithJsonSchema(schema), cancellationToken);

    private async Task<LlmGenerationResult> GenerateCoreAsync(string prompt, AppSettings options, LlmGenerationOptions generationOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 16000 || prompt.Contains("<|", StringComparison.Ordinal))
            throw new LlmException("InvalidPrompt", "비어 있지 않은 일반 텍스트 입력이 필요합니다. 예약 채팅 토큰은 입력할 수 없습니다.");
        var watch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(generationOptions.Timeout);
        var token = timeout.Token;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var scope = queryGeneration.Value;
            var catalogWatch = Stopwatch.StartNew();
            LocalModelDescriptor model;
            TimeSpan catalogTime;
            if (scope?.Preparation is { } preparation && preparation.Model == options.Model)
            {
                scope.Preparation = null;
                (model, catalogTime) = await preparation.Result.WaitAsync(token).ConfigureAwait(false);
            }
            else
            {
                model = await catalog.ResolveAsync(options.Model, token).ConfigureAwait(false);
                catalogTime = catalogWatch.Elapsed;
            }
            var formatted = FormatPrompt(prompt, options.Model);
            var device = options.Device == DevicePolicy.Cpu ? LlmExecutionDevice.Cpu : LlmExecutionDevice.Cuda;
            LlmBackendOutput output;
            var failures = scope?.CudaInitializationFailures;
            var gpuFailure = device == LlmExecutionDevice.Cuda ? failures?.GetValueOrDefault(model) : null;
            if (gpuFailure is not null) device = LlmExecutionDevice.Cpu;
            var backendWatch = Stopwatch.StartNew();
            try { output = await Task.Run(() => backend.Generate(model, formatted, device, generationOptions, token), token).ConfigureAwait(false); }
            catch (LlmBackendException) when (token.IsCancellationRequested)
            {
                token.ThrowIfCancellationRequested();
                throw;
            }
            catch (LlmBackendException ex) when (device == LlmExecutionDevice.Cuda && !token.IsCancellationRequested)
            {
                gpuFailure = ex;
                if (ex.Code == "InitializationFailed" && failures is not null) failures[model] = ex;
                device = LlmExecutionDevice.Cpu;
                try { output = await Task.Run(() => backend.Generate(model, formatted, device, generationOptions, token), token).ConfigureAwait(false); }
                catch (LlmBackendException cpu) { throw CpuFallbackFailed(ex, cpu); }
            }
            catch (LlmBackendException ex) when (gpuFailure is not null) { throw CpuFallbackFailed(gpuFailure, ex); }
            catch (LlmBackendException ex) { throw new LlmException("CpuInferenceFailed", "CPU 추론에 실패했습니다.", ex); }
            var backendTime = backendWatch.Elapsed;
            token.ThrowIfCancellationRequested();
            var answer = VisibleAnswer(output.Text);
            if (string.IsNullOrWhiteSpace(answer)) throw new LlmException("NoVisibleAnswer", "보이는 답변을 생성하지 못했습니다. 토큰 제한 또는 모델 형식을 확인하세요.");
            return new LlmGenerationResult(answer, model.Model, model.Repository, model.Revision, model.ConfigurationHash,
                options.Device, device, device == LlmExecutionDevice.Cpu ? "CPUExecutionProvider" : "CUDAExecutionProvider",
                gpuFailure is not null, gpuFailure is null ? null : "GpuAttemptFailed:" + gpuFailure.Code, output.InputTokens, output.GeneratedTokens,
                output.ReachedTokenLimit ? "TokenLimit" : "EndOfSequence", watch.Elapsed, output.ModelLoadTime, output.GenerationTime)
            { ResponseFormat = generationOptions.JsonSchema is null ? "Unconstrained" : "JsonSchema",
                CatalogTime = catalogTime, BackendWallTime = backendTime, BackendTiming = output.Timing };
        }
        finally { gate.Release(); }
    }

    private static LlmException CpuFallbackFailed(LlmBackendException gpu, LlmBackendException cpu) =>
        new("CpuFallbackFailed", "GPU 시도와 CPU 대체 추론이 모두 실패했습니다.", new AggregateException(gpu, cpu));

    public static string FormatPrompt(string prompt, LlmModel model) => model switch
    {
        LlmModel.Qwen3 => "<|im_start|>system\nYou are a helpful assistant. Respond briefly.<|im_end|>\n<|im_start|>user\n" + prompt +
            "<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n",
        LlmModel.Phi4Mini => "<|system|>\nYou are a helpful assistant. Respond briefly.<|end|>\n<|user|>\n" + prompt + "<|end|>\n<|assistant|>\n",
        _ => throw new ArgumentOutOfRangeException(nameof(model))
    };

    internal static string VisibleAnswer(string text)
    {
        var answer = Regex.Replace(text, @"<think>.*?</think>", "", RegexOptions.Singleline);
        var incompleteThought = answer.IndexOf("<think>", StringComparison.Ordinal);
        if (incompleteThought >= 0) answer = answer[..incompleteThought];
        foreach (var marker in new[] { "<|im_end|>", "<|end|>", "<|endoftext|>", "<|im_start|>", "<|user|>", "<|assistant|>" })
        {
            var at = answer.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0) answer = answer[..at];
        }
        return answer.Trim();
    }
}

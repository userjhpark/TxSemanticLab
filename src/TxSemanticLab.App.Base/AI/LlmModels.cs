using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.AI;

public enum LlmExecutionDevice { Cpu, Cuda }
public sealed class LlmException : Exception
{
    public LlmException(string code, string message, Exception? innerException = null) : base(message, innerException) => Code = code;
    public string Code { get; }
}
public sealed class LlmBackendException : Exception
{
    public LlmBackendException(string code, Exception innerException) : base("로컬 추론 엔진에서 오류가 발생했습니다.", innerException) => Code = code;
    public string Code { get; }
}
public sealed class LlmGenerationOptions
{
    public LlmGenerationOptions(int maxNewTokens = 64, int maxInputTokens = 1024, int cpuThreads = 4, TimeSpan? timeout = null)
    {
        if (maxNewTokens is < 1 or > 512 || maxInputTokens is < 1 or > 4096 || cpuThreads is < 1 or > 16)
            throw new ArgumentOutOfRangeException(nameof(maxNewTokens));
        MaxNewTokens = maxNewTokens; MaxInputTokens = maxInputTokens; CpuThreads = cpuThreads;
        Timeout = timeout ?? TimeSpan.FromMinutes(2);
        if (Timeout <= TimeSpan.Zero || Timeout > TimeSpan.FromMinutes(10)) throw new ArgumentOutOfRangeException(nameof(timeout));
    }
    public int MaxNewTokens { get; }
    public int MaxInputTokens { get; }
    public int CpuThreads { get; }
    public TimeSpan Timeout { get; }
    public string? JsonSchema { get; private init; }

    public LlmGenerationOptions WithJsonSchema(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        using var parsed = System.Text.Json.JsonDocument.Parse(schema);
        if (parsed.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
            throw new ArgumentException("JSON schema must be an object.", nameof(schema));
        return new(MaxNewTokens, MaxInputTokens, CpuThreads, Timeout) { JsonSchema = schema };
    }
}
public sealed record LocalModelDescriptor(LlmModel Model, string Directory, string Repository, string Revision,
    string ModelType, int ContextLength, string ConfigurationHash, long TotalBytes)
{
    public string AssetManifestHash { get; init; } = "";
}
public sealed record ModelSourceManifest(string Repository, string Revision, string VariantPath, IReadOnlyList<ModelAsset> Files);
public sealed record ModelAsset(string Path, long Bytes, string Sha256);
public sealed record LlmBackendOutput(string Text, int InputTokens, int GeneratedTokens, bool ReachedTokenLimit,
    TimeSpan ModelLoadTime, TimeSpan GenerationTime)
{
    public LlmBackendTiming? Timing { get; init; }
}
public sealed record LlmBackendTiming(TimeSpan TokenizationTime, TimeSpan GeneratorSetupTime,
    TimeSpan PrefillTime, TimeSpan TokenGenerationTime, TimeSpan DecodeTime, int GenerationSteps)
{
    public bool ModelReused { get; init; }
}
public sealed record LlmGenerationResult(string Text, LlmModel Model, string Repository, string Revision,
    string ConfigurationHash, DevicePolicy RequestedDevice, LlmExecutionDevice Device, string ExecutionProvider,
    bool CpuFallback, string? FallbackReason, int InputTokens, int GeneratedTokens, string StopReason,
    TimeSpan TotalTime, TimeSpan ModelLoadTime, TimeSpan GenerationTime)
{
    public string ResponseFormat { get; init; } = "Unconstrained";
    public TimeSpan CatalogTime { get; init; }
    public TimeSpan BackendWallTime { get; init; }
    public LlmBackendTiming? BackendTiming { get; init; }
}

public interface ILocalModelCatalog
{
    Task<LocalModelDescriptor> ResolveAsync(LlmModel model, CancellationToken cancellationToken = default);
}
public interface ILlmBackend
{
    LlmBackendOutput Generate(LocalModelDescriptor model, string prompt, LlmExecutionDevice device,
        LlmGenerationOptions options, CancellationToken cancellationToken);
}

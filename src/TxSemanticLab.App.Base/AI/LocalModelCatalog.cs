using System.Text.Json;
using System.Buffers;
using System.Security.Cryptography;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.AI;

public sealed partial class LocalModelCatalog : ILocalModelCatalog, IDisposable
{
    private readonly string root;
    private readonly Lazy<RetainedValidation?>? retained;
    private readonly object lifetime = new();
    private bool disposed;
    public LocalModelCatalog(string root, bool retainVerifiedModels = false)
    {
        this.root = Path.GetFullPath(root);
        if (this.root.StartsWith(@"\\", StringComparison.Ordinal)) throw new LlmException("LocalModelsOnly", "로컬 모델 폴더를 지정하세요.");
        if (retainVerifiedModels && OperatingSystem.IsWindows())
            retained = new(() => RetainedValidation.TryOpen(this.root));
    }

    internal bool SupportsQuestionPreparation => retained is not null;

    public async Task<LocalModelDescriptor> ResolveAsync(LlmModel model, CancellationToken cancellationToken = default)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Model.Catalog");
        RetainedValidation? locked;
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            locked = validationScope.Value is not null && !cancellationToken.IsCancellationRequested ? retained?.Value : null;
        }
        if (locked is not null)
        {
            locked.CheckPath();
            return await locked.Models.ResolveAsync(model, path => ResolveUncachedAsync(model, path, cancellationToken),
                locked.Root, cancellationToken).ConfigureAwait(false);
        }
        return validationScope.Value is { } scope
            ? await scope.ResolveAsync(model, path => ResolveUncachedAsync(model, path, cancellationToken), root, cancellationToken).ConfigureAwait(false)
            : await ResolveUncachedAsync(model, ModelDirectory(root, model), cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        RetainedValidation? locked;
        lock (lifetime)
        {
            if (disposed) return;
            disposed = true;
            locked = retained?.IsValueCreated == true ? retained.Value : null;
        }
        locked?.Dispose();
    }

    private static string ModelDirectory(string root, LlmModel model) => Path.Combine(root,
        model switch { LlmModel.Qwen3 => "Qwen3-1.7B", LlmModel.Phi4Mini => "Phi4Mini", _ => throw new ArgumentOutOfRangeException(nameof(model)) });

    private async Task<LocalModelDescriptor> ResolveUncachedAsync(LlmModel model, string directory, CancellationToken cancellationToken)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Model.FullValidation");
        try
        {
            var manifestText = await File.ReadAllTextAsync(Path.Combine(directory, "source-manifest.json"), cancellationToken).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<ModelSourceManifest>(manifestText);
            if (manifest is null || string.IsNullOrWhiteSpace(manifest.Repository) || string.IsNullOrWhiteSpace(manifest.Revision) ||
                manifest.Files is null || manifest.Files.Count == 0 || manifest.Files.Select(f => f.Path).Distinct().Count() != manifest.Files.Count)
                throw new LlmException("InvalidModelManifest", "모델 출처 메타데이터가 올바르지 않습니다.");
            foreach (var required in new[] { "genai_config.json", "model.onnx", "model.onnx.data", "tokenizer.json" })
                if (!manifest.Files.Any(f => f.Path == required)) throw new LlmException("IncompleteModel", "GenAI 설정·가중치·토크나이저 파일이 필요합니다.");
            foreach (var asset in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(asset.Path) || asset.Path != Path.GetFileName(asset.Path) || asset.Path.Contains('\\') || asset.Path.Contains('/') ||
                    asset.Path.Contains(':') || asset.Path is "." or "..") throw new LlmException("InvalidModelAsset", "모델 파일 경로가 폴더 밖을 가리킵니다.");
                var path = Path.Combine(directory, asset.Path);
                if (!File.Exists(path) || new FileInfo(path).Length != asset.Bytes ||
                    !string.Equals(await HashAssetAsync(path, cancellationToken).ConfigureAwait(false), asset.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new LlmException("ModelIntegrityFailed", "모델 파일 크기 또는 SHA-256이 출처 메타데이터와 다릅니다.");
            }
            using var config = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "genai_config.json"), cancellationToken).ConfigureAwait(false));
            var definition = config.RootElement.GetProperty("model");
            var type = definition.GetProperty("type").GetString();
            if (type != (model == LlmModel.Qwen3 ? "qwen3" : "phi3")) throw new LlmException("ModelTypeMismatch", "선택한 모델과 GenAI 모델 형식이 다릅니다.");
            if (definition.GetProperty("decoder").GetProperty("filename").GetString() != "model.onnx")
                throw new LlmException("UnsupportedModelLayout", "이 구현은 단일 model.onnx 디코더 배치를 지원합니다.");
            var context = definition.GetProperty("context_length").GetInt32();
            if (context < 16) throw new LlmException("InvalidModelConfiguration", "모델 문맥 길이가 올바르지 않습니다.");
            return new LocalModelDescriptor(model, directory, manifest.Repository, manifest.Revision, type!, context,
                manifest.Files.Single(f => f.Path == "genai_config.json").Sha256, manifest.Files.Sum(f => f.Bytes))
            { AssetManifestHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(manifestText))) };
        }
        catch (OperationCanceledException) { throw; }
        catch (LlmException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new LlmException("ModelNotReady", "완전한 로컬 GenAI 모델과 source-manifest.json을 준비하세요. 자동 다운로드는 하지 않습니다.", ex); }
    }

    private static async Task<string> HashAssetAsync(string path, CancellationToken cancellationToken)
    {
        // Feed the same full SHA-256 with larger sequential reads for multi-gigabyte weights.
        const int readSize = 4 * 1024 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(readSize);
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int count;
            while ((count = await stream.ReadAsync(buffer.AsMemory(0, readSize), cancellationToken).ConfigureAwait(false)) != 0)
                hash.AppendData(buffer, 0, count);
            cancellationToken.ThrowIfCancellationRequested();
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}

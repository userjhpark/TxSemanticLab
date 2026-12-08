using Microsoft.Win32.SafeHandles;
using System.Text.Json;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.AI;

public sealed partial class LocalModelCatalog
{
    private readonly AsyncLocal<ValidationScope?> validationScope = new();

    // Windows sharing locks deny writes/deletes, including same-size edits and timestamp-preserving replacements.
    // Other operating systems keep the original full-per-call validation; no metadata-only cache is used.
    public IDisposable? BeginValidationScope()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var previous = validationScope.Value;
        var scope = new ValidationScope(() => validationScope.Value = previous);
        validationScope.Value = scope;
        return scope;
    }

    private sealed class ValidationScope(Action restore, bool retainPaths = false) : IDisposable
    {
        private readonly Dictionary<LlmModel, (LocalModelDescriptor Model, List<IDisposable> Handles)> models = new();
        private readonly SemaphoreSlim gate = new(1, 1);
        private bool disposed;

        internal async Task<LocalModelDescriptor> ResolveAsync(LlmModel model, Func<string, Task<LocalModelDescriptor>> resolve, string root, CancellationToken token)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                if (models.TryGetValue(model, out var verified))
                {
                    if (retainPaths)
                        foreach (var item in verified.Handles)
                            CheckDirectPath(item is SafeFileHandle directoryHandle ? directoryHandle : ((FileStream)item).SafeFileHandle);
                    using var reused = Query.QueryPerformanceTrace.Start(retainPaths ? "Model.LockedValidationReuse" : "Model.ValidationReuse");
                    return verified.Model;
                }
                var handles = new List<IDisposable>();
                try
                {
                    var directory = ModelDirectory(root, model);
                    if (retainPaths) handles.Add(OpenLockedPath(directory, directory: true));
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        throw new LlmException("ModelValidationLockFailed", "모델 검증 재사용에는 실제 로컬 모델 폴더가 필요합니다.");
                    var manifest = Hold(Path.Combine(directory, "source-manifest.json"));
                    using var reader = new StreamReader(manifest, leaveOpen: true);
                    var text = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                    var source = JsonSerializer.Deserialize<ModelSourceManifest>(text);
                    if (source?.Files is null || source.Files.Count == 0)
                        throw new LlmException("InvalidModelManifest", "모델 출처 메타데이터가 올바르지 않습니다.");
                    foreach (var asset in source.Files)
                    {
                        token.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(asset.Path) || asset.Path != Path.GetFileName(asset.Path) || asset.Path.Contains('\\') || asset.Path.Contains('/') || asset.Path.Contains(':') || asset.Path is "." or "..")
                            throw new LlmException("InvalidModelAsset", "모델 파일 경로가 폴더 밖을 가리킵니다.");
                        Hold(Path.Combine(directory, asset.Path));
                    }
                    // Original manifest, family/layout, size and full SHA validation remains authoritative.
                    var descriptor = await resolve(directory).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    models.Add(model, (descriptor, handles));
                    return descriptor;
                }
                catch
                {
                    foreach (var handle in handles) handle.Dispose();
                    throw;
                }

                FileStream Hold(string path)
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new LlmException("ModelValidationLockFailed", "검증 중 모델 파일 경로 변경을 허용하지 않습니다.");
                    var handle = retainPaths
                        ? new FileStream(OpenLockedPath(path, directory: false), FileAccess.Read)
                        : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    handles.Add(handle);
                    return handle;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { throw new LlmException("ModelNotReady", "모델 파일을 변경 방지 상태로 검증하지 못했습니다.", ex); }
            finally { gate.Release(); }
        }

        public void Dispose()
        {
            gate.Wait();
            try
            {
                if (disposed) return;
                disposed = true;
                foreach (var value in models.Values)
                    foreach (var handle in value.Handles) handle.Dispose();
                models.Clear();
                restore();
            }
            finally { gate.Release(); }
        }
    }
}

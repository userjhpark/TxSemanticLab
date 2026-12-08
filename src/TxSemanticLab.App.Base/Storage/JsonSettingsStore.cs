using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Storage;

public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private readonly string filePath;
    private readonly SemaphoreSlim gate = new(1, 1);

    public JsonSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        this.filePath = Path.GetFullPath(filePath);
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SettingsDocument? document;
            try
            {
                await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 4096, FileOptions.Asynchronous);
                document = await JsonSerializer.DeserializeAsync<SettingsDocument>(stream, JsonOptions,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException) { return new AppSettings(); }
            catch (DirectoryNotFoundException) { return new AppSettings(); }

            if (document is null || document.SchemaVersion != 1)
                throw new JsonException("지원하지 않는 설정 형식입니다.");
            return new AppSettings(document.Model, document.Device, document.Search);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new SettingsStorageException("설정을 읽지 못했습니다. 기존 파일은 변경하지 않았습니다.", ex);
        }
        finally { gate.Release(); }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporaryPath = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            temporaryPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                var document = new SettingsDocument
                {
                    SchemaVersion = 1, Model = settings.Model, Device = settings.Device, Search = settings.Search
                };
                await JsonSerializer.SerializeAsync(stream, document, JsonOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Same-directory replacement keeps the previous complete file until commit.
            if (File.Exists(filePath)) File.Replace(temporaryPath, filePath, null);
            else File.Move(temporaryPath, filePath);
            temporaryPath = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsStorageException("설정을 저장하지 못했습니다.", ex);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try { File.Delete(temporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            gate.Release();
        }
    }

    private sealed class SettingsDocument
    {
        public required int SchemaVersion { get; init; }
        public required LlmModel Model { get; init; }
        public required DevicePolicy Device { get; init; }
        public required SearchEngine Search { get; init; }
    }
}

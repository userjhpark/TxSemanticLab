using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Settings;

[TestClass]
public sealed class JsonSettingsStoreTests
{
    private string directory = null!;
    private string filePath = null!;

    [TestInitialize]
    public void Initialize()
    {
        directory = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        filePath = Path.Combine(directory, "Config", "settings.json");
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [TestMethod]
    public async Task MissingFile_ReturnsDefaults_WithoutCreatingDirectory()
    {
        var settings = await new JsonSettingsStore(filePath).LoadAsync();
        Assert.AreEqual(LlmModel.Qwen3, settings.Model);
        Assert.AreEqual(DevicePolicy.Cpu, settings.Device);
        Assert.AreEqual(SearchEngine.SQLite, settings.Search);
        Assert.IsFalse(Directory.Exists(directory));
    }

    [TestMethod]
    public async Task SaveAndReload_PreservesAllOptions_AcrossInstancesAndReplacement()
    {
        var writer = new JsonSettingsStore(filePath);
        await writer.SaveAsync(new AppSettings());
        await writer.SaveAsync(new AppSettings(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred, SearchEngine.Lucene));

        var loaded = await new JsonSettingsStore(filePath).LoadAsync();
        Assert.AreEqual(LlmModel.Phi4Mini, loaded.Model);
        Assert.AreEqual(DevicePolicy.GpuPreferred, loaded.Device);
        Assert.AreEqual(SearchEngine.Lucene, loaded.Search);
        StringAssert.Contains(await File.ReadAllTextAsync(filePath), "Phi4Mini");
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(filePath)!, "*.tmp"));
    }

    [TestMethod]
    [DataRow("{broken")]
    [DataRow("null")]
    [DataRow("{}")]
    [DataRow("{\"SchemaVersion\":2,\"Model\":\"Qwen3\",\"Device\":\"Cpu\",\"Search\":\"SQLite\"}")]
    [DataRow("{\"SchemaVersion\":1,\"Model\":\"Unknown\",\"Device\":\"Cpu\",\"Search\":\"SQLite\"}")]
    [DataRow("{\"SchemaVersion\":1,\"Model\":99,\"Device\":\"Cpu\",\"Search\":\"SQLite\"}")]
    [DataRow("{\"SchemaVersion\":1,\"Model\":\"Qwen3\",\"Device\":\"Cpu\"}")]
    [DataRow("{\"SchemaVersion\":1,\"Model\":\"Qwen3\",\"Device\":\"Cpu\",\"Search\":\"SQLite\",\"Typo\":true}")]
    public async Task InvalidFile_ReportsFailure_AndPreservesOriginal(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        await File.WriteAllTextAsync(filePath, content);
        await Assert.ThrowsExactlyAsync<SettingsStorageException>(() => new JsonSettingsStore(filePath).LoadAsync());
        Assert.AreEqual(content, await File.ReadAllTextAsync(filePath));
    }

    [TestMethod]
    public async Task CancelledOperations_PropagateCancellation_WithoutChangingFile()
    {
        var store = new JsonSettingsStore(filePath);
        await store.SaveAsync(new AppSettings());
        var original = await File.ReadAllTextAsync(filePath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => store.LoadAsync(cancellation.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => store.SaveAsync(
            new AppSettings(LlmModel.Phi4Mini), cancellation.Token));
        Assert.AreEqual(original, await File.ReadAllTextAsync(filePath));
    }

    [TestMethod]
    public async Task FailedReplacement_PreservesPreviousSettings_AndRemovesTemporaryFile()
    {
        var store = new JsonSettingsStore(filePath);
        await store.SaveAsync(new AppSettings());
        var original = await File.ReadAllTextAsync(filePath);
        using (var locked = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsExactlyAsync<SettingsStorageException>(() => store.SaveAsync(
                new AppSettings(LlmModel.Phi4Mini)));
        }
        Assert.AreEqual(original, await File.ReadAllTextAsync(filePath));
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(filePath)!, "*.tmp"));
    }

    [TestMethod]
    public async Task UnreadablePath_ReportsFailure_InsteadOfSilentlyUsingDefaults()
    {
        Directory.CreateDirectory(filePath);
        await Assert.ThrowsExactlyAsync<SettingsStorageException>(() => new JsonSettingsStore(filePath).LoadAsync());
    }

    [TestMethod]
    public async Task ConcurrentSaves_OnOneStore_LeaveACompleteReadableFile()
    {
        var store = new JsonSettingsStore(filePath);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => store.SaveAsync(
            new AppSettings(i % 2 == 0 ? LlmModel.Qwen3 : LlmModel.Phi4Mini))));
        var loaded = await new JsonSettingsStore(filePath).LoadAsync();
        Assert.IsTrue(Enum.IsDefined(loaded.Model));
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(filePath)!, "*.tmp"));
    }

    [TestMethod]
    public async Task CompositionRoot_WiresRealSettingsStore_ToStartupService()
    {
        var services = ApplicationServices.CreateDefault(filePath);
        await services.SettingsStore.SaveAsync(new AppSettings(LlmModel.Phi4Mini));
        Assert.AreEqual(LlmModel.Phi4Mini, (await services.Startup.LoadOptionsAsync()).Model);
    }
}

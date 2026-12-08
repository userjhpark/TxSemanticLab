using System.Diagnostics;
using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass, DoNotParallelize]
public sealed class LocalModelCatalogTests
{
    [TestMethod]
    public async Task SameSizeWeightReplacement_WithUpdatedManifest_ChangesReuseIdentity()
    {
        var catalog = new LocalModelCatalog(root);
        var before = await catalog.ResolveAsync(LlmModel.Qwen3);
        var path = Path.Combine(folder, "model.onnx");
        var text = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, text.Replace("Synthetic", "SYnthetic", StringComparison.Ordinal));
        await SetConfiguration("qwen3");
        var after = await catalog.ResolveAsync(LlmModel.Qwen3);
        Assert.AreEqual(before.TotalBytes, after.TotalBytes);
        Assert.AreEqual(before.ConfigurationHash, after.ConfigurationHash);
        Assert.AreNotEqual(before.AssetManifestHash, after.AssetManifestHash);
    }

    private string root = null!;
    private string folder = null!;
    [TestInitialize]
    public async Task Initialize()
    {
        root = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        folder = Path.Combine(root, "Qwen3-1.7B");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "model.onnx"), "Synthetic bytes: not an executable model");
        await File.WriteAllTextAsync(Path.Combine(folder, "model.onnx.data"), "Synthetic weights only");
        await File.WriteAllTextAsync(Path.Combine(folder, "tokenizer.json"), "{}");
        await SetConfiguration("qwen3");
    }
    [TestCleanup]
    public void Cleanup() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private async Task SetConfiguration(string type)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "genai_config.json"), JsonSerializer.Serialize(new
        {
            model = new { type, context_length = 1024, decoder = new { filename = "model.onnx" } }
        }));
        var assets = new List<ModelAsset>();
        foreach (var name in new[] { "model.onnx", "model.onnx.data", "tokenizer.json", "genai_config.json" })
        {
            var path = Path.Combine(folder, name);
            assets.Add(new ModelAsset(name, new FileInfo(path).Length, await DocumentHash.FileAsync(path)));
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "source-manifest.json"), JsonSerializer.Serialize(new ModelSourceManifest("synthetic", "synthetic-revision", "", assets)));
    }
    [TestMethod]
    public async Task ManifestLayoutAndHashes_AreVerified_WithoutClaimingFakeWeightsCanInfer()
    {
        var result = await new LocalModelCatalog(root).ResolveAsync(LlmModel.Qwen3);
        Assert.AreEqual("qwen3", result.ModelType);
        Assert.AreEqual("synthetic-revision", result.Revision);
        Assert.AreEqual(1024, result.ContextLength);
        await File.AppendAllTextAsync(Path.Combine(folder, "model.onnx.data"), "changed");
        Assert.AreEqual("ModelIntegrityFailed", (await Assert.ThrowsExactlyAsync<LlmException>(() => new LocalModelCatalog(root).ResolveAsync(LlmModel.Qwen3))).Code);
    }
    [TestMethod]
    public async Task WrongFamilyAndEscapingAssetPaths_AreRejected()
    {
        await SetConfiguration("phi3");
        Assert.AreEqual("ModelTypeMismatch", (await Assert.ThrowsExactlyAsync<LlmException>(() => new LocalModelCatalog(root).ResolveAsync(LlmModel.Qwen3))).Code);
        await SetConfiguration("qwen3");
        var path = Path.Combine(folder, "source-manifest.json");
        var manifest = JsonSerializer.Deserialize<ModelSourceManifest>(await File.ReadAllTextAsync(path))!;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(manifest with { Files = manifest.Files.Append(new ModelAsset("../outside", 1, "unknown")).ToArray() }));
        Assert.AreEqual("InvalidModelAsset", (await Assert.ThrowsExactlyAsync<LlmException>(() => new LocalModelCatalog(root).ResolveAsync(LlmModel.Qwen3))).Code);
    }
    [TestMethod]
    public async Task OrdinaryOnnxWithoutGenAiAssets_IsNotDeclaredCompatible()
    {
        var path = Path.Combine(folder, "source-manifest.json");
        var manifest = JsonSerializer.Deserialize<ModelSourceManifest>(await File.ReadAllTextAsync(path))!;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(manifest with { Files = manifest.Files.Where(f => f.Path != "genai_config.json").ToArray() }));
        Assert.AreEqual("IncompleteModel", (await Assert.ThrowsExactlyAsync<LlmException>(() => new LocalModelCatalog(root).ResolveAsync(LlmModel.Qwen3))).Code);
    }

    private static ActivityListener Listen(Action full, Action reused)
    {
        var listener=new ActivityListener
        {
            ShouldListenTo=s=>s.Name=="TxSemanticLab.QueryPerformance",
            Sample=(ref ActivityCreationOptions<ActivityContext> _)=>ActivitySamplingResult.AllData,
            ActivityStopped=a=>{if(a.OperationName=="Model.FullValidation")full();if(a.OperationName=="Model.ValidationReuse")reused();}
        };
        ActivitySource.AddActivityListener(listener);return listener;
    }

    [TestMethod]
    public async Task RequestScope_HashesOnce_LocksAllAssetsAndManifest_ThenReleasesThem()
    {
        var full=0;var reused=0;using var listener=Listen(()=>Interlocked.Increment(ref full),()=>Interlocked.Increment(ref reused));
        var catalog=new LocalModelCatalog(root);
        using(var scope=catalog.BeginValidationScope())
        {
            Assert.IsNotNull(scope);
            var first=await catalog.ResolveAsync(LlmModel.Qwen3);
            Assert.AreSame(first,await catalog.ResolveAsync(LlmModel.Qwen3));
            Assert.AreSame(first,await catalog.ResolveAsync(LlmModel.Qwen3));
            foreach(var name in new[]{"source-manifest.json","genai_config.json","model.onnx","model.onnx.data","tokenizer.json"})
            {
                var path=Path.Combine(folder,name);
                Assert.ThrowsExactly<IOException>(()=>File.Open(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite).Dispose());
                Assert.ThrowsExactly<IOException>(()=>File.Delete(path));
                Assert.ThrowsExactly<IOException>(()=>File.Move(path,path+".replacement"));
                Assert.IsNotEmpty(await File.ReadAllTextAsync(path));
            }
            Assert.AreEqual(1,full);Assert.AreEqual(2,reused);
        }
        // A new request must validate again; no cache survives scope disposal.
        using(var scope=catalog.BeginValidationScope())await catalog.ResolveAsync(LlmModel.Qwen3);
        Assert.AreEqual(2,full);
        await File.AppendAllTextAsync(Path.Combine(folder,"model.onnx.data"),"changed");
        Assert.AreEqual("ModelIntegrityFailed",(await Assert.ThrowsExactlyAsync<LlmException>(()=>catalog.ResolveAsync(LlmModel.Qwen3))).Code);
    }

    [TestMethod]
    public async Task ExistingWriterOrDirectoryReplacement_CannotBypassScopedValidation()
    {
        var catalog=new LocalModelCatalog(root);
        using(var scope=catalog.BeginValidationScope())
        {
            using(var writer=File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write,FileShare.ReadWrite))
                Assert.AreEqual("ModelNotReady",(await Assert.ThrowsExactlyAsync<LlmException>(()=>catalog.ResolveAsync(LlmModel.Qwen3))).Code);
            Assert.IsNotNull(await catalog.ResolveAsync(LlmModel.Qwen3));
            Assert.ThrowsExactly<IOException>(()=>Directory.Move(folder,folder+".replacement"));
        }
    }

    [TestMethod]
    public async Task SameSizeTimestampPreservedTamperAfterScope_IsRejected_UpdatedManifestChangesIdentity()
    {
        var catalog=new LocalModelCatalog(root);LocalModelDescriptor first;
        using(var scope=catalog.BeginValidationScope())first=await catalog.ResolveAsync(LlmModel.Qwen3);
        var path=Path.Combine(folder,"model.onnx.data");var stamp=File.GetLastWriteTimeUtc(path);var bytes=await File.ReadAllBytesAsync(path);bytes[0]^=1;
        await File.WriteAllBytesAsync(path,bytes);File.SetLastWriteTimeUtc(path,stamp);
        using(var scope=catalog.BeginValidationScope())Assert.AreEqual("ModelIntegrityFailed",(await Assert.ThrowsExactlyAsync<LlmException>(()=>catalog.ResolveAsync(LlmModel.Qwen3))).Code);
        await SetConfiguration("qwen3");
        using(var scope=catalog.BeginValidationScope())
        {
            var next=await catalog.ResolveAsync(LlmModel.Qwen3);Assert.AreNotEqual(first.AssetManifestHash,next.AssetManifestHash);Assert.AreEqual(first.TotalBytes,next.TotalBytes);
        }
    }

    [TestMethod]
    public async Task FailedScopedHashValidation_ReleasesLocks_AndDoesNotCacheFailureAsSuccess()
    {
        await File.AppendAllTextAsync(Path.Combine(folder,"model.onnx"),"changed");
        var catalog=new LocalModelCatalog(root);var full=0;using var listener=Listen(()=>full++,()=>{});
        using(var scope=catalog.BeginValidationScope())
        {
            for(var i=0;i<2;i++)
            {
                Assert.AreEqual("ModelIntegrityFailed",(await Assert.ThrowsExactlyAsync<LlmException>(()=>catalog.ResolveAsync(LlmModel.Qwen3))).Code);
                using var weights=File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write,FileShare.ReadWrite);
                using var manifest=File.Open(Path.Combine(folder,"source-manifest.json"),FileMode.Open,FileAccess.Write,FileShare.ReadWrite);
            }
        }
        Assert.AreEqual(2,full);
    }

    [TestMethod]
    public async Task QwenPhiSwitch_UsesSeparateLockedValidationAndReuseIdentity()
    {
        var phi=Path.Combine(root,"Phi4Mini");Directory.CreateDirectory(phi);
        foreach(var name in new[]{"model.onnx","model.onnx.data","tokenizer.json"})File.Copy(Path.Combine(folder,name),Path.Combine(phi,name));
        await File.WriteAllTextAsync(Path.Combine(phi,"genai_config.json"),JsonSerializer.Serialize(new{model=new{type="phi3",context_length=1024,decoder=new{filename="model.onnx"}}}));
        var assets=new List<ModelAsset>();foreach(var name in new[]{"genai_config.json","model.onnx","model.onnx.data","tokenizer.json"}){var path=Path.Combine(phi,name);assets.Add(new(name,new FileInfo(path).Length,await DocumentHash.FileAsync(path)));}
        await File.WriteAllTextAsync(Path.Combine(phi,"source-manifest.json"),JsonSerializer.Serialize(new ModelSourceManifest("synthetic-phi","synthetic-revision","",assets)));
        var full=0;var reused=0;using var listener=Listen(()=>full++,()=>reused++);var catalog=new LocalModelCatalog(root);
        using(var scope=catalog.BeginValidationScope())
        {
            var q=await catalog.ResolveAsync(LlmModel.Qwen3);var p=await catalog.ResolveAsync(LlmModel.Phi4Mini);var again=await catalog.ResolveAsync(LlmModel.Qwen3);
            Assert.AreEqual("phi3",p.ModelType);Assert.AreNotEqual(q.Directory,p.Directory);Assert.AreSame(q,again);Assert.AreEqual(2,full);Assert.AreEqual(1,reused);
        }
        using var unlocked=File.Open(Path.Combine(phi,"model.onnx"),FileMode.Open,FileAccess.Write);
    }

    [TestMethod]
    public async Task ParallelRequestScopes_AreIsolated_AndEachHashesItsOwnModel()
    {
        var full=0;var reused=0;using var listener=Listen(()=>Interlocked.Increment(ref full),()=>Interlocked.Increment(ref reused));var catalog=new LocalModelCatalog(root);
        await Task.WhenAll(Enumerable.Range(0,2).Select(async _=>
        {
            using var scope=catalog.BeginValidationScope();await catalog.ResolveAsync(LlmModel.Qwen3);await Task.Yield();await catalog.ResolveAsync(LlmModel.Qwen3);
        }));
        Assert.AreEqual(2,full);Assert.AreEqual(2,reused);
        using var unlocked=File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write);
    }

    [TestMethod]
    public async Task NestedScopes_RestoreOuterValidationAndKeepItsLocks()
    {
        var catalog=new LocalModelCatalog(root);var full=0;using var listener=Listen(()=>full++,()=>{});
        using(var outer=catalog.BeginValidationScope())
        {
            var q=await catalog.ResolveAsync(LlmModel.Qwen3);
            using(var inner=catalog.BeginValidationScope())await catalog.ResolveAsync(LlmModel.Qwen3);
            Assert.AreSame(q,await catalog.ResolveAsync(LlmModel.Qwen3));Assert.AreEqual(2,full);
            Assert.ThrowsExactly<IOException>(()=>File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write).Dispose());
        }
        using var unlocked=File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write);
    }

    [TestMethod]
    public async Task DesktopRetention_AcrossQuestions_KeepsFilesAndDirectoryLocked_AndRechecksAfterClose()
    {
        var full = 0;
        using var listener = Listen(() => Interlocked.Increment(ref full), () => { });
        var data = Path.Combine(folder, "model.onnx.data");
        var manifest = Path.Combine(folder, "source-manifest.json");
        var stamp = File.GetLastWriteTimeUtc(data);
        var bytes = await File.ReadAllBytesAsync(data);

        using (var desktop = new LocalModelCatalog(root, retainVerifiedModels: true))
        {
            LocalModelDescriptor first;
            using (desktop.BeginValidationScope())
                first = await desktop.ResolveAsync(LlmModel.Qwen3);
            Assert.ThrowsExactly<IOException>(() => File.Open(data, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());
            Assert.ThrowsExactly<IOException>(() => File.Move(manifest, manifest + ".replacement"));
            Assert.ThrowsExactly<IOException>(() => Directory.Move(root, root + ".replacement"));
            using (desktop.BeginValidationScope())
                Assert.AreSame(first, await desktop.ResolveAsync(LlmModel.Qwen3));
            Assert.AreEqual(1, full);
        }

        bytes[0] ^= 1;
        await File.WriteAllBytesAsync(data, bytes);
        File.SetLastWriteTimeUtc(data, stamp);
        using var next = new LocalModelCatalog(root, retainVerifiedModels: true);
        using var question = next.BeginValidationScope();
        Assert.AreEqual("ModelIntegrityFailed", (await Assert.ThrowsExactlyAsync<LlmException>(
            () => next.ResolveAsync(LlmModel.Qwen3))).Code);
    }


    [TestMethod]
    public async Task LargeAssetHash_IncludesTrailingPartialRead()
    {
        var assetPath = Path.Combine(folder, "model.onnx.data");
        var bytes = new byte[4 * 1024 * 1024 + 17];
        bytes[^1] = 29;
        await File.WriteAllBytesAsync(assetPath, bytes);
        await SetConfiguration("qwen3");
        using (var catalog = new LocalModelCatalog(root, retainVerifiedModels: true))
        using (catalog.BeginValidationScope())
            Assert.IsNotNull(await catalog.ResolveAsync(LlmModel.Qwen3));

        var stamp = File.GetLastWriteTimeUtc(assetPath);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(assetPath, bytes);
        File.SetLastWriteTimeUtc(assetPath, stamp);
        using var next = new LocalModelCatalog(root, retainVerifiedModels: true);
        using var question = next.BeginValidationScope();
        Assert.AreEqual("ModelIntegrityFailed", (await Assert.ThrowsExactlyAsync<LlmException>(
            () => next.ResolveAsync(LlmModel.Qwen3))).Code);
    }


    [TestMethod]
    public async Task CancelledResolve_DoesNotRetainFileLocksOrCreateSuccessfulCache()
    {
        var catalog=new LocalModelCatalog(root);using var cancel=new CancellationTokenSource();cancel.Cancel();
        using(var scope=catalog.BeginValidationScope())
        {
            await Assert.ThrowsExactlyAsync<TaskCanceledException>(()=>catalog.ResolveAsync(LlmModel.Qwen3,cancel.Token));
            using(var writable=File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write)){}
            Assert.IsNotNull(await catalog.ResolveAsync(LlmModel.Qwen3));
        }
        using var unlocked=File.Open(Path.Combine(folder,"model.onnx"),FileMode.Open,FileAccess.Write);
    }
}

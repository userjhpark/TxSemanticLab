using System.Diagnostics;
using System.Text.Json;

namespace TxSemanticLab.Test.Win.Presentation;

[TestClass]
[TestCategory("LocalUi")]
[DoNotParallelize]
public sealed class WinFormsIntegrationTests
{
    [TestMethod]
    public async Task TinyChatNativeWindow_VerifiesLayoutSettingsHistoryAndCancellation() => await Run(native: false);

    [TestMethod]
    [TestCategory("LocalLlm")]
    public async Task TinyChatHost_ActualOnnxCpuPipeline_WithResolvedAiAbstractions() => await Run(native: true);

    private static async Task Run(bool native)
    {
        var modelRoot = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        if (native && string.IsNullOrWhiteSpace(modelRoot)) Assert.Inconclusive("Opt-in local model root is required.");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "TxSemanticLab.sln"))) root = root.Parent;
        Assert.IsNotNull(root);
        var gpu = AppContext.BaseDirectory.Split(Path.DirectorySeparatorChar).Contains("cuda", StringComparer.OrdinalIgnoreCase);
        var configuration = AppContext.BaseDirectory.Contains("Debug", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
        var exe = Path.Combine(root.FullName, "src", "TxSemanticLab.App.Win", "bin", gpu ? "cuda" : "", configuration,
            "net10.0-windows", "TxSemanticLab.App.Win.exe");
        Assert.IsTrue(File.Exists(exe), "Build the complete solution before running UI integration tests.");
        VerificationBinaryCheck.AssertCurrentBackend(exe);
        var output = Path.Combine(root.FullName, "Data", "verification", "ui-stage09", (native ? "native-" : "ui-") + Guid.NewGuid().ToString("N"));
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = root.FullName, CreateNoWindow = true };
        start.ArgumentList.Add("--verify-ui"); start.ArgumentList.Add(output);
        if (native) { start.ArgumentList.Add("--model-root"); start.ArgumentList.Add(modelRoot!); }
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        var path = Path.Combine(output, "verification.json");
        Assert.IsTrue(File.Exists(path), "UI verification report was not produced.");
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var data = report.RootElement;
        Assert.IsTrue(data.GetProperty("Passed").GetBoolean(), data.TryGetProperty("Error", out var error) ? error.GetString() : "UI check failed");
        Assert.AreEqual(0, process.ExitCode);
        Assert.AreEqual("2.3.3.0", data.GetProperty("TinyChatVersion").GetString());
        Assert.AreEqual("10.7.0.0", data.GetProperty("AiAbstractionsVersion").GetString());
        Assert.AreEqual(native, data.GetProperty("NativePipeline").GetBoolean());
        Assert.IsFalse(data.GetProperty("PrivateDataUsed").GetBoolean());
        Assert.IsTrue(data.GetProperty("EvidenceNavigationImplemented").GetBoolean());
    }
}

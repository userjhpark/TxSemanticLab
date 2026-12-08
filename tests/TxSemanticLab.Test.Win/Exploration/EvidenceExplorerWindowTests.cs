using System.Diagnostics;
using System.Text.Json;

namespace TxSemanticLab.Test.Win.Exploration;

[TestClass]
[TestCategory("LocalUi")]
[DoNotParallelize]
public sealed class EvidenceExplorerWindowTests
{
    [TestMethod]
    public async Task SyntheticPdfiumMsaglWindow_VerifiesSourceClicksPagesGraphSparqlAndQuestionCopy() => await Run(false);

    [TestMethod]
    [TestCategory("LocalPdf")]
    public async Task PrivatePdf_ActualNativePagesAndApprovedGraph_AreCheckedWithoutScreenshot() => await Run(true);

    private static async Task Run(bool usePrivate)
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var referencePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_REFERENCE");
        if (usePrivate && (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(referencePath)))
            Assert.Inconclusive("Opt-in local PDF and independent page reference are required.");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "TxSemanticLab.sln"))) root = root.Parent;
        Assert.IsNotNull(root);
        var gpu = AppContext.BaseDirectory.Split(Path.DirectorySeparatorChar).Contains("cuda", StringComparer.OrdinalIgnoreCase);
        var configuration = AppContext.BaseDirectory.Contains("Debug", StringComparison.OrdinalIgnoreCase) ? "Debug" : "Release";
        var exe = Path.Combine(root.FullName, "src", "TxSemanticLab.App.Win", "bin", gpu ? "cuda" : "", configuration, "net10.0-windows", "TxSemanticLab.App.Win.exe");
        Assert.IsTrue(File.Exists(exe), "Build the entire solution before UI integration tests.");
        VerificationBinaryCheck.AssertCurrentBackend(exe);
        var output = Path.Combine(root.FullName, "Data", "verification", "explorer-stage10", (usePrivate ? "private-" : "synthetic-") + Guid.NewGuid().ToString("N"));
        var start = new ProcessStartInfo(exe) { WorkingDirectory = root.FullName, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--verify-explorer"); start.ArgumentList.Add(output);
        Documents.LocalPdfIntegrationTests.Reference? reference = null;
        if (usePrivate)
        {
            reference = JsonSerializer.Deserialize<Documents.LocalPdfIntegrationTests.Reference>(await File.ReadAllTextAsync(referencePath!))!;
            start.ArgumentList.Add("--pdf-path"); start.ArgumentList.Add(pdf!);
            start.ArgumentList.Add("--body-start"); start.ArgumentList.Add(reference.BodyStartPage.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); throw; }
        var path = Path.Combine(output, "verification.json");
        Assert.IsTrue(File.Exists(path), "PDFium/MSAGL verification report was not produced.");
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path)); var report = json.RootElement;
        Assert.IsTrue(report.GetProperty("Passed").GetBoolean(), report.TryGetProperty("Error", out var error) ? error.GetString() : "Explorer check failed");
        Assert.AreEqual(0, process.ExitCode);
        Assert.AreEqual(usePrivate, report.GetProperty("PrivateDataUsed").GetBoolean());
        Assert.IsFalse(report.GetProperty("PrivateScreenCaptured").GetBoolean());
        Assert.IsFalse(report.GetProperty("EvaluationStageStarted").GetBoolean());
        Assert.AreEqual("157.0.8100.0", report.GetProperty("PdfiumVersion").GetString());
        Assert.AreEqual("1.2.1", report.GetProperty("MsaglPackageVersion").GetString());
        if (usePrivate)
        {
            var article = reference!.Articles.Single(a => a.Scope == "main" && a.Number == "50");
            Assert.AreEqual(article.PageStart, report.GetProperty("TargetPage").GetInt32());
            Assert.AreEqual(article.PageEnd, report.GetProperty("SourceEndPage").GetInt32());
            Assert.IsTrue(string.Equals(reference.FileSha256, report.GetProperty("SnapshotFileHash").GetString(), StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(File.Exists(Path.Combine(output, "explorer-ui.png")));
        }
        else
        {
            Assert.AreEqual(25, report.GetProperty("NativePageCount").GetInt32());
            Assert.AreEqual(21, report.GetProperty("TargetPage").GetInt32());
            Assert.IsTrue(File.Exists(Path.Combine(output, "explorer-ui.png")));
        }
    }
}

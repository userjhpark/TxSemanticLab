using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
[TestCategory("LocalLlm")]
[TestCategory("LocalSelectionProbe")]
[DoNotParallelize]
public sealed class LocalSelectionProbeTests
{
    // Opt-in diagnostic replay only: logs rejected native outputs locally without adopting them.
    // No question IDs, answers or expected source spans enter application selection logic.
    [TestMethod]
    public async Task PhiSelectionReplay_RecordsNativeResponseAndOriginalContextLocally()
    {
        var reportPath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_SELECTION_PROBE_REPORT");
        var models = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        var outputDirectory = Environment.GetEnvironmentVariable("TXSEMANTICLAB_SELECTION_PROBE_OUTPUT");
        if (string.IsNullOrWhiteSpace(reportPath) || string.IsNullOrWhiteSpace(models) || string.IsNullOrWhiteSpace(outputDirectory)) Assert.Inconclusive("Opt-in local selection replay required.");
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath));
        var report = document.RootElement;
        var suite = report.GetProperty("Suite").Deserialize<EvaluationSuite>(json)!;
        var root = Path.Combine(Path.GetFullPath(outputDirectory), "selection-probe-" + Guid.NewGuid().ToString("N"));
        Assert.IsFalse(root.StartsWith(@"\\", StringComparison.Ordinal));
        Directory.CreateDirectory(root);
        var model = new LocalLlmService(new LocalModelCatalog(models), new GenAiLlmBackend(), new LlmGenerationOptions(384, 4096, cpuThreads: 4));
        using var fixture = new QueryFixture();
        var validator = new EvidenceValidator(fixture.Registry, fixture.Workflow);
        var builder = new RagContextBuilder();
        var summaries = new List<object>();
        foreach (var id in new[] { "Q11", "Q12" })
        {
            var c = suite.Cases.Single(c => c.Id == id);
            var recorded = report.GetProperty("Observations").EnumerateArray().Single(o => o.GetProperty("CaseId").GetString() == id && o.GetProperty("ConfigurationId").GetString() == "Qwen3-Cpu-SQLite");
            var items = recorded.GetProperty("Execution").GetProperty("Pdf").GetProperty("Evidence").EnumerateArray().Select(e =>
                new VerifiedEvidence(new Evidence(e.GetProperty("Id").GetString()!, e.GetProperty("Content").GetString()!,
                    e.GetProperty("Source").Deserialize<SourceReference>()!), report.GetProperty("SnapshotId").GetString()!, report.GetProperty("FileSha256").GetString()!, null)).ToArray();
            var request = new QueryRequest(c.Question, new AppSettings(LlmModel.Phi4Mini));
            var context = builder.Build(AnswerKind.Pdf, items, c.Question);
            var prompt = builder.CreatePrompt(request, context);
            var schema = builder.CreateSelectionSchema(context);
            var output = await model.GenerateJsonAsync(prompt, request.Options, schema);
            string? error = null; IReadOnlyList<AnswerClaim> claims = [];
            try { claims = validator.ValidateClaims(output.Text, context); }
            catch (QueryValidationException ex) { error = ex.Code; }
            await File.WriteAllTextAsync(Path.Combine(root, id + ".json"), JsonSerializer.Serialize(new
            { CaseId = id, Context = context, Prompt = prompt, Schema = schema, Response = output, ValidationError = error, Claims = claims,
                Scope = "Selection replay only; full file/version validation is exercised by the evaluation runner." }, json));
            summaries.Add(new { CaseId = id, ValidationError = error, ClaimCount = claims.Count, output.InputTokens, output.GeneratedTokens });
        }
        await File.WriteAllTextAsync(Path.Combine(root, "summary.json"), JsonSerializer.Serialize(summaries, json));
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "latest-selection-probe.json"), JsonSerializer.Serialize(new { Directory = root }, json));
    }
}

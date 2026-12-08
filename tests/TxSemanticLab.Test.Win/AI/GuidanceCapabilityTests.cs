using Microsoft.ML.OnnxRuntimeGenAI;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass, TestCategory("LocalLlm"), TestCategory("GuidanceCapability"), DoNotParallelize]
public sealed class GuidanceCapabilityTests
{
    [TestMethod]
    public async Task InstalledNativeRuntime_ReportsJsonGuidanceCapability()
    {
        var root = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        var output = Environment.GetEnvironmentVariable("TXSEMANTICLAB_GUIDANCE_PROBE_OUTPUT");
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(output)) Assert.Inconclusive("Opt-in local capability probe.");
        var descriptor = await new LocalModelCatalog(root).ResolveAsync(LlmModel.Phi4Mini);
        Utils.DisableTelemetryEvents();
        Microsoft.ML.OnnxRuntime.OrtEnv.Instance().DisableTelemetryEvents();
        using var config = new Config(descriptor.Directory);
        config.ClearProviders();
        using var model = new Model(config);
        using var parameters = new GeneratorParams(model);
        string? error = null;
        try
        {
            parameters.SetGuidance("json_schema", "{\"type\":\"object\",\"properties\":{\"claims\":{\"type\":\"array\",\"maxItems\":0}},\"required\":[\"claims\"],\"additionalProperties\":false}");
            using var generator = new Generator(model, parameters);
        }
        catch (OnnxRuntimeGenAIException ex) { error = ex.Message; }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        await File.WriteAllTextAsync(output, System.Text.Json.JsonSerializer.Serialize(new { Available = error is null, Error = error }));
    }
}

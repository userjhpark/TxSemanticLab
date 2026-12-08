using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class SelectionSchemaTests
{
    private static RagContext Context(QueryFixture f)
    {
        var evidence = f.Search.Rows.Single();
        return new(AnswerKind.Pdf,
            [new(new(evidence, "snapshot", "hash", null), evidence.Content)
                { Passages = [new("S01", 0, evidence.Content)] }], false);
    }

    [TestMethod]
    public void Schema_ConstrainsSyntaxOnly_AllowsAbstentionAndLimitsClaims()
    {
        using var f = new QueryFixture("제1조 (합성)\n① 합성 조건 원문이다.");
        var context = Context(f);
        var schema = new RagContextBuilder().CreateSelectionSchema(context);
        using var parsed = JsonDocument.Parse(schema);
        var root = parsed.RootElement;
        Assert.IsFalse(root.GetProperty("additionalProperties").GetBoolean());
        var claims = root.GetProperty("properties").GetProperty("claims");
        Assert.AreEqual(0, claims.GetProperty("minItems").GetInt32());
        Assert.AreEqual(3, claims.GetProperty("maxItems").GetInt32());
        var choice = claims.GetProperty("items");
        Assert.AreEqual("string", choice.GetProperty("properties").GetProperty("evidenceId").GetProperty("type").GetString());
        Assert.AreEqual("string", choice.GetProperty("properties").GetProperty("passageId").GetProperty("type").GetString());
        Assert.IsFalse(schema.Contains("P01", StringComparison.Ordinal));
        Assert.IsFalse(schema.Contains("S01", StringComparison.Ordinal));
        Assert.IsFalse(choice.GetProperty("additionalProperties").GetBoolean());
        Assert.AreEqual(2, choice.GetProperty("required").GetArrayLength());
        Assert.IsFalse(schema.Contains(context.Items[0].Verified.Evidence.Content, StringComparison.Ordinal));
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        Assert.IsEmpty(validator.ValidateClaims("{\"claims\":[]}", context));
    }

    [TestMethod]
    public void ExistingValidator_StillRejectsMalformedPhiShape_UnknownPairsAndExtraFields()
    {
        using var f = new QueryFixture("제1조 (합성)\n① 합성 조건 원문이다.");
        var context = Context(f);
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        foreach (var output in new[]
        {
            "{\"claims\":[[\"evidenceId\":\"P01\",\"passageId\":\"S01\"]]}",
            "{\"claims\":[{\"evidenceId\":\"P99\",\"passageId\":\"S01\"}]}",
            "{\"claims\":[{\"evidenceId\":\"P01\",\"passageId\":\"S99\"}]}",
            "{\"claims\":[{\"evidenceId\":\"P01\",\"passageId\":\"S01\",\"text\":\"repair\"}]}"
        }) Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(output, context));
        var claims = validator.ValidateClaims("{\"claims\":[{\"evidenceId\":\"P01\",\"passageId\":\"S01\"}]}", context);
        Assert.AreEqual(context.Items[0].Passages[0].Text, claims.Single().Quote);
    }

    private sealed class Catalog : ILocalModelCatalog
    {
        public Task<LocalModelDescriptor> ResolveAsync(LlmModel model, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LocalModelDescriptor(model, "synthetic", "synthetic", "synthetic", "phi3", 4096, "synthetic", 1));
    }
    private sealed class Backend(bool failCpu = false) : ILlmBackend
    {
        public List<(LlmExecutionDevice Device, LlmGenerationOptions Options)> Calls { get; } = [];
        public LlmBackendOutput Generate(LocalModelDescriptor model, string prompt, LlmExecutionDevice device,
            LlmGenerationOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((device, options));
            if (device == LlmExecutionDevice.Cuda || failCpu)
                throw new LlmBackendException("SyntheticGuidanceFailure", new InvalidOperationException());
            return new("{\"claims\":[]}", 10, 4, false, TimeSpan.Zero, TimeSpan.Zero);
        }
    }

    [TestMethod]
    public async Task CpuFallback_PreservesSchemaAndLimits_AndDoesNotLeakConstraintToNextRequest()
    {
        var backend = new Backend();
        var service = new LocalLlmService(new Catalog(), backend, new(128, 2048));
        const string schema = "{\"type\":\"object\"}";
        var result = await service.GenerateJsonAsync("synthetic", new AppSettings(device: DevicePolicy.GpuPreferred), schema);
        Assert.AreEqual("JsonSchema", result.ResponseFormat);
        Assert.IsTrue(result.CpuFallback);
        CollectionAssert.AreEqual(new[] { LlmExecutionDevice.Cuda, LlmExecutionDevice.Cpu }, backend.Calls.Select(c => c.Device).ToArray());
        Assert.IsTrue(backend.Calls.All(c => c.Options.JsonSchema == schema && c.Options.MaxNewTokens == 128 && c.Options.MaxInputTokens == 2048));
        var plain = await service.GenerateDetailedAsync("synthetic", new AppSettings());
        Assert.AreEqual("Unconstrained", plain.ResponseFormat);
        Assert.IsNull(backend.Calls.Last().Options.JsonSchema);
    }

    [TestMethod]
    public async Task GuidanceFailure_IsAnError_NoUnconstrainedRetry_AndCancellationStillStops()
    {
        var backend = new Backend(failCpu: true);
        var service = new LocalLlmService(new Catalog(), backend);
        var error = await Assert.ThrowsExactlyAsync<LlmException>(() => service.GenerateJsonAsync("synthetic", new AppSettings(), "{}"));
        Assert.AreEqual("CpuInferenceFailed", error.Code);
        Assert.HasCount(1, backend.Calls);
        Assert.AreEqual("{}", backend.Calls.Single().Options.JsonSchema);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => service.GenerateJsonAsync("synthetic", new AppSettings(), "{}", cancel.Token));
        Assert.HasCount(1, backend.Calls);
    }
}

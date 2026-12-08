using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace TxSemanticLab.App.Base.Evaluation;

public static class EvaluationReportStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    // Recalculate derived aggregates without rerunning inference or changing observations.
    public static async Task<EvaluationSummary[]> RefreshSummaryAsync(string inputPath, string outputPath, CancellationToken token = default)
    {
        var input = Path.GetFullPath(inputPath); var output = Path.GetFullPath(outputPath);
        if (output.StartsWith(@"\\", StringComparison.Ordinal) || !output.Split(Path.DirectorySeparatorChar).Contains("Data", StringComparer.OrdinalIgnoreCase) ||
            File.Exists(output) || !string.Equals(Path.GetDirectoryName(input), Path.GetDirectoryName(output), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Preserve the original report; use a new file in the same local Data directory.");
        var original = JsonNode.Parse(await File.ReadAllTextAsync(input, token))?.AsObject() ?? throw new ArgumentException("Missing report.");
        EvaluationScoring.Validate(original["Suite"]!.Deserialize<EvaluationSuite>(Json)!);
        // Keep the complete original execution payload intact. Aggregation needs only typed measurements.
        var observations = original["Observations"]!.AsArray().Select(item =>
        {
            var measurement = item!.DeepClone().AsObject(); measurement["Execution"] = null;
            return measurement.Deserialize<EvaluationObservation>(Json)!;
        }).ToArray();
        var summaries = EvaluationScoring.Summarize(observations);
        original["Summaries"] = JsonSerializer.SerializeToNode(summaries, Json);
        original["AggregationNote"] = "Recomputed aggregates include per-answer Error states. Original observations and inference payloads are unchanged.";
        await using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, original, Json, token);
        return summaries;
    }
}

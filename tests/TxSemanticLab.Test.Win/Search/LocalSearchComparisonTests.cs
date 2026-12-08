using System.Diagnostics;
using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Search;

[TestClass]
[TestCategory("LocalPdf")]
public sealed class LocalSearchComparisonTests
{
    [TestMethod]
    public async Task BothEngines_SearchSamePrivatePdfChunks_AndRecordExtractionImpactLocally()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var referencePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_REFERENCE");
        var casesPath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_SEARCH_CASES");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(referencePath) || string.IsNullOrWhiteSpace(casesPath))
            Assert.Inconclusive("Opt-in local PDF, page reference and local lexical probe paths are required.");
        var reference = JsonSerializer.Deserialize<Documents.LocalPdfIntegrationTests.Reference>(await File.ReadAllTextAsync(referencePath))!;
        var probes = JsonSerializer.Deserialize<Probe[]>(await File.ReadAllTextAsync(casesPath))!;
        Assert.IsNotEmpty(probes);
        var outputDirectory = Path.Combine(Path.GetDirectoryName(casesPath)!, "search-stage04");
        var registry = new FileDocumentRegistry(Path.Combine(outputDirectory, "registry"), new PdfPigTextExtractor(), new ProvisionChunker());
        var registered = await registry.RegisterAsync(new("local-stage04-pdf", "Rev.7", pdf, reference.BodyStartPage));
        var snapshot = registered.Snapshot;
        Assert.AreEqual(reference.FileSha256, snapshot.FileSha256);
        var index = new DocumentSearchIndex(Path.Combine(outputDirectory, "Index"));
        var buildWatch = Stopwatch.StartNew();
        var built = await index.RebuildAsync([snapshot]);
        var totalBuildTime = buildWatch.Elapsed;
        Assert.AreEqual(snapshot.Chunks.Count, built.Manifest.ChunkCount);
        IndexedDocumentSearchService[] engines = [new SqliteDocumentSearchService(index, registry), new LuceneDocumentSearchService(index, registry)];
        var rows = new List<ComparisonRow>();
        foreach (var probe in probes)
        {
            // Warm up each engine once, then alternate the measurement order for five rounds.
            foreach (var engine in engines)
                await engine.SearchDetailedAsync(new QueryRequest(probe.Query, new AppSettings(search: engine.Engine)));
            var measurements = engines.ToDictionary(engine => engine.Engine, _ => new List<SearchExecution>());
            for (var round = 0; round < 5; round++)
            {
                foreach (var engine in round % 2 == 0 ? engines : engines.Reverse())
                {
                    var result = await engine.SearchDetailedAsync(new QueryRequest(probe.Query, new AppSettings(search: engine.Engine)));
                    Assert.AreEqual(built.Manifest.GenerationId, result.Index.GenerationId);
                    Assert.AreEqual(built.Manifest.CorpusFingerprint, result.Index.CorpusFingerprint);
                    Assert.IsLessThanOrEqualTo(5, result.Results.Count);
                    foreach (var evidence in result.Results)
                    {
                        var chunk = snapshot.Chunks.Single(c => c.ProvisionId == evidence.Source.ProvisionId);
                        Assert.IsTrue(string.Equals(chunk.Content, evidence.Content, StringComparison.Ordinal), "Returned context must be the registered, uncorrected source text.");
                        Assert.AreEqual(snapshot.DocumentId, evidence.Source.DocumentId);
                        Assert.AreEqual(snapshot.Revision, evidence.Source.Revision);
                        Assert.AreEqual(snapshot.FileName, evidence.Source.FileName);
                        Assert.AreEqual(chunk.PageStart, evidence.Source.PageStart);
                        Assert.AreEqual(chunk.PageEnd, evidence.Source.PageEnd);
                        Assert.IsTrue(evidence.Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)));
                    }
                    measurements[engine.Engine].Add(result);
                }
            }
            foreach (var engine in engines)
            {
                var samples = measurements[engine.Engine];
                var last = samples[^1];
                var target = probe.TargetArticle is null ? null : snapshot.DocumentId + "/main/article/" + probe.TargetArticle;
                var position = last.Results.Select((e, i) => new { e.Source.ProvisionId, Rank = i + 1 })
                    .SingleOrDefault(e => e.ProvisionId == target)?.Rank;
                rows.Add(new ComparisonRow(probe.Id, probe.Category, engine.Engine.ToString(), position,
                    Median(samples.Select(s => s.TotalTime.TotalMilliseconds)), Median(samples.Select(s => s.NativeSearchTime.TotalMilliseconds)),
                    last.Results.Select(e => e.Source).ToArray()));
            }
        }
        var reportPath = Path.Combine(outputDirectory, "comparison.json");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new
        {
            built.Manifest, BuildTotalMs = totalBuildTime.TotalMilliseconds, SqliteBuildMs = built.SqliteBuildTime.TotalMilliseconds,
            LuceneBuildMs = built.LuceneBuildTime.TotalMilliseconds, Repeats = 5, WarmupPerEnginePerProbe = 1,
            MeasurementScope = "API time includes corpus validation and registered PDF integrity checks; native time includes opening and closing the native index.",
            ProbeScope = "Lexical diagnostics, not Q01-Q15 answer accuracy or full recall evaluation.", Rows = rows
        }, new JsonSerializerOptions { WriteIndented = true }));

        // Require only the declared lookup probes. Known extraction/synonym misses are reported,
        // never converted into successful answer-accuracy assertions.
        foreach (var probe in probes.Where(p => p.RequireHit))
            Assert.IsTrue(rows.Where(r => r.ProbeId == probe.Id).All(r => r.TargetRank is not null),
                "A declared lookup probe missed its target; inspect the local comparison report.");
        foreach (var row in rows.Where(r => probes.Single(p => p.Id == r.ProbeId).Category == "no-match"))
            Assert.IsEmpty(row.Results);
        Assert.IsTrue(snapshot.Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)));
        Assert.AreEqual(reference.FileSha256, await DocumentHash.FileAsync(pdf));
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }
    public sealed record Probe(string Id, string Category, string Query, int? TargetArticle, bool RequireHit);
    public sealed record ComparisonRow(string ProbeId, string Category, string Engine, int? TargetRank,
        double ApiMedianMs, double NativeMedianMs, SourceReference[] Results);
}

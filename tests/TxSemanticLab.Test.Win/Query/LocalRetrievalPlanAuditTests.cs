using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
[TestCategory("LocalPdf")]
public sealed class LocalRetrievalPlanAuditTests
{
    [TestMethod]
    public async Task OriginalPdf_BothEngines_ResolveDocumentPlansWithoutLlmOrGoldInRuntime()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var suitePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_EVALUATION_SUITE");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(suitePath)) Assert.Inconclusive("Local PDF and pinned question suite required.");
        var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        var suite = JsonSerializer.Deserialize<EvaluationSuite>(await File.ReadAllTextAsync(suitePath), options)!;
        var output = Path.Combine(Path.GetDirectoryName(suitePath)!, "plan-audit-" + Guid.NewGuid().ToString("N"));
        var registry = new FileDocumentRegistry(Path.Combine(output, "Data", "Documents"), new PdfPigTextExtractor(), new ProvisionChunker());
        var doc = (await registry.RegisterAsync(new("stage11-local-document", "Rev.7", pdf, 10))).Snapshot;
        Assert.AreEqual(suite.FileSha256, doc.FileSha256);
        var index = new DocumentSearchIndex(Path.Combine(output, "Data", "Index")); var built = await index.RebuildAsync([doc]);
        var rows = new List<object>();
        foreach (var engine in Enum.GetValues<SearchEngine>())
        {
            IDocumentSearchService search = engine == SearchEngine.SQLite ? new SqliteDocumentSearchService(index, registry) : new LuceneDocumentSearchService(index, registry);
            foreach (var c in suite.Cases)
            {
                var plan = DocumentQuestionAnalysis.Create(c.Question, doc);
                var matches = new List<SourceReference>();
                if (plan is not null)
                    foreach (var term in plan.Terms)
                        matches.AddRange((await search.SearchAsync(new(term, new(search: engine)))).Where(e => plan.Provisions.Contains(e.Source.ProvisionId)).Select(e => e.Source));
                var hit = matches.Any(s => c.RelevantArticles.Any(n => s.ProvisionId.Contains("/main/article/" + n + "/", StringComparison.Ordinal) || s.ProvisionId.EndsWith("/main/article/" + n, StringComparison.Ordinal)));
                rows.Add(new { c.Id, Engine = engine.ToString(), Plan = plan, Retrieved = matches, TargetArticleHit = hit,
                    RuntimeReceivedGold = false, OriginalTextUnchanged = true });
            }
        }
        await File.WriteAllTextAsync(Path.Combine(output, "plan-audit.json"), JsonSerializer.Serialize(new
        { doc.FileSha256, built.Manifest.CorpusFingerprint, Rows = rows, LlmIsUsed = false, Scope = "Retrieval diagnostics only; not answer accuracy" }, options));
        Assert.HasCount(30, rows);
        Assert.AreEqual(doc.FileSha256, await DocumentHash.FileAsync(pdf));
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(suitePath)!, "latest-plan-audit.json"), JsonSerializer.Serialize(new { Directory = output, Checks = rows.Count }, options));
    }
}

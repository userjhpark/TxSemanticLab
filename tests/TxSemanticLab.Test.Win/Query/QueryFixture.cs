using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using TxSemanticLab.Test.Win.Knowledge;

namespace TxSemanticLab.Test.Win.Query;

internal sealed class QueryFixture : IDisposable
{
    internal readonly string Root = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
    internal readonly RdfFixture.Registry Registry = new();
    internal readonly DocumentSnapshot Document;
    internal readonly RdfApprovalWorkflow Workflow;
    internal readonly SearchStub Search = new();
    internal readonly ModelStub Model = new();
    internal const string Dataset = "synthetic-query";
    internal QueryScope Scope => new(Dataset, Document.DocumentId);
    internal QueryRequest Request => new("청록 사건 휴가", new AppSettings());
    internal QueryFixture(string? text = null, bool singlePage = false)
    {
        Directory.CreateDirectory(Root);
        Document = singlePage ? new TxSemanticLab.App.Base.Documents.ProvisionChunker().Build("synthetic-a", "Rev.1", "synthetic.pdf", Guid.NewGuid().ToString("N"), null, "synthetic-file-hash", "synthetic-extractor", [new(1, text!)]) : TxSemanticLab.Test.Win.Search.SearchEngineTests.Snapshot(text: text);
        Registry.Documents.Add(Document.DocumentId, Document);
        Workflow = new(Path.Combine(Root, "Data", "Workflow"), Registry);
        Search.Rows = [Pdf(Document.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == 1))];
    }
    internal Evidence Pdf(DocumentChunk c) => new("P01", c.Content,
        new(c.DocumentId, c.Revision, c.ProvisionId, c.FileName, c.PageStart, c.PageEnd));
    internal QueryOrchestrator Orchestrator(IRdfQueryService? rdf = null, ILlmService? model = null, IDocumentSearchService? search = null) =>
        new(search ?? Search, rdf ?? new ApprovedRdfQueryService(Workflow), model ?? Model, Registry, Workflow);
    internal async Task Import(string summary, string id = "approved", bool approve = true)
    {
        var path = Path.Combine(Root, Guid.NewGuid() + ".json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new CandidateJson(1, [RdfWorkflowTests.Draft(Document, id, 1, summary)])));
        await Workflow.ImportCandidatesAsync(Dataset, path, "synthetic-reviewer", "synthetic query test only");
        if (approve)
        {
            var state = await Workflow.BeginReviewAsync(Dataset, id, 1, "synthetic-reviewer", "synthetic test");
            var candidate = state.Candidates.Single(c => c.Draft.RuleId == id);
            await Workflow.DecideAsync(Dataset, id, candidate.Version, candidate.ReviewDigest!, RuleReviewDecision.Approve, "synthetic-reviewer", "synthetic test");
        }
    }
    internal static string Claims(string id, string quote) => JsonSerializer.Serialize(new { claims = new[] { new { evidenceId = id, quote } } });
    public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }

    internal sealed class SearchStub : IDocumentSearchService
    {
        internal IReadOnlyList<Evidence> Rows = [];
        internal Exception? Error;
        internal Func<CancellationToken, Task>? Before;
        internal QueryRequest? LastRequest;
        public async Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            if (Before is not null) await Before(cancellationToken);
            if (Error is not null) throw Error;
            return Rows;
        }
    }
    internal sealed class RdfStub : IRdfQueryService
    {
        internal IReadOnlyList<Evidence> Rows = [];
        internal Exception? Error;
        internal RdfQueryRequest? LastRequest;
        public Task<IReadOnlyList<Evidence>> QueryAsync(RdfQueryRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Error is null ? Task.FromResult(Rows) : Task.FromException<IReadOnlyList<Evidence>>(Error);
        }
    }
    internal sealed class ModelStub : ILlmService
    {
        internal List<(string Prompt, AppSettings Options)> Calls = [];
        internal Func<string, CancellationToken, Task<string>>? Respond;
        public Task<string> GenerateAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default)
        {
            Calls.Add((prompt, options));
            if (Respond is not null) return Respond(prompt, cancellationToken);
            if (prompt.StartsWith("Answer this basic", StringComparison.Ordinal)) return Task.FromResult("{\"answer\":\"합성 일반 대화 답변입니다.\"}");
            if (prompt.StartsWith("Extract", StringComparison.Ordinal))
            {
                using var data = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]);
                return Task.FromResult(JsonSerializer.Serialize(new { keywords = new[] { data.RootElement.GetProperty("question").GetString()!.Split(' ')[0] } }));
            }
            if (prompt.StartsWith("Choose", StringComparison.Ordinal)) return Task.FromResult("{\"articleNumber\":1}");
            using var json = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]);
            var evidence = json.RootElement.GetProperty("evidence")[0];
            return Task.FromResult(JsonSerializer.Serialize(new { claims = new[] { new { evidenceId = evidence.GetProperty("id").GetString(), passageId = "S01" } } }));
        }
    }
}

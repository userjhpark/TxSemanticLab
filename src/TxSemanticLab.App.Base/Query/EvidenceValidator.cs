using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

public sealed class EvidenceValidator
{
    private readonly IDocumentRegistry documents;
    private readonly RdfApprovalWorkflow workflow;
    private readonly ApprovedRdfReadScope readScope;
    public EvidenceValidator(IDocumentRegistry documents, RdfApprovalWorkflow workflow, ApprovedRdfReadScope? readScope = null)
    {
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        this.workflow = workflow ?? throw new ArgumentNullException(nameof(workflow));
        this.readScope = readScope ?? new(workflow);
    }

    public async Task<IReadOnlyList<VerifiedEvidence>> ValidateAsync(IReadOnlyList<Evidence> input,
        AnswerKind kind, QueryScope scope, CancellationToken token = default)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Evidence.Validate");
        if (kind == AnswerKind.Integrated) throw new ArgumentOutOfRangeException(nameof(kind));
        if (input.Count > 100 || input.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != input.Count)
            throw new QueryValidationException("DuplicateOrExcessEvidence");
        if (kind == AnswerKind.Rdf && readScope.IsGroup(scope))
        {
            var combined = new List<VerifiedEvidence>();
            foreach (var group in input.GroupBy(e=>e.RdfSource?.DatasetId ?? throw new QueryValidationException("EvidenceKindMismatch")))
            {
                var owner=readScope.Resolve(scope,group.Key);
                var part=await new EvidenceValidator(documents,owner).ValidateAsync(group.ToArray(),kind,new(group.Key,scope.DocumentId),token).ConfigureAwait(false);
                foreach(var item in part)
                {
                    var e=item.Evidence;
                    combined.Add(item with {Evidence=new Evidence("R"+(combined.Count+1).ToString("D2"),e.Content,e.Source,e.Warnings,e.RdfSource)});
                }
            }
            return combined.AsReadOnly();
        }
        var prefix = kind == AnswerKind.Pdf ? "P" : "R";
        var state = kind == AnswerKind.Rdf ? await readScope.Resolve(scope,scope.DatasetId).GetStateAsync(scope.DatasetId, token).ConfigureAwait(false) : null;
        var result = new List<VerifiedEvidence>();
        var batch = new DocumentValidationBatch(documents);
        foreach (var item in input)
        {
            token.ThrowIfCancellationRequested();
            if (!Regex.IsMatch(item.Id, "^" + prefix + "[0-9]{2,}$") || (item.RdfSource is not null) != (kind == AnswerKind.Rdf))
                throw new QueryValidationException("EvidenceKindMismatch");
            if (item.Source.DocumentId != scope.DocumentId) continue; // A global index can return other documents.
            var document = await batch.LoadCurrentAsync(scope.DocumentId, token).ConfigureAwait(false)
                ?? throw new QueryValidationException("SourceUnavailable");
            var chunk = document.Chunks.SingleOrDefault(c => c.ProvisionId == item.Source.ProvisionId);
            if (chunk is null || item.Source.Revision != document.Revision || item.Source.FileName != document.FileName ||
                item.Source.PageStart != chunk.PageStart || item.Source.PageEnd != chunk.PageEnd ||
                chunk.ContentHash != DocumentHash.Text(chunk.Content)) throw new QueryValidationException("SourceMismatch");
            var selected = item;
            if (kind == AnswerKind.Pdf)
            {
                if (item.Content != chunk.Content) throw new QueryValidationException("PdfContentMismatch");
                var visited = new HashSet<string> { chunk.ChunkId };
                while (chunk.ParentChunkId is not null && chunk.Kind != DocumentChunkKind.Article)
                {
                    chunk = document.Chunks.Single(c => c.ChunkId == chunk.ParentChunkId);
                    if (!visited.Add(chunk.ChunkId)) throw new QueryValidationException("ParentCycle");
                }
                selected = new Evidence(item.Id, chunk.Content, new SourceReference(document.DocumentId, document.Revision,
                    chunk.ProvisionId, document.FileName, chunk.PageStart, chunk.PageEnd), item.Warnings.Concat(document.Warnings).Distinct().ToArray());
            }
            else
            {
                var source = item.RdfSource!;
                var candidate = state!.Candidates.SingleOrDefault(c => c.Draft.RuleId == source.RuleId);
                var expectedUri = "urn:txsemanticlab:rule:" + DocumentHash.Bytes(Encoding.UTF8.GetBytes(scope.DatasetId + "\n" + source.RuleId));
                if (source.DatasetId != scope.DatasetId || source.DatasetVersionId != state.GenerationId || source.RuleUri != expectedUri ||
                    source.RdfFileName != "approved.ttl" || source.OntologyFileName != "ontology.ttl" || candidate is null ||
                    candidate.Status != RuleReviewStatus.Approved || candidate.NeedsSourceRefresh || candidate.Draft.Summary != item.Content ||
                    !candidate.Draft.Sources.Any(s => s.DocumentId == document.DocumentId && s.SnapshotId == document.SnapshotId &&
                        s.ProvisionId == chunk.ProvisionId && s.Revision == document.Revision && s.FileSha256 == document.FileSha256 &&
                        s.ContentHash == chunk.ContentHash && s.FileName == item.Source.FileName && s.PageStart == item.Source.PageStart && s.PageEnd == item.Source.PageEnd))
                    throw new QueryValidationException("RdfNotApprovedOrCurrent");
            }
            if (result.Any(r => r.Evidence.Content == selected.Content && r.Evidence.Source.ProvisionId == selected.Source.ProvisionId &&
                r.Evidence.RdfSource?.RuleId == selected.RdfSource?.RuleId)) continue;
            selected = new Evidence(prefix + (result.Count + 1).ToString("D2"), selected.Content, selected.Source, selected.Warnings, selected.RdfSource);
            result.Add(new(selected, document.SnapshotId, document.FileSha256, state?.GenerationId));
        }
        await batch.VerifyUnchangedAsync(token).ConfigureAwait(false);
        return result.AsReadOnly();
    }

    public async Task RevalidateAsync(IReadOnlyList<VerifiedEvidence> items, QueryScope scope, CancellationToken token = default)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Evidence.Revalidate");
        var batch = new DocumentValidationBatch(documents);
        foreach (var item in items)
        {
            var document = await batch.LoadCurrentAsync(item.Evidence.Source.DocumentId, token).ConfigureAwait(false);
            if (document?.SnapshotId != item.SnapshotId || document.FileSha256 != item.FileSha256)
                throw new QueryValidationException("SourceChangedDuringQuery");
        }
        foreach(var group in items.Where(i=>i.ApprovalGeneration is not null).GroupBy(i=>i.Evidence.RdfSource?.DatasetId ?? throw new QueryValidationException("EvidenceKindMismatch")))
        {
            var state=await readScope.Resolve(scope,group.Key).GetStateAsync(group.Key,token).ConfigureAwait(false);
            if(group.Any(i=>i.ApprovalGeneration!=state.GenerationId))throw new QueryValidationException("ApprovalChangedDuringQuery");
        }
        // Re-read after approval checks too: neither document nor approval races may become clean misses.
        await batch.VerifyUnchangedAsync(token).ConfigureAwait(false);
    }

    public IReadOnlyList<AnswerClaim> ValidateClaims(string output, RagContext context)
    {
        try
        {
            using var json = ParseJsonOutput(output);
            ExactFields(json.RootElement, "claims");
            var rows = json.RootElement.GetProperty("claims");
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 3) throw new QueryValidationException("InvalidClaims");
            var claims = new List<AnswerClaim>();
            foreach (var row in rows.EnumerateArray())
            {
                var id = row.GetProperty("evidenceId").GetString();
                var evidence = context.Items.SingleOrDefault(e => e.Verified.Evidence.Id == id);
                string? quote;
                if (row.TryGetProperty("passageId", out var selected))
                {
                    ExactFields(row, "evidenceId", "passageId");
                    var passage = evidence?.Passages.SingleOrDefault(p => p.Id == selected.GetString());
                    if (passage is null || passage.Start < 0 || passage.Start + passage.Text.Length > evidence!.Verified.Evidence.Content.Length ||
                        evidence.Verified.Evidence.Content.Substring(passage.Start, passage.Text.Length) != passage.Text)
                        throw new QueryValidationException("InvalidPassageId");
                    quote = passage.Text;
                }
                else { ExactFields(row, "evidenceId", "quote"); quote = row.GetProperty("quote").GetString(); }
                if (evidence is null || string.IsNullOrWhiteSpace(quote) || quote.Length > 240 ||
                    !evidence.Excerpt.Contains(quote, StringComparison.Ordinal) || !evidence.Verified.Evidence.Content.Contains(quote, StringComparison.Ordinal))
                    throw new QueryValidationException("InvalidCitationOrQuote");
                // Markers inside an excerpt cannot become a second, unchecked citation.
                if (!context.AllowHeadingOnly && SourcePassageSelector.IsHeadingOnly(quote)) throw new QueryValidationException("HeadingOnlyCitation");
                if (Regex.IsMatch(quote, @"\b[PR][0-9]{2,}\b")) throw new QueryValidationException("EmbeddedCitation");
                if (!claims.Any(c => c.EvidenceId == id && c.Quote == quote)) claims.Add(new(id!, quote));
            }
            return claims.AsReadOnly();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        { throw new QueryValidationException("InvalidAnswerJson"); }
    }

    internal static void ExactFields(JsonElement element, params string[] fields)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(fields.Order(StringComparer.Ordinal)))
            throw new QueryValidationException("UnexpectedJsonFields");
    }

    internal static JsonDocument ParseJsonOutput(string output)
    {
        var text = output.Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var fence = Regex.Match(text, @"\A```(?:json)?\s*\r?\n(?<body>.*?)\r?\n```\z", RegexOptions.Singleline);
            if (!fence.Success) throw new QueryValidationException("InvalidJsonEnvelope");
            text = fence.Groups["body"].Value;
        }
        return JsonDocument.Parse(text);
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

// Separate a reviewed factual lead from its qualifications and literal PDF citations.
// No questions, gold phrases, model prose, dates or rule application enter this projection.
// An implicit subject may be named by the literal ancestor heading in the same verified PDF snapshot.
public static class RdfFactSummaryBuilder
{
    // Promote existing reviewed logical qualifiers, without adding factual words or
    // consulting a question, Rule ID, gold answer, model output, or applicability inference.
    // Keep the original clause order; punctuation alone joins them into one lead sentence.
    public static (string Lead, IReadOnlyList<string> Qualifications, int Version) ProjectReviewedSummary(string summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        var sentences = Regex.Split(summary, @"(?<=\.)\s+");
        var last = Array.FindLastIndex(sentences, s => Regex.IsMatch(s, @"(?:또는|그리고)\s*관계|자동\s*금지"));
        if (last <= 0) return (sentences[0], sentences.Skip(1).ToArray(), 1);
        var lead = sentences[0].TrimEnd('.') + "(" +
            string.Join("; ", sentences.Skip(1).Take(last).Select(s => s.TrimEnd('.'))) + ").";
        return (lead, sentences.Skip(last + 1).ToArray(), 2);
    }

    public static IReadOnlyList<RdfFactSummary> Build(IReadOnlyList<AnswerClaim> claims,
        IReadOnlyList<VerifiedEvidence> adopted, RdfWorkflowSnapshot state, DocumentSnapshot document)
    {
        var result = new List<RdfFactSummary>();
        foreach (var claim in claims)
        {
            var verified = adopted.SingleOrDefault(e => e.Evidence.Id == claim.EvidenceId)
                ?? throw new QueryValidationException("FactEvidenceNotAdopted");
            var evidence = verified.Evidence;
            var source = evidence.RdfSource ?? throw new QueryValidationException("FactSourceKindMismatch");
            var candidate = state.Candidates.SingleOrDefault(c => c.Draft.RuleId == source.RuleId);
            if (candidate is null || candidate.Status != RuleReviewStatus.Approved || candidate.NeedsSourceRefresh ||
                source.DatasetId != state.DatasetId || source.DatasetVersionId != state.GenerationId ||
                verified.ApprovalGeneration != state.GenerationId || verified.SnapshotId != document.SnapshotId ||
                verified.FileSha256 != document.FileSha256 || candidate.Draft.Summary != evidence.Content ||
                candidate.Structured is not null && claim.Quote != candidate.Draft.Summary)
                throw new QueryValidationException("FactApprovalOrSourceMismatch");
            // Older unstructured rules keep their existing extractive presentation.
            if (candidate.Structured is null) continue;
            using var json = JsonDocument.Parse(candidate.Structured.RuleJson);
            var rule = json.RootElement;
            if (rule.GetProperty("RuleId").GetString() != source.RuleId || rule.GetProperty("Summary").GetString() != candidate.Draft.Summary)
                throw new QueryValidationException("FactStructuredSummaryMismatch");
            var unknown = new List<string>();
            if (rule.TryGetProperty("ReviewAnnotations", out var review))
            {
                if (review.GetProperty("ApplicabilityUnconfirmed").GetBoolean())
                    throw new QueryValidationException("FactAutomaticApplicabilityBlocked");
                unknown.AddRange(review.GetProperty("UnconfirmedItems").EnumerateArray().Select(x => x.GetProperty("Label").GetString()!));
            }
            var quotes = new List<OriginalSourceQuote>();
            foreach (var binding in rule.GetProperty("SourceBindings").EnumerateArray())
            {
                var provision = binding.GetProperty("ProvisionId").GetString();
                var bound = candidate.Draft.Sources.SingleOrDefault(s => s.ProvisionId == provision);
                var chunk = document.Chunks.SingleOrDefault(c => c.ProvisionId == provision);
                var text = binding.GetProperty("Quote").GetString();
                if (bound is null || chunk is null || string.IsNullOrWhiteSpace(text) ||
                    bound.DocumentId != document.DocumentId || bound.SnapshotId != document.SnapshotId ||
                    bound.FileSha256 != document.FileSha256 || bound.Revision != document.Revision || bound.FileName != document.FileName ||
                    bound.PageStart != chunk.PageStart || bound.PageEnd != chunk.PageEnd ||
                    bound.ContentHash != chunk.ContentHash || chunk.ContentHash != DocumentHash.Text(chunk.Content))
                    throw new QueryValidationException("FactOriginalSourceMismatch");
                var start = chunk.Content.IndexOf(text, StringComparison.Ordinal);
                if (start < 0) throw new QueryValidationException("FactOriginalQuoteMismatch");
                // Preserve all binding text, including parent exceptions. Bound each literal excerpt
                // to 240 characters without altering or silently dropping its continuation.
                for (var offset = 0; offset < text.Length;)
                {
                    var count = Math.Min(240, text.Length - offset);
                    if (char.IsHighSurrogate(text[offset + count - 1])) count--;
                    quotes.Add(new(binding.GetProperty("BindingId").GetString()!, new(document.DocumentId, document.Revision,
                        chunk.ProvisionId, document.FileName, chunk.PageStart, chunk.PageEnd), document.SnapshotId,
                        document.FileSha256, start + offset, text.Substring(offset, count)));
                    offset += count;
                }
            }
            if (quotes.Count == 0) throw new QueryValidationException("FactOriginalQuoteMissing");
            var projected = ProjectReviewedSummary(candidate.Draft.Summary);
            var context = SubjectContext(candidate, document, projected.Lead);
            if (context is not null) projected = (context.Text + ": " + projected.Lead, projected.Qualifications, 3);
            result.Add(new(claim.EvidenceId, source.RuleId, state.GenerationId, projected.Lead, projected.Qualifications,
                rule.GetProperty("Conditions").EnumerateArray().Select(c => c.GetProperty("Label").GetString()!).ToArray(),
                unknown, quotes, projected.Version, context));
        }
        return result.AsReadOnly();
    }
    private static OriginalSourceQuote? SubjectContext(RuleCandidate candidate, DocumentSnapshot document, string lead)
    {
        // Only a single structural ancestor shared by every approved source binding can name
        // the subject. Never derive a topic from the question, RuleType, ID, or a gold alias.
        var articles = new List<DocumentChunk>();
        foreach (var source in candidate.Draft.Sources)
        {
            var node = document.Chunks.Single(c => c.ProvisionId == source.ProvisionId);
            var visited = new HashSet<string>();
            while (node.Kind != DocumentChunkKind.Article)
            {
                if (!visited.Add(node.ChunkId) || node.ParentChunkId is null) return null;
                var parent = document.Chunks.SingleOrDefault(c => c.ChunkId == node.ParentChunkId);
                if (parent is null) return null;
                node = parent;
            }
            articles.Add(node);
        }
        if (articles.Count == 0 || articles.Select(c => c.ChunkId).Distinct().Count() != 1) return null;
        var article = articles[0];
        if (article.DocumentId != document.DocumentId || article.Revision != document.Revision ||
            article.FileName != document.FileName || article.ContentHash != DocumentHash.Text(article.Content))
            throw new QueryValidationException("FactSubjectSourceMismatch");
        var header = article.Content.Split('\n')[0].TrimEnd('\r');
        var match = Regex.Match(header, @"^제\s*(\d+)\s*조(?:\s*의\s*\d+)?\s*[(（]([^）)]+)[)）]\s*$");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var number) || number != article.ArticleNo ||
            match.Groups[2].Value.Trim() != article.ArticleTitle || header.Length > 240 ||
            string.IsNullOrWhiteSpace(article.ArticleTitle) || lead.Contains(article.ArticleTitle, StringComparison.Ordinal)) return null;
        return new("source-article-heading", new(document.DocumentId, document.Revision, article.ProvisionId,
            document.FileName, article.PageStart, article.PageEnd), document.SnapshotId, document.FileSha256, 0, header);
    }

}

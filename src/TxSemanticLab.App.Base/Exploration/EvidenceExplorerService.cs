using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using System.Text.RegularExpressions;

namespace TxSemanticLab.App.Base.Exploration;

public sealed record RdfGraphNode(string Id, string Label, bool IsLiteral, SourceReference? PdfSource = null);
public sealed record RdfGraphEdge(string From, string Predicate, string To);
public sealed record ApprovedRuleInspection(string GenerationId, string RuleUri, string RuleId, string Summary,
    string Sparql, IReadOnlyList<Evidence> Rows, IReadOnlyList<RdfGraphNode> Nodes, IReadOnlyList<RdfGraphEdge> Edges);
public sealed record EvidenceInspection(Evidence Evidence, RegisteredPdf Pdf, bool IsHistoricalPdf, ApprovedRuleInspection? Rdf, RdfQueryTrace? QuestionTrace)
{ public QueryScope? Scope { get; init; } }

public sealed class EvidenceExplorerService
{
    private readonly IDocumentRegistry documents;
    private readonly IRegisteredPdfSource pdfs;
    private readonly RdfApprovalWorkflow workflow;
    private readonly ApprovedRdfReadScope readScope;
    public EvidenceExplorerService(IDocumentRegistry documents, IRegisteredPdfSource pdfs, RdfApprovalWorkflow workflow, ApprovedRdfReadScope? readScope = null)
    { this.documents = documents; this.pdfs = pdfs; this.workflow = workflow; this.readScope=readScope??new(workflow); }

    public async Task<EvidenceInspection> InspectAsync(QueryExecution execution, string evidenceId, CancellationToken token = default)
    {
        // Only adopted evidence from this exact question is navigable. Never resolve a model-supplied path or URI.
        var matches = execution.Integrated.Evidence.Where(e => e.Id == evidenceId).ToArray();
        var bindings = execution.EvidenceBindings.Where(b => b.EvidenceId == evidenceId).ToArray();
        if (!Regex.IsMatch(evidenceId, @"^[PR][0-9]{2,}$") || matches.Length != 1 || bindings.Length != 1 ||
            !execution.Integrated.Claims.Any(c => c.EvidenceId == evidenceId)) throw new QueryValidationException("UnknownEvidenceBinding");
        var evidence = matches[0]; var binding = bindings[0];
        if ((evidence.RdfSource is not null) != evidenceId.StartsWith('R') ||
            (binding.ApprovalGeneration is not null) != (evidence.RdfSource is not null)) throw new QueryValidationException("EvidenceKindMismatch");
        if (binding.DocumentId != evidence.Source.DocumentId || binding.DocumentId != execution.Scope.DocumentId)
            throw new QueryValidationException("EvidenceScopeMismatch");
        var pdf = await pdfs.ReadSnapshotPdfAsync(binding.DocumentId, binding.SnapshotId, binding.FileSha256, token).ConfigureAwait(false);
        var source = evidence.Source; var snapshot = pdf.Snapshot;
        var chunk = snapshot.Chunks.SingleOrDefault(c => c.ProvisionId == source.ProvisionId);
        if (chunk is null || chunk.ContentHash != DocumentHash.Text(chunk.Content) || snapshot.DocumentId != binding.DocumentId || snapshot.SnapshotId != binding.SnapshotId ||
            snapshot.FileSha256 != binding.FileSha256 || DocumentHash.Bytes(pdf.Bytes) != binding.FileSha256 ||
            source.Revision != snapshot.Revision || source.FileName != snapshot.FileName || source.PageStart != chunk.PageStart ||
            source.PageEnd != chunk.PageEnd || source.PageEnd > snapshot.Pages.Count ||
            evidence.RdfSource is null && evidence.Content != chunk.Content)
            throw new QueryValidationException("EvidenceSourceMismatch");
        ApprovedRuleInspection? rdf = null;
        if (evidence.RdfSource is { } r)
        {
            var owner=readScope.Resolve(execution.Scope,r.DatasetId);
            if (r.DatasetVersionId != binding.ApprovalGeneration ||
                r.RdfFileName != "approved.ttl" || r.OntologyFileName != "ontology.ttl") throw new QueryValidationException("RdfBindingMismatch");
            rdf = await owner.InspectApprovedRuleAsync(r.DatasetId, r.DatasetVersionId, r.RuleId, r.RuleUri, token).ConfigureAwait(false);
            if (rdf.Summary != evidence.Content || !rdf.Rows.Any(e => e.Source.DocumentId == source.DocumentId &&
                e.Source.ProvisionId == source.ProvisionId && e.Source.Revision == source.Revision && e.Source.FileName == source.FileName &&
                e.Source.PageStart == source.PageStart && e.Source.PageEnd == source.PageEnd)) throw new QueryValidationException("RdfBindingMismatch");
        }
        var current = await documents.LoadCurrentAsync(binding.DocumentId, token).ConfigureAwait(false);
        return new(evidence, pdf, current?.SnapshotId != binding.SnapshotId, rdf, execution.RdfTrace){Scope=execution.Scope};
    }

    public async Task<RegisteredPdf> ReadGraphSourceAsync(RdfGraphNode node, EvidenceInspection inspection, CancellationToken token = default)
    {
        if (inspection.Rdf is null || !inspection.Rdf.Nodes.Contains(node) || node.PdfSource is not { } source)
            throw new QueryValidationException("GraphSourceOutsideSnapshot");
        var dataset=inspection.Evidence.RdfSource!.DatasetId;
        var owner=readScope.Resolve(inspection.Scope??new QueryScope(dataset,source.DocumentId),dataset);
        var state = await owner.GetStateAsync(dataset, token).ConfigureAwait(false);
        if (state.GenerationId != inspection.Rdf.GenerationId) throw new QueryValidationException("StaleGraph");
        var candidate = state.Candidates.SingleOrDefault(c => c.Draft.RuleId == inspection.Rdf.RuleId && c.Status == RuleReviewStatus.Approved);
        var binding = candidate?.Draft.Sources.SingleOrDefault(s => s.DocumentId == source.DocumentId && s.ProvisionId == source.ProvisionId &&
            s.Revision == source.Revision && s.FileName == source.FileName && s.PageStart == source.PageStart && s.PageEnd == source.PageEnd)
            ?? throw new QueryValidationException("GraphSourceOutsideSnapshot");
        return await pdfs.ReadSnapshotPdfAsync(binding.DocumentId, binding.SnapshotId, binding.FileSha256, token).ConfigureAwait(false);
    }
}

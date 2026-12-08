using System.Text;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Exploration;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed partial class RdfApprovalWorkflow
{
    public Task<ApprovedRuleInspection> InspectApprovedRuleAsync(string datasetId, string expectedGeneration, string ruleId,
        string ruleUri, CancellationToken token = default) => Task.Run(() =>
    {
        var state = Run(datasetId, s => s, token);
        if (state.GenerationId != expectedGeneration || !state.Candidates.Any(c => c.Draft.RuleId == ruleId && c.Status == RuleReviewStatus.Approved))
            throw Error("StaleEvidence", "승인 버전이 바뀌었거나 해당 Rule이 현재 승인 상태가 아닙니다.");
        var path = Path.Combine(DatasetDirectory(datasetId), "versions", state.GenerationId);
        using var ontology = RdfVocabulary.Parse(File.ReadAllBytes(Path.Combine(path, "ontology.ttl")), "ontology", RdfVocabulary.OntologyGraph);
        using var facts = RdfVocabulary.Parse(File.ReadAllBytes(Path.Combine(path, "approved.ttl")), "approved", RdfVocabulary.FactsGraph);
        var rules = RdfSourceValidator.Validate(ontology, facts, documents, token, out var warnings, diagnosticsOnly: false, allowEmpty: true);
        var rule = rules.SingleOrDefault(r => r.RuleId == ruleId && r.Uri == ruleUri) ?? throw Error("UnknownRule", "승인된 Rule을 확인하지 못했습니다.");
        var request = new RdfQueryRequest("rules-by-id-v1", new Dictionary<string, string> { ["datasetId"] = datasetId, ["ruleId"] = ruleId });
        var (_, query) = DiagnosticRdfQueryService.CreateQuery(request);
        var manifest = new RdfDatasetManifest(1, datasetId, state.GenerationId, state.PreviousGenerationId, state.History[^1].At,
            "LocallyReviewed", "ontology.ttl", "approved.ttl", "", "", ontology.Triples.Count, facts.Triples.Count, rules.Count,
            rule.Sources.Count, warnings);
        using var data = new OpenRdfDataset(manifest, ontology, facts, rules);
        var rows = DiagnosticRdfQueryService.Execute(data, query, token);
        var subjects = rule.Sources.Select(s => s.Uri).Append(rule.Uri).ToHashSet(StringComparer.Ordinal);
        var triples = facts.Triples.Where(t => t.Subject is IUriNode u && subjects.Contains(u.Uri.AbsoluteUri)).ToArray();
        if (triples.Length > 512) throw Error("GraphTooLarge", "선택 Rule 그래프가 512개 관계를 넘습니다.");
        var nodes = new Dictionary<string, RdfGraphNode>(StringComparer.Ordinal);
        string Add(INode node)
        {
            var id = node is IUriNode uri ? uri.Uri.AbsoluteUri : "literal:" + DocumentHash.Bytes(Encoding.UTF8.GetBytes(node.ToString()!));
            var label = node is ILiteralNode literal ? literal.Value : id;
            if (id == rule.Uri) label = "Rule: " + rule.RuleId;
            var source = rule.Sources.SingleOrDefault(s => s.Uri == id)?.Reference;
            if (source is not null) label = $"PDF: {source.FileName}\n{source.ProvisionId}\n{source.PageStart}–{source.PageEnd}쪽";
            nodes.TryAdd(id, new(id, label, node is ILiteralNode, source)); return id;
        }
        var edges = triples.Select(t => new RdfGraphEdge(Add(t.Subject), ((IUriNode)t.Predicate).Uri.AbsoluteUri, Add(t.Object))).ToArray();
        if (Run(datasetId, s => s, token).GenerationId != state.GenerationId) throw Error("StaleEvidence", "그래프를 읽는 동안 승인 상태가 바뀌었습니다.");
        return new ApprovedRuleInspection(state.GenerationId, rule.Uri, rule.RuleId, rule.Summary, query.ToString(), rows,
            nodes.Values.ToList().AsReadOnly(), Array.AsReadOnly(edges));
    }, token);
}

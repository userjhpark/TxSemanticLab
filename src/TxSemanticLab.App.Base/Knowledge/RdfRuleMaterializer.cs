using System.Globalization;
using System.Text;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.App.Base.Knowledge;

internal static class RdfRuleMaterializer
{
    internal static string Digest(RdfRuleDraft draft) => DocumentHash.Bytes(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(draft));
    internal static string Digest(RuleCandidate candidate) => candidate.Structured is null ? Digest(candidate.Draft) :
        DocumentHash.Bytes(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { ContractVersion = 2, candidate.Draft, candidate.Structured }));

    internal static RuleCandidate[] Publishable(IEnumerable<RuleCandidate> candidates)
    {
        var approved = candidates.Where(c => c.Status == RuleReviewStatus.Approved && !c.NeedsSourceRefresh).ToDictionary(c => c.Draft.RuleId, StringComparer.Ordinal);
        // A structured Rule cannot publish an incomplete interpretation containing unapproved references.
        bool changed;
        do
        {
            changed = false;
            foreach (var c in approved.Values.ToArray())
                if (c.Structured is not null && c.Structured.ReferencedRuleIds.Any(id => !approved.TryGetValue(id, out var target) || target.Structured?.PackageDigest != c.Structured.PackageDigest))
                { approved.Remove(c.Draft.RuleId); changed = true; }
        } while (changed);
        return approved.Values.OrderBy(c => c.Draft.RuleId, StringComparer.Ordinal).ToArray();
    }

    internal static IGraph BuildOntology(IEnumerable<RuleCandidate> candidates)
    {
        var graph = RdfVocabulary.Parse(Encoding.UTF8.GetBytes(RdfVocabulary.OntologyTurtle), "ontology", RdfVocabulary.OntologyGraph);
        foreach (var binding in Publishable(candidates).Where(c => c.Structured is not null).Select(c => c.Structured!).DistinctBy(b => b.Files.Single(f => f.FileName == "schema.ttl").Sha256))
        {
            using var schema = StructuredReviewContract.Parse(Encoding.UTF8.GetBytes(binding.SchemaTurtle), "review-schema");
            graph.Merge(schema);
        }
        return graph;
    }

    internal static IGraph Build(string datasetId, IEnumerable<RuleCandidate> candidates)
    {
        var published = Publishable(candidates);
        var graph = Build(datasetId, published.Select(c => c.Draft));
        foreach (var candidate in published.Where(c => c.Structured is not null))
        {
            var binding = candidate.Structured!;
            using var detailed = StructuredReviewContract.Parse(Encoding.UTF8.GetBytes(binding.RuleTurtle), "reviewed-rule");
            var typed = new VDS.RDF.UriNode(new Uri(binding.RuleUri));
            detailed.Retract(detailed.GetTriplesWithSubjectPredicate(typed, StructuredRuleGraph.Term("status")).ToArray());
            detailed.Assert(typed, StructuredRuleGraph.Term("status"), detailed.CreateLiteralNode("Approved", new Uri(RdfVocabulary.XsdString)));
            graph.Merge(detailed);
            var rule = RdfVocabulary.Node("urn:txsemanticlab:rule:" + Hash(datasetId + "\n" + candidate.Draft.RuleId));
            graph.Assert(rule, RdfVocabulary.Term("structuredRule"), typed);
            graph.Assert(rule, RdfVocabulary.Term("reviewPackageDigest"), graph.CreateLiteralNode(binding.PackageDigest, new Uri(RdfVocabulary.XsdString)));
        }
        return graph;
    }

    internal static IGraph Build(string datasetId, IEnumerable<RdfRuleDraft> drafts)
    {
        var graph = new Graph(RdfVocabulary.Node(RdfVocabulary.FactsGraph));
        foreach (var draft in drafts)
        {
            var rule = RdfVocabulary.Node("urn:txsemanticlab:rule:" + Hash(datasetId + "\n" + draft.RuleId));
            graph.Assert(rule, RdfVocabulary.Node(RdfVocabulary.RdfType), RdfVocabulary.Term("Rule"));
            Text(rule, "ruleId", draft.RuleId); Text(rule, "summary", draft.Summary);
            foreach (var source in draft.Sources)
            {
                var node = RdfVocabulary.Node("urn:txsemanticlab:source:" + Hash(System.Text.Json.JsonSerializer.Serialize(source)));
                graph.Assert(rule, RdfVocabulary.Term("source"), node);
                graph.Assert(node, RdfVocabulary.Node(RdfVocabulary.RdfType), RdfVocabulary.Term("SourceReference"));
                Text(node, "documentId", source.DocumentId); Text(node, "snapshotId", source.SnapshotId);
                Text(node, "revision", source.Revision); Text(node, "provisionId", source.ProvisionId);
                Text(node, "pdfFileName", source.FileName); Text(node, "fileSha256", source.FileSha256);
                Text(node, "contentHash", source.ContentHash);
                Integer(node, "pageStart", source.PageStart); Integer(node, "pageEnd", source.PageEnd);
            }
        }
        return graph;
        void Text(INode subject, string name, string value) => graph.Assert(subject, RdfVocabulary.Term(name),
            graph.CreateLiteralNode(value, new Uri(RdfVocabulary.XsdString)));
        void Integer(INode subject, string name, int value) => graph.Assert(subject, RdfVocabulary.Term(name),
            graph.CreateLiteralNode(value.ToString(CultureInfo.InvariantCulture), new Uri("http://www.w3.org/2001/XMLSchema#integer")));
    }
    private static string Hash(string value) => DocumentHash.Bytes(Encoding.UTF8.GetBytes(value));
}

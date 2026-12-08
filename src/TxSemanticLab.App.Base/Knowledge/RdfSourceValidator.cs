using System.Globalization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.App.Base.Knowledge;

internal static class RdfSourceValidator
{
    internal static IReadOnlyList<ValidatedRule> Validate(IGraph ontology, IGraph facts,
        IDocumentRegistry registry, CancellationToken token, out IReadOnlyList<string> warnings,
        bool diagnosticsOnly = true, bool allowEmpty = false)
    {
        foreach (var type in new[] { "Rule", "SourceReference" })
            if (!ontology.ContainsTriple(new Triple(RdfVocabulary.Term(type), RdfVocabulary.Node(RdfVocabulary.RdfType), RdfVocabulary.Node(RdfVocabulary.RdfsClass))))
                throw new RdfDataException("InvalidOntology", "필수 RDFS 클래스 선언이 없습니다.", fileRole: "ontology");
        var rdfs = "http://www.w3.org/2000/01/rdf-schema#";
        if (!ontology.ContainsTriple(new Triple(RdfVocabulary.Term("source"), RdfVocabulary.Node(rdfs + "domain"), RdfVocabulary.Term("Rule"))) ||
            !ontology.ContainsTriple(new Triple(RdfVocabulary.Term("source"), RdfVocabulary.Node(rdfs + "range"), RdfVocabulary.Term("SourceReference"))))
            throw new RdfDataException("InvalidOntology", "출처 관계의 domain/range 선언이 없습니다.", fileRole: "ontology");

        var documents = new Dictionary<string, DocumentSnapshot>(StringComparer.Ordinal);
        var sources = new Dictionary<string, ValidatedSource>(StringComparer.Ordinal);
        var collectedWarnings = new HashSet<string>(StringComparer.Ordinal)
        {
            diagnosticsOnly ? "DiagnosticsOnly: stage 5 data has no approval attestation and must not be used as approved facts." :
                "LocallyReviewed: per-Rule review is recorded locally; not legal validation or identity authentication.",
            "NoEntailment: explicit triple matching only; no RDFS/OWL inference or legal validation."
        };
        var ruleNodes = facts.GetTriplesWithPredicateObject(RdfVocabulary.Node(RdfVocabulary.RdfType), RdfVocabulary.Term("Rule"))
            .Select(triple => triple.Subject).Distinct().ToArray();
        if (ruleNodes.Length == 0 && !allowEmpty) throw new RdfDataException("NoRules", "명시적으로 선언된 Rule이 없습니다.", fileRole: "facts");

        // Validate typed sources, including orphan sources, before publishing the dataset.
        foreach (var source in facts.GetTriplesWithPredicateObject(RdfVocabulary.Node(RdfVocabulary.RdfType), RdfVocabulary.Term("SourceReference")).Select(t => t.Subject).Distinct())
            ValidateSource(source);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var rules = new List<ValidatedRule>();
        foreach (var node in ruleNodes)
        {
            token.ThrowIfCancellationRequested();
            var uri = UriValue(node);
            var id = Text(facts, node, "ruleId");
            if (!ids.Add(id)) throw new RdfDataException("DuplicateRuleId", "RuleId가 중복됩니다.");
            var summary = Text(facts, node, "summary", allowLanguage: true);
            var links = facts.GetTriplesWithSubjectPredicate(node, RdfVocabulary.Term("source")).Select(t => t.Object).Distinct().ToArray();
            if (links.Length == 0) throw new RdfDataException("MissingSource", "Rule에 원문 출처가 없습니다.");
            rules.Add(new ValidatedRule(uri, id, summary, links.Select(ValidateSource).ToArray()));
        }
        warnings = collectedWarnings.Order(StringComparer.Ordinal).ToArray();
        return rules.AsReadOnly();

        ValidatedSource ValidateSource(INode source)
        {
            token.ThrowIfCancellationRequested();
            var uri = UriValue(source);
            if (sources.TryGetValue(uri, out var cached)) return cached;
            if (!facts.ContainsTriple(new Triple(source, RdfVocabulary.Node(RdfVocabulary.RdfType), RdfVocabulary.Term("SourceReference"))))
                throw new RdfDataException("InvalidSource", "출처에 SourceReference 타입이 필요합니다.");
            var docId = Text(facts, source, "documentId");
            if (!documents.TryGetValue(docId, out var document))
            {
                document = registry.LoadCurrentAsync(docId, token).GetAwaiter().GetResult()
                    ?? throw new RdfDataException("UnknownDocument", "등록된 문서 ID가 아닙니다.");
                documents.Add(docId, document);
                foreach (var warning in document.Warnings) collectedWarnings.Add(warning);
            }
            var revision = Text(facts, source, "revision");
            if (Text(facts, source, "snapshotId") != document.SnapshotId || revision != document.Revision ||
                Text(facts, source, "fileSha256") != document.FileSha256)
                throw new RdfDataException("StaleSource", "RDF 출처가 현재 문서 등록 버전과 다릅니다.");
            var provisionId = Text(facts, source, "provisionId");
            var chunk = document.Chunks.SingleOrDefault(c => c.ProvisionId == provisionId);
            if (chunk is null) throw new RdfDataException("UnknownProvision", "등록 문서에 해당 조항/청크 ID가 없습니다.");
            var fileName = Text(facts, source, "pdfFileName");
            var start = Integer(facts, source, "pageStart");
            var end = Integer(facts, source, "pageEnd");
            if (fileName != document.FileName || start != chunk.PageStart || end != chunk.PageEnd ||
                Text(facts, source, "contentHash") != chunk.ContentHash)
                throw new RdfDataException("SourceMismatch", "RDF의 파일명·페이지·조항 해시가 등록된 원문 출처와 다릅니다.");
            var result = new ValidatedSource(uri, new SourceReference(docId, revision, provisionId, fileName, start, end));
            sources.Add(uri, result);
            return result;
        }
    }

    internal static string UriValue(INode node) => node is IUriNode uri ? uri.Uri.AbsoluteUri : throw new RdfDataException("InvalidNode", "Rule과 출처에는 URI 식별자가 필요합니다.");
    private static INode One(IGraph graph, INode subject, string property)
    {
        var values = graph.GetTriplesWithSubjectPredicate(subject, RdfVocabulary.Term(property)).Select(t => t.Object).ToArray();
        if (values.Length != 1) throw new RdfDataException("InvalidShape", "필수 속성이 없거나 단일 값 속성이 중복됩니다.");
        return values[0];
    }
    private static string Text(IGraph graph, INode subject, string property, bool allowLanguage = false)
    {
        if (One(graph, subject, property) is not ILiteralNode literal || string.IsNullOrWhiteSpace(literal.Value) ||
            !allowLanguage && (!string.IsNullOrEmpty(literal.Language) || literal.DataType?.AbsoluteUri != RdfVocabulary.XsdString) ||
            allowLanguage && literal.DataType?.AbsoluteUri is not (RdfVocabulary.XsdString or "http://www.w3.org/1999/02/22-rdf-syntax-ns#langString"))
            throw new RdfDataException("InvalidLiteral", "식별자와 출처에는 비어 있지 않은 문자열 리터럴이 필요합니다.");
        return literal.Value;
    }
    private static int Integer(IGraph graph, INode subject, string property)
    {
        if (One(graph, subject, property) is not ILiteralNode literal ||
            literal.DataType?.AbsoluteUri is not ("http://www.w3.org/2001/XMLSchema#integer" or "http://www.w3.org/2001/XMLSchema#int") ||
            !int.TryParse(literal.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 1)
            throw new RdfDataException("InvalidLiteral", "페이지에는 양의 정수 리터럴이 필요합니다.");
        return value;
    }
}

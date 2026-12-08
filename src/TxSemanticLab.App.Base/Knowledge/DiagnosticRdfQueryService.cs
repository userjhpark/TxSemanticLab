using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;

namespace TxSemanticLab.App.Base.Knowledge;

/// <summary>Explicit stage-5 diagnostics only. This is not an approved-fact answer service.</summary>
public sealed class DiagnosticRdfQueryService : IRdfQueryService
{
    private readonly LocalRdfDatasetStore datasets;
    public DiagnosticRdfQueryService(LocalRdfDatasetStore datasets) => this.datasets = datasets ?? throw new ArgumentNullException(nameof(datasets));

    public Task<IReadOnlyList<Evidence>> QueryAsync(RdfQueryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (datasetId, query) = CreateQuery(request);
        return Task.Run<IReadOnlyList<Evidence>>(() =>
        {
            using var data = datasets.Open(datasetId, cancellationToken);
            return Execute(data, query, cancellationToken);
        }, cancellationToken);
    }

    internal static IReadOnlyList<Evidence> Execute(OpenRdfDataset data, SparqlQuery query, CancellationToken cancellationToken)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Rdf.SparqlExecute");
            using var store = new TripleStore();
            store.Add(data.Ontology);
            store.Add(data.Facts);
            var dataset = new InMemoryDataset(store, false);
            var processor = new LeviathanQueryProcessor(dataset, options => options.QueryExecutionTimeout = 5000);
            cancellationToken.ThrowIfCancellationRequested();
            SparqlResultSet result;
            try
            {
                result = processor.ProcessQuery(query) as SparqlResultSet
                    ?? throw new RdfDataException("UnexpectedQueryResult", "SELECT 결과가 아닙니다.");
            }
            catch (RdfDataException) { throw; }
            catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
            {
                throw new RdfDataException("QueryFailed", "로컬 SPARQL 조회에 실패했습니다.", ex);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Count > 100) throw new RdfDataException("TooManyResults", "결과가 100건을 넘습니다. 조항 또는 Rule ID로 범위를 좁히세요.");
            var rules = data.Rules.ToDictionary(rule => rule.Uri, StringComparer.Ordinal);
            return result.Select((row, index) =>
            {
                var uri = RdfSourceValidator.UriValue(row["rule"]);
                var sourceUri = RdfSourceValidator.UriValue(row["source"]);
                var rule = rules[uri];
                var source = rule.Sources.Single(s => s.Uri == sourceUri);
                return new Evidence("R" + (index + 1).ToString("D2"), rule.Summary, source.Reference, data.Manifest.Warnings,
                    new RdfEvidenceSource(data.Manifest.DatasetId, data.Manifest.VersionId, rule.RuleId, rule.Uri,
                        data.Manifest.RdfFileName, data.Manifest.OntologyFileName));
            }).ToArray();
    }

    internal static (string DatasetId, SparqlQuery Query) CreateQuery(RdfQueryRequest request)
    {
        var fields = request.TemplateId switch
        {
            "rules-by-document-v1" => new[] { "datasetId", "documentId" },
            "rules-by-provision-v1" => new[] { "datasetId", "documentId", "provisionId" },
            "rules-by-id-v1" => new[] { "datasetId", "ruleId" },
            _ => throw new RdfDataException("UnknownTemplate", "허용된 SPARQL 템플릿 ID가 아닙니다.")
        };
        if (!fields.Order().SequenceEqual(request.Slots.Keys.Order()) || request.Slots.Values.Any(value => value.Length > 1024))
            throw new RdfDataException("InvalidSlots", "템플릿 슬롯이 누락·추가되었거나 너무 깁니다.");
        var text = new SparqlParameterizedString();
        text.Namespaces.AddNamespace("lab", new Uri(RdfVocabulary.Namespace));
        var filter = request.TemplateId switch
        {
            "rules-by-document-v1" => "?source lab:documentId @documentId .",
            "rules-by-provision-v1" => "?source lab:documentId @documentId ; lab:provisionId ?matchedProvision . FILTER(?matchedProvision = @provisionId || STRSTARTS(?matchedProvision, CONCAT(@provisionId, \"/\")))",
            _ => "?rule lab:ruleId @ruleId ."
        };
        text.CommandText = $"SELECT ?rule ?source ?ruleId WHERE {{ GRAPH <{RdfVocabulary.FactsGraph}> {{ ?rule a lab:Rule ; lab:ruleId ?ruleId ; lab:source ?source . {filter} }} }} ORDER BY ?ruleId STR(?source) LIMIT 101";
        foreach (var field in fields.Where(field => field != "datasetId")) text.SetLiteral(field, request.Slots[field], false);
        var query = new SparqlQueryParser().ParseFromString(text.ToString());
        return (request.Slots["datasetId"], query);
    }
}

using VDS.RDF;
using VDS.RDF.Parsing;

namespace TxSemanticLab.App.Base.Knowledge;

/// <summary>Minimal source-linked research vocabulary, not a complete employment ontology.</summary>
public static class RdfVocabulary
{
    public const string Namespace = "urn:txsemanticlab:knowledge:v1:";
    public const string OntologyGraph = "urn:txsemanticlab:graph:ontology";
    public const string FactsGraph = "urn:txsemanticlab:graph:facts";
    public const string RdfType = "http://www.w3.org/1999/02/22-rdf-syntax-ns#type";
    public const string RdfsClass = "http://www.w3.org/2000/01/rdf-schema#Class";
    public const string XsdString = "http://www.w3.org/2001/XMLSchema#string";
    public const string DiagnosticsOnly = "DiagnosticsOnly";

    public static string OntologyTurtle => """
        @prefix lab: <urn:txsemanticlab:knowledge:v1:> .
        @prefix rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> .
        @prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .
        @prefix xsd: <http://www.w3.org/2001/XMLSchema#> .
        lab:Rule a rdfs:Class ; rdfs:label "Source-linked research rule" .
        lab:SourceReference a rdfs:Class ; rdfs:label "Registered PDF provision reference" .
        lab:source a rdf:Property ; rdfs:domain lab:Rule ; rdfs:range lab:SourceReference .
        lab:ruleId a rdf:Property ; rdfs:domain lab:Rule ; rdfs:range xsd:string .
        lab:summary a rdf:Property ; rdfs:domain lab:Rule ; rdfs:range xsd:string .
        """ + "\n" + string.Join("\n", new[] { "documentId", "snapshotId", "revision", "provisionId", "pdfFileName", "contentHash", "fileSha256" }
            .Select(name => $"lab:{name} a rdf:Property ; rdfs:domain lab:SourceReference ; rdfs:range xsd:string .")) + "\n" + """
        lab:pageStart a rdf:Property ; rdfs:domain lab:SourceReference ; rdfs:range xsd:integer .
        lab:pageEnd a rdf:Property ; rdfs:domain lab:SourceReference ; rdfs:range xsd:integer .
        """;

    public static async Task WriteOntologyAsync(string localPath, CancellationToken cancellationToken = default)
    {
        await using var file = new FileStream(localPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await using var writer = new StreamWriter(file, new System.Text.UTF8Encoding(false));
        await writer.WriteAsync(OntologyTurtle.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    internal static IUriNode Node(string uri) => new UriNode(new Uri(uri));
    internal static IUriNode Term(string name) => Node(Namespace + name);

    internal static IGraph Parse(byte[] bytes, string role, string graphName)
    {
        var graph = new Graph(Node(graphName));
        try
        {
            // Explicit Turtle parsing from local bytes never dereferences RDF identifiers or owl:imports.
            using var text = new StringReader(new System.Text.UTF8Encoding(false, true).GetString(bytes));
            new TurtleParser(TurtleSyntax.W3C, true).Load(graph, text);
            return graph;
        }
        catch (RdfParseException ex)
        {
            graph.Dispose();
            throw new RdfDataException("InvalidTurtle", "TTL 구문을 읽지 못했습니다.", ex, role,
                ex.StartLine > 0 ? ex.StartLine : null, ex.StartPosition > 0 ? ex.StartPosition : null);
        }
        catch { graph.Dispose(); throw; }
    }
}

using System.Globalization;
using System.Text;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Writing;

namespace TxSemanticLab.Test.Win.Knowledge;

internal static class RdfFixture
{
    internal static IUriNode UriNode(string uri) => new UriNode(new Uri(uri));
    internal static IUriNode Term(string name) => UriNode(RdfVocabulary.Namespace + name);

    internal static INode AddRule(IGraph graph, string ruleId, string summary,
        params (DocumentSnapshot Snapshot, DocumentChunk Chunk)[] sources)
    {
        var rule = UriNode("urn:synthetic:rule:" + DocumentHash.Bytes(Encoding.UTF8.GetBytes(ruleId)));
        graph.Assert(rule, UriNode(RdfVocabulary.RdfType), Term("Rule"));
        Set(graph, rule, "ruleId", ruleId);
        Set(graph, rule, "summary", summary);
        foreach (var (snapshot, chunk) in sources)
        {
            var source = UriNode("urn:synthetic:source:" + DocumentHash.Bytes(Encoding.UTF8.GetBytes(chunk.ChunkId)));
            graph.Assert(rule, Term("source"), source);
            graph.Assert(source, UriNode(RdfVocabulary.RdfType), Term("SourceReference"));
            Set(graph, source, "documentId", snapshot.DocumentId);
            Set(graph, source, "snapshotId", snapshot.SnapshotId);
            Set(graph, source, "revision", snapshot.Revision);
            Set(graph, source, "provisionId", chunk.ProvisionId);
            Set(graph, source, "pdfFileName", snapshot.FileName);
            Set(graph, source, "fileSha256", snapshot.FileSha256);
            Set(graph, source, "contentHash", chunk.ContentHash);
            SetInteger(graph, source, "pageStart", chunk.PageStart);
            SetInteger(graph, source, "pageEnd", chunk.PageEnd);
        }
        return rule;
    }

    internal static void Set(IGraph graph, INode subject, string property, string value)
    {
        graph.Retract(graph.GetTriplesWithSubjectPredicate(subject, Term(property)).ToArray());
        graph.Assert(subject, Term(property), graph.CreateLiteralNode(value, new Uri(RdfVocabulary.XsdString)));
    }
    internal static void SetInteger(IGraph graph, INode subject, string property, int value)
    {
        graph.Retract(graph.GetTriplesWithSubjectPredicate(subject, Term(property)).ToArray());
        graph.Assert(subject, Term(property), graph.CreateLiteralNode(value.ToString(CultureInfo.InvariantCulture), new Uri("http://www.w3.org/2001/XMLSchema#integer")));
    }
    internal static IGraph Read(string path)
    {
        var graph = new Graph();
        new TurtleParser(TurtleSyntax.W3C, true).Load(graph, path);
        return graph;
    }
    internal static void Save(IGraph graph, string path) => new CompressingTurtleWriter().Save(graph, path);

    internal sealed class Registry : IDocumentRegistry
    {
        internal Dictionary<string, DocumentSnapshot> Documents { get; } = [];
        internal Action? OnLoad { get; set; }
        public Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default)
        {
            OnLoad?.Invoke();
            return Task.FromResult(Documents.GetValueOrDefault(documentId));
        }
        public Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

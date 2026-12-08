using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed class RdfDataException : Exception
{
    public RdfDataException(string code, string message, Exception? innerException = null,
        string? fileRole = null, int? line = null, int? position = null) : base(message, innerException)
    {
        Code = code; FileRole = fileRole; Line = line; Position = position;
    }
    public string Code { get; }
    public string? FileRole { get; }
    public int? Line { get; }
    public int? Position { get; }
}

public sealed record RdfImportRequest(string DatasetId, string OntologyPath, string FactsPath);
public sealed record RdfDatasetManifest(int SchemaVersion, string DatasetId, string VersionId, string? PreviousVersionId,
    DateTimeOffset CreatedAt, string Purpose, string OntologyFileName, string RdfFileName,
    string OntologySha256, string FactsSha256, int OntologyTriples, int FactsTriples,
    int RuleCount, int SourceCount, IReadOnlyList<string> Warnings);
public sealed record RdfDatasetExport(string OntologyPath, string FactsPath, string SourceVersionId);
internal sealed record ValidatedSource(string Uri, SourceReference Reference);
internal sealed record ValidatedRule(string Uri, string RuleId, string Summary, IReadOnlyList<ValidatedSource> Sources);
internal sealed record OpenRdfDataset(RdfDatasetManifest Manifest, VDS.RDF.IGraph Ontology, VDS.RDF.IGraph Facts,
    IReadOnlyList<ValidatedRule> Rules) : IDisposable
{
    public void Dispose() { Ontology.Dispose(); Facts.Dispose(); }
}

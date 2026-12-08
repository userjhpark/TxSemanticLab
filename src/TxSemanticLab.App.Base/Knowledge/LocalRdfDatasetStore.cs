using System.Text;
using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using VDS.RDF.Writing;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed class LocalRdfDatasetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string root;
    private readonly IDocumentRegistry documents;

    public LocalRdfDatasetStore(string root, IDocumentRegistry documents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        this.root = Path.GetFullPath(root);
        if (this.root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new RdfDataException("LocalFilesOnly", "RDF 저장소에는 로컬 폴더만 지원합니다.");
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
    }

    public Task<RdfDatasetManifest> ImportAsync(RdfImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DatasetId);
        return Task.Run(() => Import(request, cancellationToken), cancellationToken);
    }

    public Task<RdfDatasetManifest> GetInfoAsync(string datasetId, CancellationToken cancellationToken = default) =>
        Task.Run(() => { using var data = Open(datasetId, cancellationToken); return data.Manifest; }, cancellationToken);

    public Task<RdfDatasetExport> ExportAsync(string datasetId, string outputDirectory, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            using var data = Open(datasetId, cancellationToken);
            var target = Path.GetFullPath(outputDirectory);
            if (Directory.Exists(target)) throw new RdfDataException("ExportExists", "내보내기에는 새로운 로컬 폴더를 지정하세요.");
            if (target.StartsWith(@"\\", StringComparison.Ordinal)) throw new RdfDataException("LocalFilesOnly", "로컬 폴더만 지원합니다.");
            Directory.CreateDirectory(target);
            var ontology = Path.Combine(target, "ontology.ttl");
            var facts = Path.Combine(target, "facts.ttl");
            new CompressingTurtleWriter().Save(data.Ontology, ontology);
            cancellationToken.ThrowIfCancellationRequested();
            new CompressingTurtleWriter().Save(data.Facts, facts);
            return new RdfDatasetExport(ontology, facts, data.Manifest.VersionId);
        }, cancellationToken);

    private RdfDatasetManifest Import(RdfImportRequest request, CancellationToken token)
    {
        var ontologyPath = LocalTtlPath(request.OntologyPath);
        var factsPath = LocalTtlPath(request.FactsPath);
        if (string.Equals(ontologyPath, factsPath, StringComparison.OrdinalIgnoreCase))
            throw new RdfDataException("SeparateFilesRequired", "온톨로지와 사실 TTL을 별도 파일로 지정하세요.");
        var directory = DatasetDirectory(request.DatasetId);
        Directory.CreateDirectory(directory);
        FileStream held;
        try { held = new FileStream(Path.Combine(directory, ".import.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new RdfDataException("DatasetBusy", "다른 RDF 가져오기가 진행 중입니다.", ex); }
        using var heldLock = held;
        var versionId = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(directory, ".staging-" + versionId);
        var pointerTemp = Path.Combine(directory, "current." + versionId + ".tmp");
        try
        {
            token.ThrowIfCancellationRequested();
            var ontologyBytes = File.ReadAllBytes(ontologyPath);
            var factsBytes = File.ReadAllBytes(factsPath);
            using var ontology = RdfVocabulary.Parse(ontologyBytes, "ontology", RdfVocabulary.OntologyGraph);
            using var facts = RdfVocabulary.Parse(factsBytes, "facts", RdfVocabulary.FactsGraph);
            var rules = RdfSourceValidator.Validate(ontology, facts, documents, token, out var warnings);
            var previousId = ReadCurrentId(directory, allowMissing: true);
            var manifest = new RdfDatasetManifest(1, request.DatasetId, versionId, previousId, DateTimeOffset.UtcNow,
                RdfVocabulary.DiagnosticsOnly, Path.GetFileName(ontologyPath), Path.GetFileName(factsPath),
                DocumentHash.Bytes(ontologyBytes), DocumentHash.Bytes(factsBytes), ontology.Triples.Count, facts.Triples.Count,
                rules.Count, rules.SelectMany(r => r.Sources).Select(s => s.Uri).Distinct().Count(), warnings);
            Directory.CreateDirectory(staging);
            WriteBytes(Path.Combine(staging, "ontology.ttl"), ontologyBytes);
            WriteBytes(Path.Combine(staging, "facts.ttl"), factsBytes);
            WriteBytes(Path.Combine(staging, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions));
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(directory, "versions"));
            Directory.Move(staging, Path.Combine(directory, "versions", versionId));
            WriteBytes(pointerTemp, JsonSerializer.SerializeToUtf8Bytes(versionId));
            token.ThrowIfCancellationRequested();
            var pointer = Path.Combine(directory, "current.json");
            if (File.Exists(pointer)) File.Replace(pointerTemp, pointer, null);
            else File.Move(pointerTemp, pointer);
            return manifest;
        }
        catch (OperationCanceledException) { throw; }
        catch (RdfDataException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new RdfDataException("DatasetImportFailed", "RDF 가져오기에 실패했습니다. 마지막 정상 데이터셋은 유지됩니다.", ex);
        }
        finally
        {
            try
            {
                File.Delete(pointerTemp);
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal OpenRdfDataset Open(string datasetId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        VDS.RDF.IGraph? ontology = null;
        VDS.RDF.IGraph? facts = null;
        try
        {
            var directory = DatasetDirectory(datasetId);
            var id = ReadCurrentId(directory, allowMissing: false)!;
            var version = Path.Combine(directory, "versions", id);
            var manifest = JsonSerializer.Deserialize<RdfDatasetManifest>(File.ReadAllText(Path.Combine(version, "manifest.json")))
                ?? throw new RdfDataException("InvalidManifest", "RDF 메타데이터가 없습니다.");
            var ontologyBytes = File.ReadAllBytes(Path.Combine(version, "ontology.ttl"));
            var factsBytes = File.ReadAllBytes(Path.Combine(version, "facts.ttl"));
            if (manifest.SchemaVersion != 1 || manifest.DatasetId != datasetId || manifest.VersionId != id ||
                manifest.Purpose != RdfVocabulary.DiagnosticsOnly || manifest.OntologySha256 != DocumentHash.Bytes(ontologyBytes) ||
                manifest.FactsSha256 != DocumentHash.Bytes(factsBytes))
                throw new RdfDataException("DatasetIntegrityFailed", "RDF 파일 또는 데이터셋 메타데이터 무결성 검증에 실패했습니다.");
            ontology = RdfVocabulary.Parse(ontologyBytes, "ontology", RdfVocabulary.OntologyGraph);
            facts = RdfVocabulary.Parse(factsBytes, "facts", RdfVocabulary.FactsGraph);
            var rules = RdfSourceValidator.Validate(ontology, facts, documents, token, out var warnings);
            if (ontology.Triples.Count != manifest.OntologyTriples || facts.Triples.Count != manifest.FactsTriples ||
                rules.Count != manifest.RuleCount || rules.SelectMany(r => r.Sources).Select(s => s.Uri).Distinct().Count() != manifest.SourceCount)
                throw new RdfDataException("DatasetIntegrityFailed", "RDF 트리플·출처 개수가 메타데이터와 다릅니다.");
            return new OpenRdfDataset(manifest with { Warnings = warnings }, ontology, facts, rules);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ontology?.Dispose(); facts?.Dispose();
            if (ex is RdfDataException or OperationCanceledException) throw;
            throw new RdfDataException("DatasetReadFailed", "RDF 데이터셋을 읽지 못했습니다.", ex);
        }
    }

    private string DatasetDirectory(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Path.Combine(root, DocumentHash.Bytes(Encoding.UTF8.GetBytes(id)));
    }
    private static string LocalTtlPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && (!uri.IsFile || uri.IsUnc))
            throw new RdfDataException("LocalFilesOnly", "로컬 TTL 파일만 지원합니다.");
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || !Path.GetExtension(full).Equals(".ttl", StringComparison.OrdinalIgnoreCase))
            throw new RdfDataException("LocalFilesOnly", "로컬 .ttl 파일만 지원합니다.");
        return full;
    }
    private static string? ReadCurrentId(string directory, bool allowMissing)
    {
        string? id;
        try
        {
            using var file = new FileStream(Path.Combine(directory, "current.json"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            id = JsonSerializer.Deserialize<string>(file);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            if (allowMissing) return null;
            throw new RdfDataException("DatasetNotLoaded", "먼저 검증용 RDF 데이터셋을 가져오세요.");
        }
        if (!Guid.TryParseExact(id, "N", out _)) throw new RdfDataException("InvalidManifest", "RDF 버전 ID가 올바르지 않습니다.");
        return id;
    }
    private static void WriteBytes(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        file.Flush(true);
    }
}

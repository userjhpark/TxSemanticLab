using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Exploration;

namespace TxSemanticLab.App.Base.Composition;

// Explicit composition root: constructor injection without a service locator or extra container.
public sealed class ApplicationServices : IDisposable
{
    private readonly IDisposable? ownedInferenceBackend;
    private readonly LocalModelCatalog? ownedModelCatalog;
    public ApplicationServices(ISettingsStore settingsStore, IDocumentRegistry? documents = null,
        DocumentSearchIndex? searchIndexes = null, IDocumentSearchService? documentSearch = null,
        LocalRdfDatasetStore? rdfDatasets = null, IRdfQueryService? rdfDiagnostics = null,
        RdfApprovalWorkflow? rdfWorkflow = null, IRdfQueryService? rdfQuery = null, LocalLlmService? localLlm = null,
        QueryOrchestrator? queries = null, EvidenceExplorerService? explorer = null, IDisposable? ownedInferenceBackend = null, LocalModelCatalog? ownedModelCatalog = null)
    {
        SettingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        Startup = new StartupService(settingsStore);
        Documents = documents;
        SearchIndexes = searchIndexes;
        DocumentSearch = documentSearch;
        RdfDatasets = rdfDatasets;
        RdfDiagnostics = rdfDiagnostics;
        RdfWorkflow = rdfWorkflow;
        RdfQuery = rdfQuery;
        LocalLlm = localLlm;
        Queries = queries;
        Explorer = explorer;
        this.ownedInferenceBackend = ownedInferenceBackend;
        this.ownedModelCatalog = ownedModelCatalog;
    }

    public ISettingsStore SettingsStore { get; }
    public StartupService Startup { get; }
    public IDocumentRegistry? Documents { get; }
    public DocumentSearchIndex? SearchIndexes { get; }
    public IDocumentSearchService? DocumentSearch { get; }
    public LocalRdfDatasetStore? RdfDatasets { get; }
    public IRdfQueryService? RdfDiagnostics { get; }
    public RdfApprovalWorkflow? RdfWorkflow { get; }
    public IRdfQueryService? RdfQuery { get; }
    public LocalLlmService? LocalLlm { get; }
    public ILlmService? Llm => LocalLlm;
    public QueryOrchestrator? Queries { get; }
    public EvidenceExplorerService? Explorer { get; }
    public void Dispose()
    {
        try { ownedInferenceBackend?.Dispose(); }
        finally { ownedModelCatalog?.Dispose(); }
    }

    public static ApplicationServices CreateDefault(string? settingsFilePath = null, string? documentDataPath = null,
        string? searchIndexPath = null, string? rdfDataPath = null, string? modelRoot = null, string? approvedReadGroupPath = null, ILlmBackend? inferenceBackend = null, bool retainVerifiedModels = false)
    {
        if (settingsFilePath is null)
        {
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localData))
                throw new InvalidOperationException("사용자 로컬 데이터 폴더를 찾지 못했습니다.");
            settingsFilePath = Path.Combine(localData, "TxSemanticLab", "Config", "settings.json");
        }
        documentDataPath ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsFilePath))!, "..", "Data", "Documents");
        var documents = new FileDocumentRegistry(documentDataPath, new PdfPigTextExtractor(), new ProvisionChunker());
        searchIndexPath ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(documentDataPath))!, "Index", "PdfSearch");
        var indexes = new DocumentSearchIndex(searchIndexPath);
        var search = new ConfiguredDocumentSearchService(new SqliteDocumentSearchService(indexes, documents),
            new LuceneDocumentSearchService(indexes, documents));
        rdfDataPath ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(documentDataPath))!, "RDF");
        var rdf = new LocalRdfDatasetStore(rdfDataPath, documents);
        var workflow = new RdfApprovalWorkflow(Path.Combine(rdfDataPath, "Workflow"), documents);
        modelRoot ??= Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(documentDataPath)))!, "Models");
        var backend = inferenceBackend ?? new GenAiLlmBackend(retainGpuModel: true, retainCpuModel: true);
        var catalog = new LocalModelCatalog(modelRoot, retainVerifiedModels);
        var llm = new LocalLlmService(catalog, backend, new LlmGenerationOptions(384, 4096));
        var approved = ApprovedRdfReadScope.Load(workflow,documents,approvedReadGroupPath);
        IRdfQueryService queryService=approvedReadGroupPath is null?new ApprovedRdfQueryService(workflow):approved;
        var queries = new QueryOrchestrator(search, queryService, llm, documents, workflow,approved);
        return new ApplicationServices(new JsonSettingsStore(settingsFilePath), documents, indexes, search,
            rdf, new DiagnosticRdfQueryService(rdf), workflow, queryService, llm, queries, new EvidenceExplorerService(documents, documents, workflow,approved), backend as IDisposable, catalog);
    }
}

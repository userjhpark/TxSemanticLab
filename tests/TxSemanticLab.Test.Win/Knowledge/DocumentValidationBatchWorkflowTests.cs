using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Query;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
public sealed class DocumentValidationBatchWorkflowTests
{
    private static async Task<RdfWorkflowSnapshot> Import(QueryFixture f, RdfApprovalWorkflow workflow, params RdfRuleDraft[] rules)
    {
        var path=Path.Combine(f.Root,Guid.NewGuid()+".json");
        await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new CandidateJson(1,rules)));
        return await workflow.ImportCandidatesAsync(QueryFixture.Dataset,path,"synthetic-reviewer","Synthetic batch validation test only");
    }
    private static DocumentSnapshot MetadataChanged(DocumentSnapshot s)=>new(s.DocumentId,s.Revision,s.FileName,s.SnapshotId,s.PreviousSnapshotId,s.ImportedAt,s.FileSha256,s.ParserVersion,s.BodyStartPage,s.Pages,s.Chunks,s.Warnings.Append("synthetic metadata change").ToArray());

    [TestMethod, DataRow(1), DataRow(2)]
    public async Task EveryRuleRetained_DocumentsReadAtBothBoundaries_NoReuseAcrossCalls(int documents)
    {
        using var f=new QueryFixture();
        var snapshots=new[]{f.Document,Search.SearchEngineTests.Snapshot(documentId:"synthetic-b")}.Take(documents).ToArray();
        foreach(var doc in snapshots)f.Registry.Documents[doc.DocumentId]=doc;
        var rules=snapshots.SelectMany(d=>Enumerable.Range(0,7).Select(i=>RdfWorkflowTests.Draft(d,d.DocumentId+"-"+i))).ToArray();
        var imported=await Import(f,f.Workflow,rules);
        var reads=0;f.Registry.OnLoad=()=>reads++;
        var state=await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        Assert.AreEqual(documents*2,reads);Assert.HasCount(documents*7,state.Candidates);
        Assert.AreEqual(JsonSerializer.Serialize(imported),JsonSerializer.Serialize(state));
        reads=0;await f.Workflow.GetStateAsync(QueryFixture.Dataset);Assert.AreEqual(documents*2,reads);
        // A later version must not reuse a snapshot from the previous operation.
        f.Registry.Documents[f.Document.DocumentId]=Search.SearchEngineTests.Snapshot(documentId:f.Document.DocumentId,revision:"Rev.2");
        var changed=await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        Assert.AreEqual(7,changed.Candidates.Count(c=>c.NeedsSourceRefresh&&c.Status==RuleReviewStatus.NeedsRevision));
        Assert.HasCount(state.History.Count+7,changed.History);
    }

    [TestMethod]
    public async Task MetadataChangedWithSameIdsAndPdfHash_FailsWholeBatchWithoutPublishingMixedState()
    {
        using var f=new QueryFixture();
        var imported=await Import(f,f.Workflow,Enumerable.Range(0,7).Select(i=>RdfWorkflowTests.Draft(f.Document,"r"+i)).ToArray());
        var reads=0;f.Registry.OnLoad=()=>{if(++reads==2)f.Registry.Documents[f.Document.DocumentId]=MetadataChanged(f.Document);};
        var ex=await Assert.ThrowsExactlyAsync<DocumentImportException>(()=>f.Workflow.GetStateAsync(QueryFixture.Dataset));
        Assert.AreEqual("SourceChangedDuringValidation",ex.Code);Assert.AreEqual(2,reads);
        f.Registry.OnLoad=null;f.Registry.Documents[f.Document.DocumentId]=f.Document;
        Assert.AreEqual(imported.GenerationId,(await f.Workflow.GetStateAsync(QueryFixture.Dataset)).GenerationId);
    }

    [TestMethod]
    public async Task CancellationAtFinalBoundary_IsNotSwallowedOrPublished()
    {
        using var f=new QueryFixture();var imported=await Import(f,f.Workflow,RdfWorkflowTests.Draft(f.Document,"a"));
        using var cancel=new CancellationTokenSource();var reads=0;
        f.Registry.OnLoad=()=>{if(++reads==2)cancel.Cancel();};
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(()=>f.Workflow.GetStateAsync(QueryFixture.Dataset,cancel.Token));
        f.Registry.OnLoad=null;Assert.AreEqual(imported.GenerationId,(await f.Workflow.GetStateAsync(QueryFixture.Dataset)).GenerationId);
    }

    [TestMethod]
    public async Task ActualRegisteredPdfTamperedAtFinalBoundary_HashCheckStillRejectsIt()
    {
        using var f=new QueryFixture();var source=Path.Combine(f.Root,"synthetic.pdf");await File.WriteAllTextAsync(source,"synthetic local PDF bytes; extractor is a test double");
        var data=Path.Combine(f.Root,"documents");var registry=new FileDocumentRegistry(data,new Extractor(),new ProvisionChunker());
        var registered=await registry.RegisterAsync(new("synthetic-file","Rev.1",source,1));var snapshot=registered.Snapshot;
        var wrapped=new OnReadRegistry(registry);var workflow=new RdfApprovalWorkflow(Path.Combine(f.Root,"file-workflow"),wrapped);
        var imported=await Import(f,workflow,Enumerable.Range(0,7).Select(i=>RdfWorkflowTests.Draft(snapshot,"r"+i)).ToArray());
        var stored=Directory.GetFiles(data,"source.pdf",SearchOption.AllDirectories).Single();var original=await File.ReadAllBytesAsync(stored);
        wrapped.Reads=0;wrapped.Before=n=>{if(n==2)File.AppendAllText(stored,"tampered");};
        var ex=await Assert.ThrowsExactlyAsync<DocumentImportException>(()=>workflow.GetStateAsync(QueryFixture.Dataset));
        Assert.AreEqual("SnapshotIntegrityFailed",ex.Code);Assert.AreEqual(2,wrapped.Reads);
        await File.WriteAllBytesAsync(stored,original);wrapped.Before=null;
        Assert.AreEqual(imported.GenerationId,(await workflow.GetStateAsync(QueryFixture.Dataset)).GenerationId);
    }

    [TestMethod]
    public async Task FailedInitialRead_InvalidatesEveryRule_AndPublishesNoApprovedFacts()
    {
        using var f=new QueryFixture();var wrapped=new OnReadRegistry(f.Registry);
        var workflow=new RdfApprovalWorkflow(Path.Combine(f.Root,"failed-read-workflow"),wrapped);
        var imported=await Import(f,workflow,Enumerable.Range(0,7).Select(i=>RdfWorkflowTests.Draft(f.Document,"r"+i)).ToArray());
        wrapped.Reads=0;wrapped.Failure=new IOException("Synthetic source unavailable");
        var state=await workflow.GetStateAsync(QueryFixture.Dataset);
        Assert.AreEqual(1,wrapped.Reads);
        Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.NeedsRevision&&c.NeedsSourceRefresh));
        Assert.HasCount(imported.History.Count+7,state.History);
        var request=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{{"datasetId",QueryFixture.Dataset},{"documentId",f.Document.DocumentId}});
        Assert.IsEmpty(await new ApprovedRdfQueryService(workflow).QueryAsync(request));
    }

    private sealed class Extractor:IPdfTextExtractor
    {
        public string Version=>"synthetic-only";
        public IReadOnlyList<PdfPageText> Extract(Stream pdf,CancellationToken cancellationToken=default)=>Search.SearchEngineTests.Snapshot().Pages;
    }
    private sealed class OnReadRegistry(IDocumentRegistry inner):IDocumentRegistry
    {
        internal int Reads;internal Action<int>? Before;internal Exception? Failure;
        public Task<DocumentSnapshot?> LoadCurrentAsync(string id,CancellationToken token=default){Reads++;Before?.Invoke(Reads);return Failure is null?inner.LoadCurrentAsync(id,token):Task.FromException<DocumentSnapshot?>(Failure);}
        public Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string id,CancellationToken token=default)=>throw new NotSupportedException();
    }
}

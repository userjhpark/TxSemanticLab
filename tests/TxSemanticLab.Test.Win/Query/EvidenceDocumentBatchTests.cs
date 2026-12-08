using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class EvidenceDocumentBatchTests
{
    private static Evidence[] Hits(QueryFixture f)=>Enumerable.Range(1,14).Select(i=>new Evidence("P"+i.ToString("D2"),f.Search.Rows[0].Content,f.Search.Rows[0].Source)).ToArray();
    private static VerifiedEvidence Bound(DocumentSnapshot s,int id,string? snapshot=null,string? hash=null)
    {
        var c=s.Chunks.First(c=>c.Kind==DocumentChunkKind.Article);
        return new(new Evidence("P"+id.ToString("D2"),c.Content,new(s.DocumentId,s.Revision,c.ProvisionId,s.FileName,c.PageStart,c.PageEnd)),snapshot??s.SnapshotId,hash??s.FileSha256,null);
    }
    private static DocumentSnapshot MetadataChanged(DocumentSnapshot s)=>new(s.DocumentId,s.Revision,s.FileName,s.SnapshotId,s.PreviousSnapshotId,s.ImportedAt,s.FileSha256,s.ParserVersion,s.BodyStartPage,s.Pages,s.Chunks,s.Warnings.Append("synthetic metadata change").ToArray());

    [TestMethod]
    public async Task ManyPdfHits_ReadOneDocumentAtBothBoundaries_KeepParentContextAndDeduplication()
    {
        using var f=new QueryFixture();var validator=new EvidenceValidator(f.Registry,f.Workflow);var reads=0;f.Registry.OnLoad=()=>reads++;
        var result=await validator.ValidateAsync(Hits(f),AnswerKind.Pdf,f.Scope);
        Assert.AreEqual(2,reads);Assert.HasCount(1,result);Assert.AreEqual(f.Search.Rows[0].Content,result[0].Evidence.Content);
        reads=0;await validator.ValidateAsync(Hits(f),AnswerKind.Pdf,f.Scope);Assert.AreEqual(2,reads);
    }

    [TestMethod,DataRow(false),DataRow(true)]
    public async Task InvalidLaterHit_IsStillCheckedEvenWhenItWouldBeDeduplicated(bool wrongPage)
    {
        using var f=new QueryFixture();var hits=Hits(f);var source=hits[^1].Source;
        hits[^1]=wrongPage?new(hits[^1].Id,hits[^1].Content,new(source.DocumentId,source.Revision,source.ProvisionId,source.FileName,source.PageStart+9,source.PageEnd+9)):new(hits[^1].Id,"forged later content",source);
        var ex=await Assert.ThrowsExactlyAsync<QueryValidationException>(()=>new EvidenceValidator(f.Registry,f.Workflow).ValidateAsync(hits,AnswerKind.Pdf,f.Scope));
        Assert.AreEqual(wrongPage?"SourceMismatch":"PdfContentMismatch",ex.Code);
    }

    [TestMethod,DataRow(1),DataRow(2)]
    public async Task RevalidationReadsEachDocumentTwice_AndNextCallRejectsAChangedVersion(int count)
    {
        using var f=new QueryFixture();var docs=new[]{f.Document,Search.SearchEngineTests.Snapshot(documentId:"synthetic-b")}.Take(count).ToArray();
        foreach(var doc in docs)f.Registry.Documents[doc.DocumentId]=doc;
        var items=docs.SelectMany((s,i)=>Enumerable.Range(1,7).Select(n=>Bound(s,i*7+n))).ToArray();
        var validator=new EvidenceValidator(f.Registry,f.Workflow);var reads=0;f.Registry.OnLoad=()=>reads++;
        await validator.RevalidateAsync(items,f.Scope);Assert.AreEqual(2*count,reads);
        f.Registry.Documents[f.Document.DocumentId]=Search.SearchEngineTests.Snapshot(documentId:f.Document.DocumentId,revision:"Rev.2");
        var ex=await Assert.ThrowsExactlyAsync<QueryValidationException>(()=>validator.RevalidateAsync(items,f.Scope));Assert.AreEqual("SourceChangedDuringQuery",ex.Code);
    }

    [TestMethod,DataRow(false),DataRow(true)]
    public async Task EveryEvidenceBindingIsChecked_NotOnlyTheFirstForADocument(bool hash)
    {
        using var f=new QueryFixture();var items=Enumerable.Range(1,14).Select(i=>Bound(f.Document,i)).ToArray();
        items[^1]=Bound(f.Document,14,snapshot:hash?null:"stale-snapshot",hash:hash?"stale-hash":null);
        var ex=await Assert.ThrowsExactlyAsync<QueryValidationException>(()=>new EvidenceValidator(f.Registry,f.Workflow).RevalidateAsync(items,f.Scope));
        Assert.AreEqual("SourceChangedDuringQuery",ex.Code);
    }

    [TestMethod,DataRow(false),DataRow(true)]
    public async Task EndBoundaryRejectsMetadataChange_EvenWithSameSnapshotIdAndPdfHash(bool revalidate)
    {
        using var f=new QueryFixture();var validator=new EvidenceValidator(f.Registry,f.Workflow);var reads=0;
        f.Registry.OnLoad=()=>{if(++reads==2)f.Registry.Documents[f.Document.DocumentId]=MetadataChanged(f.Document);};
        var ex=await Assert.ThrowsExactlyAsync<DocumentImportException>(async()=>
        {
            if(revalidate)await validator.RevalidateAsync(Enumerable.Range(1,14).Select(i=>Bound(f.Document,i)).ToArray(),f.Scope);
            else await validator.ValidateAsync(Hits(f),AnswerKind.Pdf,f.Scope);
        });
        Assert.AreEqual("SourceChangedDuringValidation",ex.Code);Assert.AreEqual(2,reads);
    }

    [TestMethod]
    public async Task FinalDocumentReadOccursAfterApprovalGenerationCheck()
    {
        using var f=new QueryFixture();await f.Import("synthetic approved summary");
        var request=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{{"datasetId",QueryFixture.Dataset},{"documentId",f.Document.DocumentId}});
        var validator=new EvidenceValidator(f.Registry,f.Workflow);
        var items=await validator.ValidateAsync(await new ApprovedRdfQueryService(f.Workflow).QueryAsync(request),AnswerKind.Rdf,f.Scope);
        var reads=0;f.Registry.OnLoad=()=>{if(++reads==4)f.Registry.Documents[f.Document.DocumentId]=MetadataChanged(f.Document);};
        var ex=await Assert.ThrowsExactlyAsync<DocumentImportException>(()=>validator.RevalidateAsync(items,f.Scope));
        Assert.AreEqual("SourceChangedDuringValidation",ex.Code);Assert.AreEqual(4,reads);
    }
}

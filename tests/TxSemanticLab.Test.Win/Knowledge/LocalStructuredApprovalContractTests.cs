using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalStructuredApproval"),DoNotParallelize]
public sealed class LocalStructuredApprovalContractTests
{
    [TestMethod]
    public async Task RealArticle50_FullContractImportsPending_WithSixHashes_AndNeverPublishesBeforeApproval()
    {
        var package=Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_PACKAGE");
        var workspace=Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_WORKSPACE");
        var proof=Environment.GetEnvironmentVariable("TXSEMANTICLAB_STRUCTURED_APPROVAL_PROOF");
        if(string.IsNullOrWhiteSpace(package)||string.IsNullOrWhiteSpace(workspace)||string.IsNullOrWhiteSpace(proof))
            Assert.Inconclusive("Private local opt-in package and separate Pending-only proof directory required.");
        var protectedFiles=new[]{"candidates.json","structured-candidates.json","candidate-facts.ttl","schema.ttl","source-snapshot.json","source.pdf"};
        var hashes=new Dictionary<string,string>();foreach(var name in protectedFiles)hashes[name]=await DocumentHash.FileAsync(Path.Combine(package,name));
        using var document=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package,"structured-candidates.json")));
        var id=document.RootElement.GetProperty("DatasetId").GetString()!;
        var registry=new FileDocumentRegistry(Path.Combine(workspace,"Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflow=new RdfApprovalWorkflow(proof,registry);var state=await workflow.GetStateAsync(id);
        if(state.Candidates.Count==0)state=await workflow.ImportStructuredCandidatesAsync(id,package,"assistant:local-contract-preparation","Bind detailed source-compared candidates only; no approval.");
        Assert.HasCount(9,state.Candidates);
        Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Pending&&c.ReviewDigest is null&&c.ApprovalDigest is null&&c.Structured?.ContractVersion==2&&!c.NeedsSourceRefresh));
        Assert.IsTrue(state.History.All(e=>e.Action=="StructuredImported"));
        foreach(var candidate in state.Candidates)
        {
            Assert.HasCount(6,candidate.Structured!.Files);
            foreach(var f in candidate.Structured.Files)Assert.AreEqual(hashes[f.FileName],f.Sha256);
            var review=await workflow.GetReviewContextAsync(id,candidate.Draft.RuleId);
            Assert.IsGreaterThan(0,review.CurrentSourceChunks.Count);
            Assert.AreEqual(candidate.Structured.PackageDigest,review.Candidate.Structured!.PackageDigest);
        }
        var docId=state.Candidates[0].Draft.Sources[0].DocumentId;
        var request=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=id,["documentId"]=docId});
        Assert.IsEmpty(await new ApprovedRdfQueryService(workflow).QueryAsync(request));
        Assert.IsEmpty(await new ApprovedRdfQueryService(new RdfApprovalWorkflow(proof,registry)).QueryAsync(request));
        using var graph=new Graph();new TurtleParser().Load(graph,Directory.GetFiles(proof,"approved.ttl",SearchOption.AllDirectories).Single());Assert.AreEqual(0,graph.Triples.Count);
        foreach(var name in protectedFiles)Assert.AreEqual(hashes[name],await DocumentHash.FileAsync(Path.Combine(package,name)));
        await File.WriteAllTextAsync(Path.Combine(proof,"private-contract-verification.json"),JsonSerializer.Serialize(new
        {
            ContractVersion=2,PendingRules=9,ApprovedRules=0,ReviewFileHashes=hashes,
            PackageDigest=state.Candidates[0].Structured!.PackageDigest,SourceComparedRules=9,
            ImmutableStructuredPayloadsPersisted=true,AnswerEvidenceBeforeApproval=0,AnswerEvidenceAfterRestart=0,
            ApprovedTurtleTriples=0,HumanApprovalPerformed=false,PackageFilesUnchanged=true,NewLlmInferenceCalls=0
        },new JsonSerializerOptions{WriteIndented=true}));
    }
}

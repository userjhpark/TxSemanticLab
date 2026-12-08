using System.Text.Json;
using System.Text.Json.Nodes;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
public sealed class StructuredApprovalContractTests
{
    private const string Dataset="synthetic-structured-workflow";
    private const string Reviewer="synthetic-contract-test-only";
    private const string Reason="Synthetic approval contract verification; no company approval";
    private const string Ns="urn:txsemanticlab:review:condition:v1:";
    private string directory=null!;
    private string package=null!;
    private string workflowRoot=null!;
    private RdfFixture.Registry registry=null!;
    private DocumentSnapshot snapshot=null!;
    private RdfApprovalWorkflow workflow=null!;
    private ApprovedRdfQueryService query=null!;

    [TestInitialize]
    public async Task Initialize()
    {
        directory=Path.Combine(Path.GetTempPath(),"TxSemanticLab.Tests",Guid.NewGuid().ToString("N"));package=Path.Combine(directory,"package");Directory.CreateDirectory(package);
        var repo=new DirectoryInfo(AppContext.BaseDirectory);
        while(repo is not null&&!File.Exists(Path.Combine(repo.FullName,"TxSemanticLab.sln")))repo=repo.Parent;
        Assert.IsNotNull(repo);
        using var fixture=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(repo.FullName,"tests","TxSemanticLab.Test.Win","Knowledge","Fixtures","structured-approval-v2.bundle.json")));
        foreach(var file in fixture.RootElement.GetProperty("Files").EnumerateObject())await File.WriteAllBytesAsync(Path.Combine(package,file.Name),Convert.FromBase64String(file.Value.GetString()!));
        snapshot=JsonSerializer.Deserialize<DocumentSnapshot>(await File.ReadAllTextAsync(Path.Combine(package,"source-snapshot.json")))!;
        registry=new RdfFixture.Registry();registry.Documents.Add(snapshot.DocumentId,snapshot);
        workflowRoot=Path.Combine(directory,"workflow");workflow=new(workflowRoot,registry);query=new(workflow);
    }
    [TestCleanup]
    public void Cleanup(){if(Directory.Exists(directory))Directory.Delete(directory,true);}
    private Task<RdfWorkflowSnapshot> Import()=>workflow.ImportStructuredCandidatesAsync(Dataset,package,Reviewer,Reason);
    private RdfQueryRequest Request()=>new("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=Dataset,["documentId"]=snapshot.DocumentId});
    private async Task Approve(string id)
    {
        var c=(await workflow.GetStateAsync(Dataset)).Candidates.Single(c=>c.Draft.RuleId==id);
        c=(await workflow.BeginReviewAsync(Dataset,id,c.Version,Reviewer,Reason)).Candidates.Single(c=>c.Draft.RuleId==id);
        await workflow.DecideAsync(Dataset,id,c.Version,c.ReviewDigest!,RuleReviewDecision.Approve,Reviewer,Reason);
    }
    private async Task ApproveAll(){foreach(var id in new[]{"general","choice","grant"})await Approve(id);}

    [TestMethod]
    public async Task ParentalReviewType_UsesSameSixFileContract_RemainsPending_AndRequiresSchemaClass()
    {
        var path=Path.Combine(package,"structured-candidates.json");var json=JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!["RuleType"]="ParentalLeaveRule";
        await File.WriteAllTextAsync(path,json.ToJsonString());
        using(var graph=RdfFixture.Read(Path.Combine(package,"candidate-facts.ttl")))
        {
            var id=graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(Ns+"ruleId"),graph.CreateLiteralNode("grant",new Uri("http://www.w3.org/2001/XMLSchema#string"))).Single().Subject;
            var type=RdfFixture.UriNode("http://www.w3.org/1999/02/22-rdf-syntax-ns#type");
            var old=graph.GetTriplesWithSubjectPredicate(id,type).Single();graph.Retract(old);
            graph.Assert(id,type,RdfFixture.UriNode(Ns+"ParentalLeaveRule"));RdfFixture.Save(graph,Path.Combine(package,"candidate-facts.ttl"));
        }
        await Assert.ThrowsExactlyAsync<RdfDataException>(Import); // No matching vocabulary class.
        Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
        await File.AppendAllTextAsync(Path.Combine(package,"schema.ttl"),"\n<"+Ns+"ParentalLeaveRule> a <http://www.w3.org/2000/01/rdf-schema#Class>; <http://www.w3.org/2000/01/rdf-schema#subClassOf> <"+Ns+"CandidateRule> .\n");
        var state=await Import();Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Pending&&c.ReviewDigest is null&&c.ApprovalDigest is null));
        var context=await workflow.GetReviewContextAsync(Dataset,"grant");Assert.HasCount(6,context.Candidate.Structured!.Files);Assert.AreEqual(2,context.Candidate.Structured.ContractVersion);
        Assert.IsEmpty(await query.QueryAsync(Request()));Assert.IsFalse(state.History.Any(h=>h.Action=="Approve"));
    }

    [TestMethod]
    public async Task FullPayloadAndSixFileHashes_AreReviewed_AndOnlyClosedApprovedReferencesPublish()
    {
        var state=await Import();Assert.HasCount(3,state.Candidates);Assert.IsEmpty(await query.QueryAsync(Request()));
        var context=await workflow.GetReviewContextAsync(Dataset,"general");var binding=context.Candidate.Structured!;
        Assert.AreEqual(2,binding.ContractVersion);Assert.HasCount(6,binding.Files);
        foreach(var f in binding.Files)Assert.AreEqual(f.Sha256,await DocumentHash.FileAsync(Path.Combine(package,f.FileName)));
        StringAssert.Contains(binding.RuleJson,"EffectQualifications");StringAssert.Contains(binding.RuleTurtle,"preservesEffectProperty");
        Assert.AreNotEqual(DocumentHash.Bytes(JsonSerializer.SerializeToUtf8Bytes(context.Candidate.Draft)),context.DraftDigest);
        await Approve("general");Assert.IsEmpty(await query.QueryAsync(Request())); // Related choice/grant remain Pending.
        await Approve("choice");Assert.IsEmpty(await query.QueryAsync(Request()));
        await Approve("grant");
        var hits=await query.QueryAsync(Request());Assert.HasCount(3,hits);
        var export=await workflow.ExportApprovedAsync(Dataset,Path.Combine(directory,"export"));
        using var graph=RdfFixture.Read(export.FactsPath);
        Assert.IsTrue(graph.Triples.Any(t=>t.Predicate.Equals(RdfFixture.UriNode(Ns+"effectQualification"))));
        Assert.IsTrue(graph.Triples.Any(t=>t.Predicate.Equals(RdfFixture.UriNode(Ns+"days"))&&((ILiteralNode)t.Object).Value=="3"));
        Assert.IsTrue(graph.Triples.Any(t=>t.Predicate.Equals(RdfFixture.Term("structuredRule"))));
        Assert.IsFalse(graph.GetTriplesWithPredicate(RdfFixture.UriNode(Ns+"status")).Any(t=>((ILiteralNode)t.Object).Value!="Approved"));
        using var ontology=RdfFixture.Read(export.OntologyPath);
        Assert.IsTrue(ontology.Triples.Any(t=>t.Subject.Equals(RdfFixture.UriNode(Ns+"EffectQualification"))));
        workflow=new(workflowRoot,registry);query=new(workflow);Assert.HasCount(3,await query.QueryAsync(Request()));
        Assert.IsTrue((await workflow.GetHistoryAsync(Dataset)).All(e=>e.Actor==Reviewer));
    }

    [TestMethod]
    [DataRow("candidates.json")]
    [DataRow("structured-candidates.json")]
    [DataRow("candidate-facts.ttl")]
    [DataRow("schema.ttl")]
    [DataRow("source-snapshot.json")]
    [DataRow("source.pdf")]
    public async Task AnyBoundFileChange_RevokesPublication_RequiresReview_AndNeverAutoRestores(string file)
    {
        await Import();await ApproveAll();var oldState=await workflow.GetStateAsync(Dataset);Assert.HasCount(3,await query.QueryAsync(Request()));
        var path=Path.Combine(package,file);var original=await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path,original.Concat(new byte[]{32}).ToArray());
        Assert.IsEmpty(await query.QueryAsync(Request()));
        var stale=await workflow.GetStateAsync(Dataset);
        Assert.IsTrue(stale.Candidates.All(c=>c.Status==RuleReviewStatus.NeedsRevision&&c.NeedsSourceRefresh&&c.ApprovalDigest is null&&c.ReviewDigest is null));
        Assert.AreNotEqual(oldState.GenerationId,stale.GenerationId);
        Assert.HasCount(3,stale.History.Where(e=>e.Action=="SourceInvalidated").ToArray());
        workflow=new(workflowRoot,registry);query=new(workflow);Assert.IsEmpty(await query.QueryAsync(Request()));
        await File.WriteAllBytesAsync(path,original);
        Assert.IsEmpty(await query.QueryAsync(Request())); // Restoring identical bytes is not a new review.
        var refreshed=await workflow.RefreshStructuredPackageAsync(Dataset,stale.GenerationId,package,Reviewer,"Synthetic refresh only");
        Assert.IsTrue(refreshed.Candidates.All(c=>c.Status==RuleReviewStatus.Pending&&!c.NeedsSourceRefresh&&c.ApprovalDigest is null));
        Assert.IsEmpty(await query.QueryAsync(Request()));
        await ApproveAll();Assert.HasCount(3,await query.QueryAsync(Request()));
        var first=oldState.Candidates[0];
        var error=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>workflow.InspectApprovedRuleAsync(Dataset,oldState.GenerationId,first.Draft.RuleId,"urn:old-evidence"));
        Assert.AreEqual("StaleEvidence",error.Code);
    }

    [TestMethod]
    public async Task ArtifactChangeDuringReview_RejectsOldDigest_AndLegacyEditCannotDropStructuredContract()
    {
        await Import();var review=await workflow.BeginReviewAsync(Dataset,"general",1,Reviewer,Reason);var old=review.Candidates.Single(c=>c.Draft.RuleId=="general");
        var denied=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>workflow.EditAsync(Dataset,"general",old.Version,old.Draft,Reviewer,Reason));Assert.AreEqual("StructuredEditRequired",denied.Code);
        await File.AppendAllTextAsync(Path.Combine(package,"schema.ttl"),"\n# synthetic schema edit\n");
        await Assert.ThrowsExactlyAsync<RdfDataException>(()=>workflow.DecideAsync(Dataset,"general",old.Version,old.ReviewDigest!,RuleReviewDecision.Approve,Reviewer,Reason));
        Assert.IsEmpty(await query.QueryAsync(Request()));
        Assert.IsFalse((await workflow.GetStateAsync(Dataset)).History.Any(e=>e.Action=="Approve"));
    }

    [TestMethod]
    public async Task RegisteredSnapshotChange_InvalidatesEvenWhenAllPackageFilesRemainIdentical()
    {
        await Import();await ApproveAll();
        registry.Documents[snapshot.DocumentId]=new(snapshot.DocumentId,snapshot.Revision,snapshot.FileName,Guid.NewGuid().ToString("N"),snapshot.SnapshotId,snapshot.ImportedAt.AddSeconds(1),snapshot.FileSha256,snapshot.ParserVersion,snapshot.BodyStartPage,snapshot.Pages,snapshot.Chunks,snapshot.Warnings);
        Assert.IsEmpty(await query.QueryAsync(Request()));
        Assert.IsTrue((await workflow.GetStateAsync(Dataset)).Candidates.All(c=>c.Status==RuleReviewStatus.NeedsRevision));
    }

    [TestMethod]
    public async Task StructuredJsonTtlDisagreement_OrUnsupportedSchema_RejectsBeforeImport()
    {
        var path=Path.Combine(package,"structured-candidates.json");var original=await File.ReadAllBytesAsync(path);var json=JsonNode.Parse(original)!;
        json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!["Effect"]!["Days"]=4;
        await File.WriteAllTextAsync(path,json.ToJsonString());
        var error=await Assert.ThrowsExactlyAsync<RdfDataException>(Import);Assert.AreEqual("InvalidStructuredPackage",error.Code);
        Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
        await File.WriteAllBytesAsync(path,original);
        var schemaPath=Path.Combine(package,"schema.ttl");var schemaOriginal=await File.ReadAllBytesAsync(schemaPath);
        await File.AppendAllTextAsync(Path.Combine(package,"schema.ttl"),"\n<urn:synthetic:bad> <urn:synthetic:grantsDays> 999 .\n");
        await Assert.ThrowsExactlyAsync<RdfDataException>(Import);
        Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
        await File.WriteAllBytesAsync(schemaPath,schemaOriginal);
        await File.AppendAllTextAsync(schemaPath,"\n<urn:synthetic:individual> a <urn:txsemanticlab:review:condition:v1:LeaveDaysRule> .\n");
        await Assert.ThrowsExactlyAsync<RdfDataException>(Import);
        Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
    }

    [TestMethod]
    public async Task LegacyImporter_RejectsAccidentalSummaryOnlyDowngradeOfStructuredPackage()
    {
        var error=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>workflow.ImportCandidatesAsync(Dataset,Path.Combine(package,"candidates.json"),Reviewer,Reason));
        Assert.AreEqual("StructuredImportRequired",error.Code);
        Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
    }

    [TestMethod]
    public async Task DetailedEffectEdit_ChangesReviewDigest_AndStaleGenerationCannotRefresh()
    {
        var imported=await Import();var before=await workflow.GetReviewContextAsync(Dataset,"grant");
        var path=Path.Combine(package,"structured-candidates.json");var json=JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!["Effect"]!["Days"]=4;
        await File.WriteAllTextAsync(path,json.ToJsonString());
        using(var graph=RdfFixture.Read(Path.Combine(package,"candidate-facts.ttl")))
        {
            var triple=graph.GetTriplesWithPredicate(RdfFixture.UriNode(Ns+"days")).Single();graph.Retract(triple);graph.Assert(triple.Subject,triple.Predicate,graph.CreateLiteralNode("4",new Uri("http://www.w3.org/2001/XMLSchema#integer")));RdfFixture.Save(graph,Path.Combine(package,"candidate-facts.ttl"));
        }
        var invalidated=await workflow.GetStateAsync(Dataset);
        var conflict=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>workflow.RefreshStructuredPackageAsync(Dataset,imported.GenerationId,package,Reviewer,Reason));Assert.AreEqual("VersionConflict",conflict.Code);
        await workflow.RefreshStructuredPackageAsync(Dataset,invalidated.GenerationId,package,Reviewer,Reason);
        var after=await workflow.GetReviewContextAsync(Dataset,"grant");
        Assert.AreNotEqual(before.DraftDigest,after.DraftDigest);Assert.AreNotEqual(before.Candidate.Structured!.PackageDigest,after.Candidate.Structured!.PackageDigest);
        Assert.AreEqual(RuleReviewStatus.Pending,after.Candidate.Status);Assert.IsEmpty(await query.QueryAsync(Request()));
    }
    [TestMethod]
    public async Task AnnualLeaveSubtype_IsBoundBySameSixFileContract_AndStaysPending()
    {
        var file=Path.Combine(package,"structured-candidates.json");var json=JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!["RuleType"]="AnnualLeaveRule";
        await File.WriteAllTextAsync(file,json.ToJsonString());
        var ttl=Path.Combine(package,"candidate-facts.ttl");await File.WriteAllTextAsync(ttl,(await File.ReadAllTextAsync(ttl)).Replace("rv:LeaveDaysRule","rv:AnnualLeaveRule",StringComparison.Ordinal));
        await File.AppendAllTextAsync(Path.Combine(package,"schema.ttl"),"\nrv:AnnualLeaveRule a rdfs:Class ; rdfs:subClassOf rv:CandidateRule .\n");
        var state=await Import();Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Pending&&c.Structured!.ContractVersion==2));
        Assert.IsTrue(state.Candidates.All(c=>c.Structured!.Files.Count==6));Assert.IsEmpty(await query.QueryAsync(Request()));
        var review=await workflow.GetReviewContextAsync(Dataset,"grant");StringAssert.Contains(review.Candidate.Structured!.RuleJson,"AnnualLeaveRule");
        // A typed declaration in the TTL cannot be changed independently of the bound JSON.
        await File.WriteAllTextAsync(ttl,(await File.ReadAllTextAsync(ttl)).Replace("rv:AnnualLeaveRule","rv:LeaveDaysRule",StringComparison.Ordinal));
        var invalid=await workflow.GetStateAsync(Dataset);Assert.IsTrue(invalid.Candidates.All(c=>c.Status==RuleReviewStatus.NeedsRevision));
        Assert.IsEmpty(await query.QueryAsync(Request()));
    }

    private async Task<JsonNode> PrepareAnnualRoleFixture()
    {
        var path=Path.Combine(package,"structured-candidates.json");var json=JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        var grant=json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!;
        grant["RuleType"]="AnnualLeaveRule";grant["Effect"]!["Action"]="GrantBaseLeave";
        var source=grant["SourceBindings"]![0]!["BindingId"]!.GetValue<string>();
        grant["AnnualSemantics"]=JsonSerializer.SerializeToNode(new{Version=1,DayValueMeaning="BaseGrant",Periods=new[]{new{PeriodId="assessment",Role="AttendanceAssessment",Kind="Duration",Amount=4,Unit="Year",Anchor="AssessmentPeriodToConfirm",SourceBindingIds=new[]{source}}},EntitlementGroup=(object?)null,ScopedRelations=Array.Empty<object>()});
        await File.WriteAllTextAsync(path,json.ToJsonString());
        using(var graph=RdfFixture.Read(Path.Combine(package,"candidate-facts.ttl")))
        {
            var root=graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(Ns+"ruleId"),graph.CreateLiteralNode("grant")).Single().Subject;
            var type=RdfFixture.UriNode(RdfVocabulary.RdfType);graph.Retract(root,type,RdfFixture.UriNode(Ns+"LeaveDaysRule"));graph.Assert(root,type,RdfFixture.UriNode(Ns+"AnnualLeaveRule"));
            var effect=graph.GetTriplesWithSubjectPredicate(root,RdfFixture.UriNode(Ns+"effect")).Single().Object;
            void Text(INode owner,string property,string value)=>graph.Assert(owner,RdfFixture.UriNode(Ns+property),graph.CreateLiteralNode(value,new Uri("http://www.w3.org/2001/XMLSchema#string")));
            IUriNode Node(string value)=>RdfFixture.UriNode("urn:txsemanticlab:review:node:"+DocumentHash.Bytes(System.Text.Encoding.UTF8.GetBytes(value)));
            Text(effect,"action","GrantBaseLeave");Text(root,"dayValueMeaning","BaseGrant");
            var period=Node(Dataset+"/grant/period/assessment");graph.Assert(root,RdfFixture.UriNode(Ns+"reviewPeriod"),period);graph.Assert(period,type,RdfFixture.UriNode(Ns+"ReviewPeriod"));
            foreach(var pair in new[]{("periodId","assessment"),("periodRole","AttendanceAssessment"),("periodKind","Duration"),("periodUnit","Year"),("periodAnchor","AssessmentPeriodToConfirm")})Text(period,pair.Item1,pair.Item2);
            graph.Assert(period,RdfFixture.UriNode(Ns+"periodAmount"),graph.CreateLiteralNode("4",new Uri("http://www.w3.org/2001/XMLSchema#integer")));
            graph.Assert(period,RdfFixture.UriNode(Ns+"source"),Node(Dataset+"/grant/"+source));RdfFixture.Save(graph,Path.Combine(package,"candidate-facts.ttl"));
        }
        foreach(var name in new[]{"AnnualLeaveRule","ReviewPeriod","SharedEntitlementGroup","ScopedEffectRelation"})await File.AppendAllTextAsync(Path.Combine(package,"schema.ttl"),"\nrv:"+name+" a rdfs:Class .\n");
        return json;
    }
    [TestMethod]
    public async Task AnnualPeriodRole_ProjectsIndependentSyntheticTurtle_AndChangedMeaningRequiresReReview()
    {
        await PrepareAnnualRoleFixture();var state=await Import();Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Pending));Assert.IsEmpty(await query.QueryAsync(Request()));
        var review=await workflow.GetReviewContextAsync(Dataset,"grant");StringAssert.Contains(review.Candidate.Structured!.RuleTurtle,"AttendanceAssessment");
        var path=Path.Combine(package,"structured-candidates.json");var json=JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!["AnnualSemantics"]!["Periods"]![0]!["Role"]="LeaveExercise";
        await File.WriteAllTextAsync(path,json.ToJsonString());Assert.IsTrue((await workflow.GetStateAsync(Dataset)).Candidates.All(c=>c.Status==RuleReviewStatus.NeedsRevision));Assert.IsEmpty(await query.QueryAsync(Request()));
    }
    [TestMethod]
    [DataRow("role")][DataRow("anchor")][DataRow("source")][DataRow("day-role")][DataRow("whole-override")][DataRow("scope")][DataRow("schema")][DataRow("missing-metadata")]
    public async Task AnnualScopeAndPeriodMisrepresentation_IsRejectedBeforeImport(string mutation)
    {
        var json=await PrepareAnnualRoleFixture();var grant=json["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="grant")!;var meta=grant["AnnualSemantics"]!;
        switch(mutation)
        {
            case "missing-metadata":json["CandidateRevision"]=3;grant.AsObject().Remove("AnnualSemantics");break;
            case "role":meta["Periods"]![0]!["Role"]="LeaveExercise";break;
            case "anchor":meta["Periods"]![0]!["Anchor"]="FirstServiceYearEnd";break;
            case "source":meta["Periods"]![0]!["SourceBindingIds"]=new JsonArray();break;
            case "day-role":meta["DayValueMeaning"]="TotalCap";break;
            case "whole-override":grant["OverridesRuleIds"]=new JsonArray("choice");break;
            case "scope":meta["ScopedRelations"]=JsonSerializer.SerializeToNode(new[]{new{RelationId="bad-scope",TargetRuleId="choice",TargetAspect="Expiry",Treatment="DoNotExpireWhenConditionsSatisfied",Trigger="Always",SourceBindingIds=new[]{grant["SourceBindings"]![0]!["BindingId"]!.GetValue<string>()}}});break;
            case "schema":var path=Path.Combine(package,"schema.ttl");await File.WriteAllTextAsync(path,(await File.ReadAllTextAsync(path)).Replace("rv:ReviewPeriod a rdfs:Class .","",StringComparison.Ordinal));break;
        }
        await File.WriteAllTextAsync(Path.Combine(package,"structured-candidates.json"),json.ToJsonString());
        var error=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>Import());Assert.AreEqual("InvalidStructuredPackage",error.Code);Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
    }

}

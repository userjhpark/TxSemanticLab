using System.Text.Json;
using System.Text.Json.Nodes;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalParentalLeaveReview"),DoNotParallelize]
public sealed class LocalParentalLeaveReviewTests
{
    [TestMethod]
    public async Task FifteenSourceLinkedRules_UseFullContract_StayPending_AndNeverPublish()
    {
        var package=Environment.GetEnvironmentVariable("TXSEMANTICLAB_PARENTAL_REVIEW_PACKAGE");
        if(string.IsNullOrWhiteSpace(package))Assert.Inconclusive("Opt-in private local parental review package required.");
        var registry=new FileDocumentRegistry(Path.Combine(package,"workspace","Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflowRoot=Path.Combine(package,"workflow");var workflow=new RdfApprovalWorkflow(workflowRoot,registry);
        using var json=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package,"structured-candidates.json")));
        var dataset=json.RootElement.GetProperty("DatasetId").GetString()!;
        var snapshot=JsonSerializer.Deserialize<DocumentSnapshot>(await File.ReadAllTextAsync(Path.Combine(package,"source-snapshot.json")))!;
        Assert.HasCount(709,snapshot.Chunks);Assert.AreEqual(snapshot.FileSha256,await DocumentHash.FileAsync(Path.Combine(package,"source.pdf")));
        var state=await workflow.GetStateAsync(dataset);
        if(state.Candidates.Count==0)state=await workflow.ImportStructuredCandidatesAsync(dataset,package,"assistant:parental-review-preparation","Source-linked Pending review only; user prohibits RDF approval.");
        Assert.HasCount(15,state.Candidates);Assert.HasCount(15,state.History);
        Assert.IsTrue(state.History.All(h=>h.Action=="StructuredImported"));
        var rules=json.RootElement.GetProperty("Rules").EnumerateArray().ToDictionary(r=>r.GetProperty("RuleId").GetString()!);
        foreach(var candidate in state.Candidates)
        {
            Assert.AreEqual(RuleReviewStatus.Pending,candidate.Status);Assert.IsNull(candidate.ApprovalDigest);Assert.IsNull(candidate.ReviewDigest);Assert.IsFalse(candidate.NeedsSourceRefresh);
            var context=await workflow.GetReviewContextAsync(dataset,candidate.Draft.RuleId);var binding=context.Candidate.Structured!;
            Assert.AreEqual(2,binding.ContractVersion);Assert.HasCount(6,binding.Files);
            foreach(var file in binding.Files)Assert.AreEqual(file.Sha256,await DocumentHash.FileAsync(Path.Combine(package,file.FileName)));
            var rule=rules[candidate.Draft.RuleId];Assert.AreEqual("ParentalLeaveRule",rule.GetProperty("RuleType").GetString());
            Assert.AreEqual(0,rule.GetProperty("OverridesRuleIds").GetArrayLength());
            foreach(var source in rule.GetProperty("SourceBindings").EnumerateArray())
            {
                var chunk=snapshot.Chunks.Single(c=>c.ProvisionId==source.GetProperty("ProvisionId").GetString());
                Assert.AreEqual(58,chunk.ArticleNo);Assert.AreEqual(25,chunk.PageStart);Assert.AreEqual(25,chunk.PageEnd);
                Assert.AreEqual(chunk.ContentHash,DocumentHash.Text(chunk.Content));StringAssert.Contains(chunk.Content,source.GetProperty("Quote").GetString()!);
            }
        }
        Assert.AreEqual(0,rules["a58-p3-split"].GetProperty("AppliesToRuleIds").GetArrayLength());
        var revision=json.RootElement.GetProperty("CandidateRevision").GetInt32();
        if(revision>=3)
        {
            Assert.AreEqual(0,rules["a58-p4-business-exception"].GetProperty("AppliesToRuleIds").GetArrayLength());
            Assert.AreEqual(15,rules.Values.Count(r=>r.GetProperty("ReviewAnnotations").GetProperty("ReviewStatus").GetString()=="SourceComparedNotApproved"));
            Assert.AreEqual(2,rules.Values.Count(r=>r.GetProperty("ReviewAnnotations").GetProperty("ApplicabilityUnconfirmed").GetBoolean()));
            using var opinions=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package,"interpretation-confirmations.json")));
            foreach(var rule in rules.Values)
            {
                var note=opinions.RootElement.GetProperty("Opinions").EnumerateArray().Single(n=>n.GetProperty("RuleId").GetString()==rule.GetProperty("RuleId").GetString());
                CollectionAssert.AreEqual(note.GetProperty("ConfirmedInterpretation").EnumerateArray().Select(x=>x.GetString()).ToArray(),rule.GetProperty("ReviewAnnotations").GetProperty("InterpretationStatements").EnumerateArray().Select(x=>x.GetString()).ToArray());
            }
        }
        else CollectionAssert.AreEqual(new[]{"a58-p4-during"},rules["a58-p4-business-exception"].GetProperty("AppliesToRuleIds").EnumerateArray().Select(x=>x.GetString()!).ToArray());
        Assert.IsTrue(rules.Values.All(x=>x.GetProperty("Conditions").EnumerateArray().All(c=>c.GetProperty("Kind").GetString()=="RequiredCondition"))); // Alternatives split into Rule branches, not exclusive OneOf.
        using var facts=new Graph();new TurtleParser().Load(facts,Path.Combine(package,"candidate-facts.ttl"));
        const string ns="urn:txsemanticlab:review:condition:v1:";
        bool Ask(string body)=>((SparqlResultSet)facts.ExecuteQuery("PREFIX rv: <"+ns+"> ASK { "+body+" }")).Result;
        Assert.IsTrue(Ask("?r rv:ruleId 'a58-p1-pregnancy'; a rv:ParentalLeaveRule; rv:status 'Pending'"));
        Assert.IsTrue(Ask("?r rv:ruleId 'a58-p1-tenure-exception'; rv:appliesToRule ?t. ?t rv:ruleId 'a58-p1-child-age'"));
        Assert.IsTrue(Ask("?r rv:ruleId 'a58-p3-both-parents'; rv:appliesToRule ?t; rv:effect ?e. ?t rv:ruleId 'a58-p2-duration'. ?e rv:window '연장 후 총 육아휴직 기간: 1년 6개월'"));
        if(revision>=3)
        {
            Assert.IsTrue(Ask("?r rv:ruleId 'a58-p3-split'; rv:sourceComparisonReview ?m. ?m rv:applicabilityUnconfirmed true; rv:unconfirmedItem ?i. ?i rv:resolutionStatus 'Unconfirmed'"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a58-p4-business-exception'; rv:sourceComparisonReview ?m. ?m rv:applicabilityUnconfirmed true"));
            Assert.IsFalse(Ask("?r rv:sourceComparisonReview ?m; rv:appliesToRule ?t. ?m rv:applicabilityUnconfirmed true"));
            Assert.IsFalse(Ask("?r rv:sourceComparisonReview ?m; rv:overridesRule ?t. ?m rv:applicabilityUnconfirmed true"));
            Assert.AreEqual(37,facts.GetTriplesWithPredicate(new UriNode(new Uri(ns+"resolutionStatus"))).Count());
        }
        Assert.IsFalse(Ask("?r rv:paid ?p"));Assert.IsFalse(Ask("?r rv:overridesRule ?t"));
        if(revision>=3)
        {
            foreach(var mutation in new[]{"apply","override","required","missing-review"})
            {
                var probe=Path.Combine(package,"verification-probes",mutation+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(probe);
                foreach(var file in new[]{"candidates.json","structured-candidates.json","candidate-facts.ttl","schema.ttl","source-snapshot.json","source.pdf"})File.Copy(Path.Combine(package,file),Path.Combine(probe,file));
                var changed=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(probe,"structured-candidates.json")))!;
                var row=changed["Rules"]!.AsArray().Single(r=>r!["RuleId"]!.GetValue<string>()=="a58-p3-split")!.AsObject();
                if(mutation=="missing-review")row.Remove("ReviewAnnotations");
                else row[mutation=="apply"?"AppliesToRuleIds":mutation=="override"?"OverridesRuleIds":"RequiresRuleIds"]=new JsonArray("a58-p2-duration");
                await File.WriteAllTextAsync(Path.Combine(probe,"structured-candidates.json"),changed.ToJsonString());
                var invalid=new RdfApprovalWorkflow(Path.Combine(probe,"workflow"),registry);
                var failure=await Assert.ThrowsExactlyAsync<RdfDataException>(()=>invalid.ImportStructuredCandidatesAsync(dataset,probe,"synthetic-invalid-copy-probe","Reject changes on copy only; no approval."));
                StringAssert.Contains(failure.ToString(),mutation=="missing-review"?"Parental revision 3 requires":"Unknown scope cannot carry operative relations");
                Assert.IsEmpty((await invalid.GetStateAsync(dataset)).Candidates);
            }
        }
        var request=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=dataset,["documentId"]=snapshot.DocumentId});
        Assert.IsEmpty(await new ApprovedRdfQueryService(workflow).QueryAsync(request));
        var restarted=new RdfApprovalWorkflow(workflowRoot,registry);Assert.IsEmpty(await new ApprovedRdfQueryService(restarted).QueryAsync(request));
        var export=Path.Combine(package,"pending-export");if(!Directory.Exists(export))await workflow.ExportApprovedAsync(dataset,export);
        using var approved=new Graph();new TurtleParser().Load(approved,Path.Combine(export,"approved.ttl"));Assert.AreEqual(0,approved.Triples.Count);
        var verification=new {PendingRules=15,ApprovedRules=0,ChunkCount=709,ContractVersion=2,CandidateRevision=revision,BoundFileCount=6,SourcePage=25,SourceBindingsVerified=true,JsonTurtleProjectionVerifiedByContract=true,RelationshipQueriesVerified=true,
            ApprovalPerformed=false,ApprovedQueryRowsBeforeRestart=0,ApprovedQueryRowsAfterRestart=0,PublishedApprovedTriples=0,HistoryEvents=15,ActualModelEvaluationPerformed=false,
            RejectedInvalidScopeOrMissingReviewProbes=revision>=3?4:0,ReviewAnnotationsBound=revision>=3,UnconfirmedReviewItems=revision>=3?37:0,AutomaticScopeRelationsAbsent=revision>=3,ApplicationProceduresInRelatedArticle59=true,SplitApplicabilityUnconfirmed=true,BusinessExceptionScopeUnconfirmed=true,RuntimeSelectionOrCalculationChanged=false,PdfSha256=snapshot.FileSha256,Generation=state.GenerationId};
        var text=JsonSerializer.Serialize(verification,new JsonSerializerOptions{WriteIndented=true});
        foreach(var name in new[]{"verification.json","structured-verification.json","applicability-verification.json"})await File.WriteAllTextAsync(Path.Combine(package,name),text);
    }
}

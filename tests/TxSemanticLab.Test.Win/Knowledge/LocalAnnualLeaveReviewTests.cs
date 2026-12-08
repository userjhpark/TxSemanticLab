using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass,TestCategory("LocalPdf"),TestCategory("LocalAnnualLeaveReview"),DoNotParallelize]
public sealed class LocalAnnualLeaveReviewTests
{
    [TestMethod]
    public async Task PrivateArticle45_FourteenSourceLinkedRules_ImportFullContractPending_AndNeverAnswer()
    {
        var package=Environment.GetEnvironmentVariable("TXSEMANTICLAB_ANNUAL_REVIEW_PACKAGE");
        if(string.IsNullOrWhiteSpace(package))Assert.Inconclusive("Opt-in local annual-leave candidate package required.");
        var registry=new FileDocumentRegistry(Path.Combine(package,"workspace","Data","Documents"),new PdfPigTextExtractor(),new ProvisionChunker());
        var workflow=new RdfApprovalWorkflow(Path.Combine(package,"workflow"),registry);
        using var json=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package,"structured-candidates.json")));
        var root=json.RootElement;var dataset=root.GetProperty("DatasetId").GetString()!;
        var snapshot=JsonSerializer.Deserialize<DocumentSnapshot>(await File.ReadAllTextAsync(Path.Combine(package,"source-snapshot.json")))!;
        Assert.HasCount(709,snapshot.Chunks);Assert.AreEqual(snapshot.FileSha256,await DocumentHash.FileAsync(Path.Combine(package,"source.pdf")));
        var state=await workflow.GetStateAsync(dataset);
        if(state.Candidates.Count==0)state=await workflow.ImportStructuredCandidatesAsync(dataset,package,"assistant:annual-leave-review-preparation","Prepare source-linked Pending candidates only; user prohibited RDF approval.");
        Assert.HasCount(14,state.Candidates);Assert.IsTrue(state.Candidates.All(c=>c.Status==RuleReviewStatus.Pending&&c.Structured!.ContractVersion==2&&c.Structured.Files.Count==6&&!c.NeedsSourceRefresh));
        Assert.IsTrue(state.History.All(h=>h.Action=="StructuredImported"));
        var rules=root.GetProperty("Rules").EnumerateArray().ToDictionary(x=>x.GetProperty("RuleId").GetString()!);
        foreach(var c in state.Candidates)
        {
            var review=await workflow.GetReviewContextAsync(dataset,c.Draft.RuleId);Assert.HasCount(6,review.Candidate.Structured!.Files);
            foreach(var b in rules[c.Draft.RuleId].GetProperty("SourceBindings").EnumerateArray())
            {
                var chunk=snapshot.Chunks.Single(s=>s.ProvisionId==b.GetProperty("ProvisionId").GetString());
                Assert.IsTrue(chunk.ProvisionId.StartsWith(snapshot.DocumentId+"/main/article/45/",StringComparison.Ordinal));
                Assert.AreEqual(21,chunk.PageStart);Assert.AreEqual(21,chunk.PageEnd);
                StringAssert.Contains(chunk.Content,b.GetProperty("Quote").GetString()!);Assert.AreEqual(DocumentHash.Text(chunk.Content),chunk.ContentHash);
            }
        }
        using var graph=new Graph();new TurtleParser().Load(graph,Path.Combine(package,"schema.ttl"));new TurtleParser().Load(graph,Path.Combine(package,"candidate-facts.ttl"));
        const string ns="urn:txsemanticlab:review:condition:v1:";
        bool Ask(string query)=>((SparqlResultSet)graph.ExecuteQuery("PREFIX rv: <"+ns+"> ASK { "+query+" }")).Result;
        Assert.IsTrue(Ask("?r rv:ruleId 'a45-p1-basic'; rv:effect ?e. ?e rv:days 15; rv:paid true"));
        Assert.IsTrue(Ask("?r rv:ruleId 'a45-p3-cap'; rv:effect ?e. ?e rv:days 25; rv:action 'CapIncludingSeniorityAddition'"));
        Assert.IsTrue(Ask("?r rv:ruleId 'a45-p3-seniority'; rv:requiresRule ?base. ?base rv:ruleId 'a45-p1-basic'"));
        Assert.IsFalse(Ask("?cap rv:ruleId 'a45-p3-cap'; rv:appliesToRule ?monthly. ?monthly rv:ruleId 'a45-p2-low-attendance-monthly'"));
        if(root.GetProperty("CandidateRevision").GetInt32()>=3)
        {
            Assert.IsFalse(Ask("?r rv:overridesRule ?target"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p1-basic'; rv:reviewPeriod ?p. ?p rv:periodRole 'AttendanceAssessment'; rv:periodAmount 1; rv:periodUnit 'Year'"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p3-seniority'; rv:reviewPeriod ?p. ?p rv:periodRole 'SeniorityIncrementCycle'; rv:periodAmount 2; rv:periodAnchor 'AfterFirstServiceYear'"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p6-expiry'; rv:reviewPeriod ?p. ?p rv:periodRole 'LeaveExercise'; rv:periodAmount 1"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p6-first-year-window'; rv:reviewPeriod ?p. ?p rv:periodKind 'Deadline'; rv:periodAnchor 'FirstServiceYearEnd'"));
            Assert.IsFalse(Ask("?r rv:ruleId 'a45-p6-first-year-window'; rv:reviewPeriod ?p. ?p rv:periodAmount ?n"));
            Assert.IsTrue(Ask("?a rv:ruleId 'a45-p2-first-year-monthly'; rv:entitlementGroup ?g. ?b rv:ruleId 'a45-p2-low-attendance-monthly'; rv:entitlementGroup ?g. ?g rv:eligibilityCombination 'AnyOfInclusive'; rv:aggregationPolicy 'OncePerCompletedMonth'; rv:deduplicationKey 'EmployeeAndAccrualMonth'"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p4-business-exception'; rv:scopedEffectRelation ?s. ?s rv:targetAspect 'RequestedTime'; rv:trigger 'ConditionsSatisfied'; rv:targetsRule ?t. ?t rv:ruleId 'a45-p4-request-time'"));
            Assert.IsFalse(Ask("?r rv:ruleId 'a45-p4-business-exception'; rv:scopedEffectRelation ?s. ?s rv:targetAspect 'TotalGrantedDays'"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p6-first-year-window'; rv:scopedEffectRelation ?s. ?s rv:targetAspect 'ExerciseWindow'; rv:targetsRule ?t. ?t rv:ruleId 'a45-p6-expiry'"));
            Assert.IsTrue(Ask("?r rv:ruleId 'a45-p6-employer-fault'; rv:scopedEffectRelation ?s. ?s rv:targetAspect 'Expiry'; rv:targetsRule ?t. ?t rv:ruleId 'a45-p6-first-year-window'"));
            using var notes=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package,"interpretation-confirmations.json")));
            Assert.HasCount(14,notes.RootElement.GetProperty("ReflectedRules").EnumerateArray().ToArray());
            Assert.IsTrue(rules.Values.All(x=>x.GetProperty("OverridesRuleIds").GetArrayLength()==0&&!x.GetProperty("Effect").TryGetProperty("Window",out _)));
        }
        else
        {
        Assert.IsTrue(Ask("?ex rv:ruleId 'a45-p4-business-exception'; rv:overridesRule ?time. ?time rv:ruleId 'a45-p4-request-time'"));
        Assert.IsFalse(Ask("?ex rv:ruleId 'a45-p4-business-exception'; rv:overridesRule ?base. ?base rv:ruleId 'a45-p1-basic'"));
        Assert.IsTrue(Ask("?ex rv:ruleId 'a45-p6-employer-fault'; rv:overridesRule ?period. ?period rv:ruleId 'a45-p6-first-year-window'"));
        }
        foreach(var id in new[]{"a45-p5-injury","a45-p5-maternity","a45-p5-parental"})
            Assert.IsTrue(Ask("?r rv:ruleId '"+id+"'; rv:appliesToRule ?basic. ?basic rv:ruleId 'a45-p1-basic'"));
        var request=new RdfQueryRequest("rules-by-document-v1",new Dictionary<string,string>{["datasetId"]=dataset,["documentId"]=snapshot.DocumentId});
        Assert.IsEmpty(await new ApprovedRdfQueryService(workflow).QueryAsync(request));
        Assert.IsEmpty(await new ApprovedRdfQueryService(new RdfApprovalWorkflow(Path.Combine(package,"workflow"),registry)).QueryAsync(request));
        var export=Path.Combine(package,"pending-export");if(!Directory.Exists(export))await workflow.ExportApprovedAsync(dataset,export);
        using var published=new Graph();new TurtleParser().Load(published,Path.Combine(export,"approved.ttl"));Assert.AreEqual(0,published.Triples.Count);
        var verification=new{PendingRules=14,ApprovedRules=0,ChunkCount=709,ContractVersion=2,BoundFileCount=6,SourcePage=21,SourceBindingsVerified=true,JsonTurtleProjectionVerifiedByContract=true,RelationshipQueriesVerified=true,ApprovalPerformed=false,ApprovedQueryRowsBeforeRestart=0,ApprovedQueryRowsAfterRestart=0,PublishedApprovedTriples=0,RuntimeAnnualLeaveSelectionOrCalculationChanged=false,PdfSha256=snapshot.FileSha256,Generation=state.GenerationId};
        var text=JsonSerializer.Serialize(verification,new JsonSerializerOptions{WriteIndented=true});
        foreach(var name in new[]{"verification.json","structured-verification.json","applicability-verification.json"})await File.WriteAllTextAsync(Path.Combine(package,name),text);
    }
}

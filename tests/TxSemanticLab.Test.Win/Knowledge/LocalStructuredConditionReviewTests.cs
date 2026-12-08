using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Writing;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass, TestCategory("LocalPdf"), TestCategory("LocalRdfReview"), DoNotParallelize]
public sealed class LocalStructuredConditionReviewTests
{
    private const string Namespace = "urn:txsemanticlab:review:condition:v1:";

    [TestMethod]
    public async Task PrivateConditionGraph_PreservesSourcesChoicesAndExceptions_AndStaysOutsideApprovedAnswers()
    {
        var package = Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_PACKAGE");
        var workspace = Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_WORKSPACE");
        if (string.IsNullOrWhiteSpace(package) || string.IsNullOrWhiteSpace(workspace))
            Assert.Inconclusive("Requires opt-in private structured review package.");
        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var snapshot = JsonSerializer.Deserialize<DocumentSnapshot>(await File.ReadAllTextAsync(Path.Combine(package, "source-snapshot.json")), json)!;
        using var blueprint = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "blueprint.json")));
        var rules = blueprint.RootElement.GetProperty("Rules").EnumerateArray().ToArray();
        var dataset = blueprint.RootElement.GetProperty("DatasetId").GetString()!;
        var sourceHash = await DocumentHash.FileAsync(Path.Combine(package, "source.pdf"));
        Assert.AreEqual(snapshot.FileSha256, sourceHash);
        Assert.HasCount(9, rules);
        using var graph = new Graph();
        new TurtleParser().Load(graph, Path.Combine(package, "schema.ttl"));
        new TurtleParser().Load(graph, Path.Combine(package, "candidate-facts.ttl"));
        bool Ask(string pattern) => ((SparqlResultSet)graph.ExecuteQuery("PREFIX rv: <" + Namespace + "> ASK { " + pattern + " }")).Result;
        var originalTriples = graph.Triples.Count;
        Assert.IsFalse(Ask("?r a rv:CandidateRule")); // Explicit instances start with a specific subclass.
        Assert.IsFalse(Ask("?r rv:relatedCondition ?condition"));
        foreach (var rule in rules)
        {
            Assert.AreEqual("Pending", rule.GetProperty("Status").GetString());
            var bindings = rule.GetProperty("SourceBindings").EnumerateArray().ToDictionary(x => x.GetProperty("BindingId").GetString()!);
            foreach (var binding in bindings.Values)
            {
                var chunk = snapshot.Chunks.Single(c => c.ProvisionId == binding.GetProperty("ProvisionId").GetString());
                Assert.AreEqual(DocumentHash.Text(chunk.Content), chunk.ContentHash);
                var quote = binding.GetProperty("Quote").GetString()!;
                Assert.IsTrue(chunk.Content.Contains(quote, StringComparison.Ordinal));
                var span = graph.GetTriplesWithPredicateObject(graph.CreateUriNode(new Uri(Namespace + "quote")), graph.CreateLiteralNode(quote))
                    .Select(t => t.Subject).First(node => Value(node, "provisionId") == chunk.ProvisionId);
                Assert.AreEqual(chunk.ContentHash, Value(span, "contentHash"));
                Assert.AreEqual(snapshot.SnapshotId, Value(span, "snapshotId"));
                Assert.AreEqual(snapshot.FileSha256, Value(span, "fileSha256"));
                Assert.AreEqual(chunk.PageStart.ToString(), Value(span, "pageStart"));
                Assert.AreEqual(chunk.PageEnd.ToString(), Value(span, "pageEnd"));
                Assert.AreEqual(chunk.Content.IndexOf(quote, StringComparison.Ordinal).ToString(), Value(span, "sourceStart"));
            }
            var ruleNode = graph.GetTriplesWithPredicateObject(graph.CreateUriNode(new Uri(Namespace + "ruleId")), graph.CreateLiteralNode(rule.GetProperty("RuleId").GetString()!)).Single().Subject;
            var effectNode = graph.GetTriplesWithSubjectPredicate(ruleNode, graph.CreateUriNode(new Uri(Namespace + "effect"))).Single().Object;
            foreach (var property in rule.GetProperty("Effect").EnumerateObject())
            {
                var expected = property.Value.ValueKind == JsonValueKind.Array ? property.Value.EnumerateArray().ToArray() : new[] { property.Value };
                var actual = graph.GetTriplesWithSubjectPredicate(effectNode, graph.CreateUriNode(new Uri(Namespace + char.ToLowerInvariant(property.Name[0]) + property.Name[1..]))).Select(t => (ILiteralNode)t.Object).ToArray();
                CollectionAssert.AreEquivalent(expected.Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()).ToArray(), actual.Select(v => v.Value).ToArray());
                var datatype = expected[0].ValueKind switch { JsonValueKind.Number => "integer", JsonValueKind.True or JsonValueKind.False => "boolean", _ => "string" };
                Assert.IsTrue(actual.All(v => v.DataType?.AbsoluteUri == "http://www.w3.org/2001/XMLSchema#" + datatype));
            }
            foreach (var condition in rule.GetProperty("Conditions").EnumerateArray())
            {
                var predicate = condition.GetProperty("Kind").GetString() == "RequiredCondition" ? "requiresCondition" : "hasAlternativeCondition";
                var conditionNode = graph.GetTriplesWithSubjectPredicate(ruleNode, graph.CreateUriNode(new Uri(Namespace + predicate))).Select(t => t.Object).Single(n => Value(n, "label") == condition.GetProperty("Label").GetString());
                var actualBindings = graph.GetTriplesWithSubjectPredicate(conditionNode, graph.CreateUriNode(new Uri(Namespace + "source"))).Select(t => Value(t.Object, "bindingId")).ToArray();
                CollectionAssert.AreEquivalent(condition.GetProperty("SourceBindingIds").EnumerateArray().Select(v => v.GetString()).ToArray(), actualBindings);
            }
            if (rule.GetProperty("RuleType").GetString() == "LeaveDaysRule")
            {
                var effect = rule.GetProperty("Effect");
                var source = bindings.Values.First().GetProperty("Quote").GetString()!;
                var match = Regex.Match(source, @"(?<days>\d+)\s*일");
                Assert.IsTrue(match.Success);
                Assert.AreEqual(int.Parse(match.Groups["days"].Value), effect.GetProperty("Days").GetInt32());
                Assert.IsTrue(effect.GetProperty("Paid").GetBoolean());
                Assert.IsTrue(rule.GetProperty("Conditions").EnumerateArray().Any(c => c.GetProperty("ConditionId").GetString() == "employee-application"));
            }
        }
        // Run only the two demonstrated RDFS rules. This is not an exception/date/OWL engine.
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "TxSemanticLab.sln"))) repository = repository.Parent;
        Assert.IsNotNull(repository);
        var settled = false;
        for (var round = 0; round < 16; round++)
        {
            var before = graph.Triples.Count;
            foreach (var file in new[] { "subproperty.rq", "subclass.rq" })
            {
                using var inferred = (IGraph)graph.ExecuteQuery(await File.ReadAllTextAsync(Path.Combine(repository.FullName, "docs", "examples", "condition-links", file)));
                graph.Merge(inferred);
            }
            if (before == graph.Triples.Count) { settled = true; break; }
        }
        Assert.IsTrue(settled);
        Assert.AreEqual(9, graph.GetTriplesWithPredicateObject(graph.CreateUriNode(new Uri(RdfSpecsHelper.RdfType)), graph.CreateUriNode(new Uri(Namespace + "CandidateRule"))).Count());
        Assert.IsTrue(Ask("?r rv:hasAlternativeCondition ?c; rv:relatedCondition ?c"));
        Assert.IsFalse(Ask("?r rv:hasAlternativeCondition ?c; rv:requiresCondition ?c"));
        Assert.IsFalse(Ask("?r rv:status ?status FILTER (?status != 'Pending')"));
        Assert.IsTrue(Ask("?r a rv:TimingPrincipleRule; rv:modality 'Principle'"));
        Assert.IsTrue(Ask("?r a rv:StartChoiceRule; rv:alternativeSemantics 'OneOf'"));
        Assert.IsTrue(Ask("?exception a rv:StartExceptionRule; rv:overridesRule ?choice . ?choice a rv:StartChoiceRule"));
        Assert.IsFalse(Ask("?exception a rv:StartExceptionRule; rv:appliesToRule ?r . ?r rv:linkedRule ?principle FILTER NOT EXISTS { ?r rv:linkedRule ?exception }"));
        var choices = rules.Single(r => r.GetProperty("RuleType").GetString() == "StartChoiceRule");
        var exceptionRule = rules.Single(r => r.GetProperty("RuleType").GetString() == "StartExceptionRule");
        CollectionAssert.AreEquivalent(new[] { 0, 1 }, choices.GetProperty("Effect").GetProperty("StartChoiceOffsetsDays").EnumerateArray().Select(v => v.GetInt32()).ToArray());
        Assert.AreEqual(1, exceptionRule.GetProperty("Effect").GetProperty("StartOffsetDays").GetInt32());
        Assert.HasCount(3, exceptionRule.GetProperty("AppliesToRuleIds").EnumerateArray().ToArray());
        var deathRuleIds = rules.Where(r => r.GetProperty("RuleType").GetString() == "LeaveDaysRule" && r.GetProperty("SourceBindings")[0].GetProperty("Quote").GetString()!.Contains("사망", StringComparison.Ordinal)).Select(r => r.GetProperty("RuleId").GetString()).ToArray();
        CollectionAssert.AreEquivalent(deathRuleIds, exceptionRule.GetProperty("AppliesToRuleIds").EnumerateArray().Select(v => v.GetString()).ToArray());
        CollectionAssert.AreEquivalent(deathRuleIds, choices.GetProperty("AppliesToRuleIds").EnumerateArray().Select(v => v.GetString()).ToArray());
        Assert.HasCount(2, exceptionRule.GetProperty("Conditions").EnumerateArray().Where(c => c.GetProperty("Kind").GetString() == "RequiredCondition").ToArray());
        var registry = new FileDocumentRegistry(Path.Combine(workspace, "Data", "Documents"), new PdfPigTextExtractor(), new ProvisionChunker());
        var workflowRoot = Path.Combine(package, "workflow-isolation-proof");
        var workflow = new RdfApprovalWorkflow(workflowRoot, registry);
        var state = await workflow.GetStateAsync(dataset);
        if (state.Candidates.Count == 0)
            state = await workflow.ImportCandidatesAsync(dataset, Path.Combine(package, "candidates.json"), "assistant:structured-local-review", "Prepare Pending candidates only; no approval.");
        Assert.HasCount(9, state.Candidates);
        Assert.IsTrue(state.Candidates.All(c => c.Status == RuleReviewStatus.Pending && c.ApprovalDigest is null));
        Assert.IsTrue(state.History.All(e => e.Action == "Imported"));
        var request = new RdfQueryRequest("rules-by-document-v1", new Dictionary<string, string> { ["datasetId"] = dataset, ["documentId"] = snapshot.DocumentId });
        Assert.IsEmpty(await new ApprovedRdfQueryService(workflow).QueryAsync(request));
        Assert.IsEmpty(await new ApprovedRdfQueryService(new RdfApprovalWorkflow(workflowRoot, registry)).QueryAsync(request));
        using var approved = new Graph();
        new TurtleParser().Load(approved, Directory.GetFiles(workflowRoot, "approved.ttl", SearchOption.AllDirectories).Single());
        Assert.AreEqual(0, approved.Triples.Count);
        new CompressingTurtleWriter().Save(graph, Path.Combine(package, "review-only-inferred.ttl"));
        await File.WriteAllTextAsync(Path.Combine(package, "structured-verification.json"), JsonSerializer.Serialize(new
        {
            Rules = rules.Length, PendingRules = state.Candidates.Count, ApprovedRules = 0,
            AddedReviewOnlyRdfsTriples = graph.Triples.Count - originalTriples,
            ExactSourceSpansValidated = true, PdfSha256 = sourceHash, snapshot.SnapshotId,
            AlternativeNeverBecomesRequired = true, ExceptionDoesNotApplyToMarriage = true,
            AnswerEvidenceBeforeApproval = 0, AnswerEvidenceAfterRestart = 0, ApprovedTurtleTriples = 0,
            ProductionTypedSemanticsImported = false, ExceptionOrDateReasonerExecuted = false,
            NewLlmInferenceCalls = 0, HumanApprovalPerformed = false
        }, new JsonSerializerOptions { WriteIndented = true }));

        string Value(INode node, string property) => ((ILiteralNode)graph.GetTriplesWithSubjectPredicate(node, graph.CreateUriNode(new Uri(Namespace + property))).Single().Object).Value;
    }
    [TestMethod]
    public async Task AgreedV2_QualifiesOnlyEventDayInclusion_ForScopedNextDayStarts_AndPreservesContinuity()
    {
        var package = Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_PACKAGE");
        if (string.IsNullOrWhiteSpace(package)) Assert.Inconclusive("Requires private agreed v2 candidate package.");
        using var blueprint = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "blueprint.json")));
        Assert.AreEqual(2, blueprint.RootElement.GetProperty("CandidateRevision").GetInt32());
        var rules = blueprint.RootElement.GetProperty("Rules").EnumerateArray().ToArray();
        using var structured = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "structured-candidates.json")));
        Assert.IsTrue(JsonElement.DeepEquals(blueprint.RootElement.GetProperty("Rules"), structured.RootElement.GetProperty("Rules")));
        using var legacy = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "candidates.json")));
        using var opinions = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "human-review-final-summary-20261113.json")));
        Assert.AreEqual(9, opinions.RootElement.GetProperty("FullInterpretationConfirmations").GetInt32());
        foreach (var rule in rules)
        {
            var id = rule.GetProperty("RuleId").GetString();
            var expected = opinions.RootElement.GetProperty("Rules").EnumerateArray().Single(r => r.GetProperty("RuleId").GetString() == id).GetProperty("ConfirmedOpinion").GetProperty("Interpretation").GetString();
            Assert.AreEqual(expected, rule.GetProperty("Summary").GetString());
            Assert.AreEqual(expected, legacy.RootElement.GetProperty("Rules").EnumerateArray().Single(r => r.GetProperty("RuleId").GetString() == id).GetProperty("Summary").GetString());
        }
        var principle = rules.Single(r => r.GetProperty("RuleType").GetString() == "TimingPrincipleRule");
        Assert.AreEqual("Principle", principle.GetProperty("Modality").GetString());
        Assert.AreEqual("DefeasiblePrinciple", principle.GetProperty("EffectSemantics").GetString());
        var qualifications = principle.GetProperty("EffectQualifications").EnumerateArray().ToArray();
        Assert.HasCount(2, qualifications);
        using var graph = new Graph();
        new TurtleParser().Load(graph, Path.Combine(package, "schema.ttl"));
        new TurtleParser().Load(graph, Path.Combine(package, "candidate-facts.ttl"));
        INode Term(string name) => graph.CreateUriNode(new Uri(Namespace + name));
        INode Rule(string id) => graph.GetTriplesWithPredicateObject(Term("ruleId"), graph.CreateLiteralNode(id)).Single().Subject;
        INode One(INode node, string predicate) => graph.GetTriplesWithSubjectPredicate(node, Term(predicate)).Single().Object;
        string Text(INode node, string predicate) => ((ILiteralNode)One(node, predicate)).Value;
        foreach (var rule in rules)
            Assert.AreEqual(rule.GetProperty("Summary").GetString(), Text(Rule(rule.GetProperty("RuleId").GetString()!), "summary"));
        var principleNode = Rule(principle.GetProperty("RuleId").GetString()!);
        Assert.AreEqual("DefeasiblePrinciple", Text(principleNode, "effectSemantics"));
        var effect = One(principleNode, "effect");
        Assert.AreEqual("true", Text(effect, "includeEventDay"));
        Assert.AreEqual("true", Text(effect, "continuous"));
        var nodes = graph.GetTriplesWithSubjectPredicate(principleNode, Term("effectQualification")).Select(t => t.Object).ToArray();
        Assert.HasCount(2, nodes);
        foreach (var q in qualifications)
        {
            var node = nodes.Single(n => Text(n, "qualificationId") == q.GetProperty("QualificationId").GetString());
            Assert.AreEqual(Term("includeEventDay"), One(node, "effectProperty"));
            Assert.AreEqual(Term("continuous"), One(node, "preservesEffectProperty"));
            Assert.AreEqual("NotRequiredWhenTriggered", Text(node, "treatment"));
            Assert.AreEqual("HumanConfirmedInterpretation", Text(node, "basis"));
            Assert.AreEqual(q.GetProperty("Trigger").GetString(), Text(node, "trigger"));
            var qualifying = Rule(q.GetProperty("QualifyingRuleId").GetString()!);
            Assert.AreEqual(qualifying, One(node, "qualifyingRule"));
            var scope = graph.GetTriplesWithSubjectPredicate(node, Term("appliesToRule")).Select(t => Text(t.Object, "ruleId")).ToArray();
            CollectionAssert.AreEquivalent(q.GetProperty("AppliesToRuleIds").EnumerateArray().Select(v => v.GetString()).ToArray(), scope);
            var specialScope = graph.GetTriplesWithSubjectPredicate(qualifying, Term("appliesToRule")).Select(t => Text(t.Object, "ruleId")).ToArray();
            CollectionAssert.AreEquivalent(specialScope, scope);
            var sources = graph.GetTriplesWithSubjectPredicate(node, Term("source")).Select(t => Text(t.Object, "bindingId")).ToArray();
            CollectionAssert.AreEquivalent(q.GetProperty("SourceBindingIds").EnumerateArray().Select(v => v.GetString()).ToArray(), sources);
            Assert.HasCount(2, sources);
            if (q.GetProperty("Trigger").GetString() == "SelectedStartOffsetDays")
                Assert.AreEqual("1", Text(node, "selectedStartOffsetDays"));
        }
        // Query review annotations for four scenarios, not a production decision/date engine.
        bool WaivesEventDay(string ruleId, int selectedOffset, bool specialConditionsSatisfied)
        {
            var ruleUri = ((IUriNode)Rule(ruleId)).Uri.AbsoluteUri;
            var sparql = "PREFIX rv: <" + Namespace + "> ASK { ?p rv:effectQualification ?q . " +
                "?q rv:effectProperty rv:includeEventDay; rv:treatment 'NotRequiredWhenTriggered'; rv:appliesToRule <" + ruleUri + "> . " +
                "{ ?q rv:trigger 'SelectedStartOffsetDays'; rv:selectedStartOffsetDays " + selectedOffset + " } UNION " +
                "{ ?q rv:trigger 'QualifyingRuleConditionsSatisfied' FILTER(" + (specialConditionsSatisfied ? "true" : "false") + ") } }";
            return ((SparqlResultSet)graph.ExecuteQuery(sparql)).Result;
        }
        var dayRules = rules.Where(r => r.GetProperty("RuleType").GetString() == "LeaveDaysRule").ToArray();
        var death = dayRules.Where(r => r.GetProperty("SourceBindings")[0].GetProperty("Quote").GetString()!.Contains("사망", StringComparison.Ordinal)).ToArray();
        var marriage = dayRules.Except(death).ToArray();
        Assert.HasCount(3, death);
        Assert.HasCount(2, marriage);
        foreach (var r in marriage)
        {
            var id = r.GetProperty("RuleId").GetString()!;
            Assert.IsFalse(WaivesEventDay(id, 1, false));
            Assert.IsFalse(WaivesEventDay(id, 1, true)); // A supplied flag never broadens death-only scope.
        }
        foreach (var r in death)
        {
            var id = r.GetProperty("RuleId").GetString()!;
            Assert.IsFalse(WaivesEventDay(id, 0, false));
            Assert.IsTrue(WaivesEventDay(id, 1, false));
            Assert.IsTrue(WaivesEventDay(id, 0, true)); // Exception requires next-day start regardless of free selection.
        }
        Assert.IsFalse(((SparqlResultSet)graph.ExecuteQuery("PREFIX rv: <" + Namespace + "> ASK { ?q rv:effectProperty rv:continuous }")).Result);
        Assert.IsFalse(graph.GetTriplesWithPredicate(Term("overridesRule")).Any(t => t.Object.Equals(principleNode))); // Not a whole-principle override.
        await File.WriteAllTextAsync(Path.Combine(package, "applicability-verification.json"), JsonSerializer.Serialize(new
        {
            CandidateRevision = 2, Qualifications = nodes.Length, MarriageDoesNotReceiveDeathStartException = true,
            DeathSameDayKeepsEventDayPrinciple = true, DeathSelectedNextDayWaivesOnlyEventDayInclusion = true,
            AfterHoursExceptionWaivesOnlyEventDayInclusion = true, ContinuityPrinciplePreserved = true,
            ScopeQueriesExecuted = true, ProductionDecisionOrCalendarEngineExecuted = false, ApprovalPerformed = false
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

}

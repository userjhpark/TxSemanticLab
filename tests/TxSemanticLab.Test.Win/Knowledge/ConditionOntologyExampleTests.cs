using System.Text.Json;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Writing;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
public sealed class ConditionOntologyExampleTests
{
    [TestMethod]
    public void SyntheticRdfsSubset_MaterializesRelatedConditionAndClass_ButNeverTurnsAlternativeIntoRequired()
    {
        var directory=new DirectoryInfo(AppContext.BaseDirectory);
        while(directory is not null&&!File.Exists(Path.Combine(directory.FullName,"TxSemanticLab.sln")))directory=directory.Parent;
        Assert.IsNotNull(directory);
        var example=Path.Combine(directory.FullName,"docs","examples","condition-links");
        using var graph=new Graph();
        foreach(var file in new[]{"schema.ttl","asserted.ttl"})
        {
            using var reader=new StringReader(File.ReadAllText(Path.Combine(example,file)));
            new TurtleParser(TurtleSyntax.W3C,true).Load(graph,reader); // Local text only; URI identifiers are not fetched.
        }
        const string prefix="PREFIX ex: <urn:txsemanticlab:example:condition-links:v1:> ";
        bool Ask(string query)=>(graph.ExecuteQuery(prefix+"ASK { "+query+" }") as SparqlResultSet)!.Result;
        Assert.IsFalse(Ask("ex:syntheticBasic a ex:Condition"));
        Assert.IsFalse(Ask("ex:syntheticCap ex:relatedCondition ex:syntheticMonthly"));
        var before=graph.Triples.Count;var rounds=0;
        for(;rounds<16;rounds++)
        {
            var count=graph.Triples.Count;
            foreach(var file in new[]{"subproperty.rq","subclass.rq"})
            {
                using var inferred=(IGraph)graph.ExecuteQuery(File.ReadAllText(Path.Combine(example,file)));
                graph.Merge(inferred);
            }
            if(graph.Triples.Count==count)break;
        }
        Assert.IsLessThan(16,rounds);
        Assert.IsTrue(Ask("ex:syntheticBasic a ex:Condition"));
        Assert.IsTrue(Ask("ex:syntheticMonthly a ex:ReviewConcept"));
        Assert.IsTrue(Ask("ex:syntheticCap ex:relatedCondition ex:syntheticBasic"));
        Assert.IsTrue(Ask("ex:syntheticCap ex:relatedCondition ex:syntheticMonthly"));
        Assert.IsFalse(Ask("ex:syntheticCap ex:requiresCondition ex:syntheticMonthly"));
        Assert.IsFalse(Ask("ex:syntheticCap ex:grantsDays ?days")); // Absence is not a closed-world denial of entitlement.
        Assert.AreEqual(6,graph.Triples.Count-before);
        Assert.IsFalse(graph.Triples.Any(t=>new[]{t.Subject,t.Predicate,t.Object}.OfType<IUriNode>().Any(n=>n.Uri.AbsoluteUri.StartsWith("urn:txsemanticlab:knowledge:v1:",StringComparison.Ordinal))));
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_RESEARCH_PREP_OUTPUT");
        if(!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            new CompressingTurtleWriter().Save(graph,Path.Combine(output,"synthetic-rdfs-materialized.ttl"));
            File.WriteAllText(Path.Combine(output,"synthetic-rdfs-validation.json"),JsonSerializer.Serialize(new{AssertedAndSchemaTriples=before,AddedTriples=graph.Triples.Count-before,ClosureRounds=rounds+1,Rules="Only explicit subclass membership and subproperty propagation via local SPARQL CONSTRUCT",RequiredVsAlternativePreserved=true,PrivateCompanyFactsUsed=false,ProductionApprovalPerformed=false,GeneralOwlReasonerUsed=false}));
        }
    }
}

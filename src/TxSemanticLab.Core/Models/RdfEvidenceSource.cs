namespace TxSemanticLab.Core.Models
{
    public sealed class RdfEvidenceSource
    {
        public RdfEvidenceSource(string datasetId, string datasetVersionId, string ruleId, string ruleUri,
            string rdfFileName, string ontologyFileName)
        {
            DatasetId = SourceReference.Required(datasetId, nameof(datasetId));
            DatasetVersionId = SourceReference.Required(datasetVersionId, nameof(datasetVersionId));
            RuleId = SourceReference.Required(ruleId, nameof(ruleId));
            RuleUri = SourceReference.Required(ruleUri, nameof(ruleUri));
            RdfFileName = SourceReference.Required(rdfFileName, nameof(rdfFileName));
            OntologyFileName = SourceReference.Required(ontologyFileName, nameof(ontologyFileName));
        }
        public string DatasetId { get; }
        public string DatasetVersionId { get; }
        public string RuleId { get; }
        public string RuleUri { get; }
        public string RdfFileName { get; }
        public string OntologyFileName { get; }
    }
}

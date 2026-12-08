"""Keep the previous strict scoring; audit the new presentation separately."""
import argparse,json
from pathlib import Path
import compare_rdf_phrase_audit_runs as previous
from audit_rdf_fact_separation import audit


def compare(root):
    root=Path(root);previous.compare(root)
    projection=audit(root)
    path=root/'comparison.json';result=json.loads(path.read_text(encoding='utf-8'))
    result['ComparisonKind']='Reviewed factual summaries separated from literal PDF quotations, same Approved15'
    result['RdfFactSeparation']=projection
    result['Caution']='Old quote score is unchanged. New Facts are a verified projection of approved text, not a new semantic accuracy score, free LLM paraphrase, personal eligibility decision or RDFS/OWL entailment. Same single-repeat matrix at different times; no causal speed claim.'
    path.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

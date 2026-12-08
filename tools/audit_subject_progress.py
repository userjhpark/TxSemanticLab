"""Read-only audit of actual checkpoints; incomplete runs never count as success."""
import argparse,json
from pathlib import Path
from audit_rdf_fact_separation import read,require,validate_fact

def audit(root):
    root=Path(root);report=read(root/'evaluation-after/results.json');manifest=read(root/'read-group.json');states={}
    for source in manifest['Sources']:
        p=next(Path(source['WorkflowPath']).rglob('current.json'));g=read(p);states[source['DatasetId']]=read(p.parent/'versions'/g/'state.json')
    snapshot=read(Path('Data/verification/article58-approval/20261114/reviewed-inputs/source-snapshot.json'))
    facts=contexts=0
    for o in report['Observations']:
        ex=o['Execution'];require(ex is not None,'Actual execution failure');answer=ex['Rdf']
        require(ex['Integrated']['Facts']==answer['Facts'] and not ex['Pdf']['Facts'],'Fact source isolation failure')
        for fact in answer['Facts']:
            evidence=next(e for e in answer['Evidence'] if e['Id']==fact['EvidenceId']);claim=next(c for c in answer['Claims'] if c['EvidenceId']==fact['EvidenceId'])
            state=states[evidence['RdfSource']['DatasetId']];candidate=next(c for c in state['Candidates'] if c['Draft']['RuleId']==fact['RuleId'])
            validate_fact(fact,candidate,snapshot,state['GenerationId'],claim,evidence);facts+=1;contexts+=bool(fact.get('SubjectContext'))
    print(json.dumps(dict(SavedObservations=len(report['Observations']),VerifiedFacts=facts,VerifiedSubjectContexts=contexts,Last=report['Observations'][-1]['ConfigurationId']+'/'+report['Observations'][-1]['CaseId'],Complete=(root/'evaluation-after/completed.json').exists()),ensure_ascii=False))
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);audit(p.parse_args().root)

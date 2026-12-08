"""Local comparison of annual candidate-v3 approval, with unchanged scoring/inputs."""
import argparse,json
from pathlib import Path
import compare_rdf_approval_runs as base

def validate_approval_boundary(before,after,approval):
    if approval.get('ApprovedRules')!=14 or approval.get('CandidateRevision')!=3 or approval.get('ContractVersion')!=2:
        raise ValueError('Expected authorized fourteen-Rule annual candidate-v3 approval')
    if before.get('ApprovalGeneration')!=approval.get('BeforeGeneration') or after.get('ApprovalGeneration')!=approval.get('AfterGeneration') or before.get('ApprovalGeneration')==after.get('ApprovalGeneration'):
        raise ValueError('Evaluation approval generations do not match preserved before/after states')
    for report in [before,after]:
        if any(o.get('Execution') and o['Execution']['Scope']['DatasetId']!=approval['DatasetId'] for o in report['Observations']):
            raise ValueError('Cross-dataset comparison is not allowed')

def compare(root):
    root=Path(root).resolve();before=base.read(root/'evaluation-before/results.json');after=base.read(root/'evaluation-after/results.json');approval=base.read(root/'approval-verification.json')
    validate_approval_boundary(before,after,approval)
    if base.read(root/'evaluation-before/completed.json').get('ApprovedRules')!=0 or base.read(root/'evaluation-after/completed.json').get('ApprovedRules')!=14:
        raise ValueError('Expected Pending control and Approved14 phase completion markers')
    base.compare(root) # Existing exact suite/PDF/index/config/model identity and 60+60 guards.
    result=base.read(root/'comparison.json');coverage=[];cases={c['Id']:c for c in before['Suite']['Cases']}
    for phase,report in [('before',before),('after',after)]:
        for o in report['Observations']:
            ex=o.get('Execution');answer=ex['Rdf'] if ex else {'Claims':[],'Evidence':[],'Status':'ExecutionError'}
            coverage.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],'WithinApprovedArticle45Scope':45 in cases[o['CaseId']]['RelevantArticles'],'RdfStatus':answer['Status'],'RdfClaimCount':len(answer['Claims']),'RdfRuleIds':[e['RdfSource']['RuleId'] for e in answer['Evidence']],'SelectionDiagnostics':ex.get('RdfSelectionDiagnostics',[]) if ex else [],'AccuracyEligible':cases[o['CaseId']]['AccuracyEligible'],'ReviewStatus':cases[o['CaseId']]['ReviewStatus']})
    scope=[]
    for phase in ['before','after']:
        for c in before['Configurations']:
            selected=[x for x in coverage if x['Phase']==phase and x['Configuration']==c['Id']]
            scope.append({'Phase':phase,'Configuration':c['Id'],'Article45Questions':sum(x['WithinApprovedArticle45Scope'] for x in selected),'WithinArticle45ScopeAnswered':sum(x['WithinApprovedArticle45Scope'] and x['RdfClaimCount']>0 for x in selected),'OutsideArticle45ScopeAnswered':sum(not x['WithinApprovedArticle45Scope'] and x['RdfClaimCount']>0 for x in selected),'NoApplicableApprovedRuleDiagnostics':sum('NoApplicableApprovedRule' in x['SelectionDiagnostics'] for x in selected)})
    result.update({'ComparisonKind':'Article45 fourteen candidate-v3 Rules Pending versus Approved, unchanged production engine','DatasetId':approval['DatasetId'],'ApprovedArticle':45,'ApprovedRulesBefore':0,'ApprovedRulesAfter':14,'CandidateRevision':3,'ContractVersion':2,'RdfScopeDiagnostics':scope,'DirectApprovedRdfEvidenceRowsAfter':approval['EvidenceRows'],'Caution':'Both fresh phases use the same annual dataset. The Pending copy is evaluated after performing approval, as a preserved-state control. Article50 and other approved workspaces remain separate. Current question selection supports ceremonial leave but has no AnnualLeaveRule branch; approval/publication/source integrity does not certify runtime annual answering, calculation, or reasoning. No scoring/gold/selection changes were made. Serial single repetitions at different times; no causal speed claim.'})
    (root/'comparison.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'rdf-coverage-audit.json').write_text(json.dumps(coverage,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({'DatasetId':approval['DatasetId'],'ApprovedRulesAfter':14,'RdfScopeDiagnostics':scope},ensure_ascii=False))
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

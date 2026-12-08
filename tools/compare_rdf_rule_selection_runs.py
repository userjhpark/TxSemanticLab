"""Local paired selection-code comparison. Does not change gold or citation validation."""
import argparse,json,statistics
from pathlib import Path
import compare_rdf_approval_runs as base

def validate_fixed_approval(before,after):
    if not before.get('ApprovalGeneration') or before['ApprovalGeneration']!=after.get('ApprovalGeneration'):
        raise ValueError('Approval state changed; this is a selection-code comparison')

def compare(root):
    root=Path(root).resolve()
    before=base.read(root/'evaluation-before/results.json');after=base.read(root/'evaluation-after/results.json')
    validate_fixed_approval(before,after)
    base.compare(root) # Existing complete-matrix/input/model and source-integrity guards.
    report=base.read(root/'comparison.json')
    required={q['CaseId']:q['SelectedRuleIds'] for q in base.read(root/'selection-preflight.json')['Questions']}
    details=[]
    for phase,data in [('before',before),('after',after)]:
        for o in data['Observations']:
            ex=o['Execution'];answer=ex['Rdf'] if ex else {'Claims':[],'Evidence':[]}
            sources={e['Id']:e for e in answer['Evidence']}
            adopted=[sources[c['EvidenceId']]['RdfSource']['RuleId'] for c in answer['Claims'] if c['EvidenceId'] in sources]
            retained=[a for a in ex.get('SourceConditionRetentions',[]) if a['Kind']=='Rdf'] if ex else []
            original=[]
            if retained:
                # Every appended condition records the unmodified model output. Context IDs
                # remain those of the validated evidence; never infer a model choice from code additions.
                raw=json.loads(retained[0]['ModelSelection'])
                original=[sources[c['evidenceId']]['RdfSource']['RuleId'] for c in raw['claims'] if c['evidenceId'] in sources]
            else:original=adopted
            wanted=required[o['CaseId']]
            details.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],
                'QuestionMatchedApprovedRulesFromPreflight':wanted,'AdoptedRuleIds':adopted,
                'OriginalModelRuleIds':original,'CodeRetainedRuleIds':[sources[a['EvidenceId']]['RdfSource']['RuleId'] for a in retained],
                'DuplicateRuleClaims':len(adopted)-len(set(adopted)),
                'AllSelectedApprovedSummariesPreserved':bool(wanted) and set(wanted).issubset(adopted),
                'SelectedEventRulePreserved':o['CaseId'] in ['Q01','Q02','Q03','Q04'] and bool(wanted) and wanted[0] in adopted,
                'RdfSelectionDiagnostics':ex.get('RdfSelectionDiagnostics',[]) if ex else [],
                'IsGoldAccuracy':False})
    summary=[]
    for config in [c['Id'] for c in before['Configurations']]:
        for phase in ['before','after']:
            chosen=[d for d in details if d['Phase']==phase and d['Configuration']==config]
            summary.append({'Phase':phase,'Configuration':config,
                'EventRulePreservedOutOf4':sum(d['SelectedEventRulePreserved'] for d in chosen),
                'SelectedSummarySetPreservedOutOf5':sum(d['AllSelectedApprovedSummariesPreserved'] for d in chosen),
                'DuplicateRuleClaims':sum(d['DuplicateRuleClaims'] for d in chosen),
                'CodeRetentionObservations':sum(bool(d['CodeRetainedRuleIds']) for d in chosen),
                'CodeRetainedClaims':sum(len(d['CodeRetainedRuleIds']) for d in chosen)})
    scope_timings=[]
    for phase,data in [('before',before),('after',after)]:
        for config in [c['Id'] for c in data['Configurations']]:
            for scope,ids in [('ApprovedArticle50',set(['Q01','Q02','Q03','Q04','Q05'])),('OutsideApprovedArticle50',set('Q%02d'%i for i in range(6,16)))]:
                observations=[o for o in data['Observations'] if o['ConfigurationId']==config and o['CaseId'] in ids]
                scope_timings.append({'Phase':phase,'Configuration':config,'Scope':scope,'Observations':len(observations),'MeanWholeQuerySeconds':statistics.mean(o['EndToEndMilliseconds'] for o in observations)/1000})
    report['ScopeTimings']=scope_timings
    report.update({'ComparisonKind':'Approved nine Rules before/after selection-code change',
        'SameApprovalState':True,'ReapprovalPerformed':False,'RuleSelectionDiagnostics':summary,
        'Caution':'Previous actual approved-state results are the before-code baseline. Both have the same nine approvals. Whole three-card query timing; serial single repeats at different times. Selected-summary preservation is a code/preflight diagnostic, not confirmed gold accuracy or independent human semantic grading. Approved summaries and applicability links are traversed; no general RDFS/OWL or calendar inference was added.'})
    (root/'comparison.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'rule-selection-cases.json').write_text(json.dumps(details,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({'SameApprovalState':True,'RuleSelectionDiagnostics':summary},ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

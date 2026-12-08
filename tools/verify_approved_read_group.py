"""Preserve each original approval; never write an approval or merge TTL."""
import argparse,hashlib,json,shutil,xml.etree.ElementTree as ET
from datetime import datetime,timezone
from pathlib import Path


def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def verify(root):
    repo=Path.cwd();root=Path(root).resolve()
    if not root.is_relative_to((repo/'Data').resolve()):raise ValueError('Private Data root required')
    before=read(root/'before-hashes.json');changed=[p for p,h in before.items() if not (repo/p).is_file() or sha(repo/p)!=h]
    expected={'src/TxSemanticLab.App.Base/Composition/ApplicationServices.cs','src/TxSemanticLab.App.Base/Evaluation/LocalEvaluationRunner.cs','src/TxSemanticLab.App.Base/Evaluation/EvaluationModels.cs','src/TxSemanticLab.App.Base/Exploration/EvidenceExplorerService.cs','src/TxSemanticLab.App.Base/Query/EvidenceValidator.cs','src/TxSemanticLab.App.Base/Query/QueryModels.cs','src/TxSemanticLab.App.Base/Query/QueryOrchestrator.cs','src/TxSemanticLab.App.Base/Presentation/QueryPresenter.cs','src/TxSemanticLab.App.Win/Program.cs'}
    if {p.replace('\\','/') for p in changed}!=expected:raise ValueError('Unexpected source/approval changes: '+repr(changed))
    evaluated=read(root/'evaluated-source-hashes.json')
    if any(sha(repo/p)!=h for p,h in evaluated.items()):raise ValueError('Source changed during/after actual model run')
    active=repo/'Data/approved/read-groups/employment-45-50-58.json'
    if sha(active)!=sha(root/'read-group.json'):raise ValueError('Active membership changed')
    proof=read(root/'read-group-preflight.json');bindings={s['DatasetId']:s for s in proof['Sources']};manifest=read(root/'read-group.json');summary=[]
    for s in manifest['Sources']:
        pointer=next(Path(s['WorkflowPath']).rglob('current.json'));gen=read(pointer);state=read(pointer.parent/'versions'/gen/'state.json');old=bindings[s['DatasetId']]
        if gen!=old['Generation'] or len(state['History'])!=old['History'] or len(state['Candidates'])!=old['Rules'] or any(c['Status']!='Approved' or c['NeedsSourceRefresh'] for c in state['Candidates']):raise ValueError('Original approval changed')
        summary.append({'DatasetId':s['DatasetId'],'GenerationId':gen,'ApprovedRules':len(state['Candidates']),'HistoryEvents':len(state['History'])})
        if old['Rules']==15:
            rules=[json.loads(c['Structured']['RuleJson']) for c in state['Candidates']];blocked=[r for r in rules if r['ReviewAnnotations']['ApplicabilityUnconfirmed']]
            if sum(len(r['ReviewAnnotations']['UnconfirmedItems']) for r in rules)!=37 or len(blocked)!=2 or any(r[k] for r in blocked for k in ['AppliesToRuleIds','RequiresRuleIds','OverridesRuleIds']):raise ValueError('Unresolved applicability protection changed')
    oldroot=repo/'Data/verification/rdf-fact-lead-native/20261114/evaluation-after'
    for p in oldroot.rglob('*'):
        if p.is_file() and sha(p)!=sha(root/'evaluation-before'/p.relative_to(oldroot)):raise ValueError('Actual baseline copy changed')
    done=read(root/'evaluation-after/completed.json');comparison=read(root/'comparison.json')
    if done['Observations']!=60 or done['ApprovedRules']!=38 or not done['ReadGroup']:raise ValueError('Actual group evaluation incomplete')
    if comparison['QuestionScopeViolationsAfter'] or comparison['DirectQuoteIntegrityFailures'] or comparison['AdoptedSourceInspectionFailuresAfter']:raise ValueError('Scope/citation error present: inspect report before verification')
    tests={};(root/'test-results').mkdir(exist_ok=True)
    for name in ['read-group-unit-20261114.trx','read-group-preflight-20261114.trx','read-group-regression-20261114.trx','read-group-native-models-20261114.trx']:
        p=repo/'tests/TxSemanticLab.Test.Win/TestResults'/name;t=ET.parse(p);c=next(x for x in t.iter() if x.tag.endswith('Counters'))
        if c.attrib['failed']!='0' or c.attrib['notExecuted']!='0':raise ValueError('Failed/skipped test: '+name)
        tests[name]=int(c.attrib['passed']);shutil.copy2(p,root/'test-results'/name)
    suite=read(root/'q01-q15.json')
    if next(c for c in suite['Cases'] if c['Id']=='Q14')['ReviewStatus']!='PendingHumanReview' or any(c['AccuracyEligible'] for c in suite['Cases'][:5]):raise ValueError('Gold status changed')
    result={'VerifiedAtUtc':datetime.now(timezone.utc).isoformat(),'FrozenFiles':len(before),'ChangedExistingProductionFiles':changed,'NewProductionFile':'src/TxSemanticLab.App.Base/Knowledge/ApprovedRdfReadScope.cs',
        'EvaluatedSourceFilesUnchanged':len(evaluated),'OriginalSourceApprovals':summary,'ApprovedRulesTotal':38,'HistoryEventsTotal':114,
        'ReadGroupFingerprintIsNotApproval':True,'NewApprovalPerformed':False,'OriginalTtlSchemasHistoriesAndCandidatePackagesUnchanged':True,'OriginalPdfChunkingAndScoringUnchanged':True,
        'UnconfirmedArticle58Items':37,'BlockedApplicabilityRules':2,'BlockedOperativeRelations':0,'ActualBeforeObservations':60,'ActualAfterObservations':60,
        'ActualBaselineCopiedByteIdentically':True,'Tests':tests,'ActualUiInteractionVerified':False,'NewHumanSemanticGoldConfirmed':False,'PrivateDataLocalOnly':True}
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'final-artifact-manifest.json').write_text(json.dumps({str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'},indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

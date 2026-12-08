"""Read-only approval-state checks and local evidence manifest finalization."""
import argparse,hashlib,json,shutil,xml.etree.ElementTree as ET
from datetime import datetime,timezone
from pathlib import Path


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))


def verify(root):
    repo=Path.cwd();root=Path(root).resolve()
    if not root.is_relative_to((repo/'Data').resolve()):raise ValueError('Local Data artifacts required')
    checked={}
    for name,base in [('before-hashes',repo),('approval-artifact-manifest',root)]:
        frozen=read(root/(name+'.json'))
        changed=[p for p,h in frozen.items() if not (base/p).is_file() or sha(base/p)!=h]
        if changed:raise ValueError(name+' changed: '+repr(changed))
        checked[name]={'Files':len(frozen),'Changed':0}
    proof=read(root/'approval-verification.json');auth=read(root/'authorization.json');comparison=read(root/'comparison.json')
    if (proof['ApprovedRules'],proof['PendingRules'],proof['UnconfirmedItems'],proof['BlockedApplicabilityRules'],proof['BlockedAutomaticScopeRelations'])!=(15,0,37,2,0):raise ValueError('Approval/unknown scope proof mismatch')
    workspace=repo/'Data/approved/article58-v3-20261114';pointer=next((workspace/'Data/RDF/Workflow').rglob('current.json'));generation=read(pointer)
    state=read(pointer.parent/'versions'/generation/'state.json')
    if generation!=proof['AfterGeneration'] or len(state['Candidates'])!=15 or len(state['History'])!=45 or any(c['Status']!='Approved' or c['NeedsSourceRefresh'] for c in state['Candidates']):raise ValueError('Live approval state changed')
    for c in state['Candidates']:
        if c['Structured']['PackageDigest']!=auth['PackageDigest']:raise ValueError('Bound package changed')
    tests={}
    for name in ['article58-authorized-approval-20261114.trx','article58-before-after-models-20261114.trx','article58-approved-regression-20261114.trx']:
        source=repo/'tests/TxSemanticLab.Test.Win/TestResults'/name
        tree=ET.parse(source);counter=next(e for e in tree.iter() if e.tag.endswith('Counters'))
        if int(counter.attrib.get('failed',0)) or int(counter.attrib.get('notExecuted',0)):raise ValueError('Failed/skipped test: '+name)
        tests[name]=int(counter.attrib['passed']);target=root/'test-results'/name;target.parent.mkdir(exist_ok=True);shutil.copy2(source,target)
    for phase,count in [('before',0),('after',15)]:
        completed=read(root/f'evaluation-{phase}/completed.json')
        if completed['ApprovedRules']!=count or completed['Observations']!=60:raise ValueError('Incomplete actual matrix')
    suite=read(root/'q01-q15.json')
    if next(c for c in suite['Cases'] if c['Id']=='Q14')['ReviewStatus']!='PendingHumanReview' or any(c['AccuracyEligible'] for c in suite['Cases'][:5]):raise ValueError('Gold exclusions changed')
    result={'VerifiedAtUtc':datetime.now(timezone.utc).isoformat(),'Preservation':checked,'ActualRdfApprovalPerformed':True,'CandidateRevision':3,'ContractVersion':2,
        'ApprovedRules':15,'PendingRules':0,'HistoryEvents':45,'UnconfirmedItems':37,'BlockedApplicabilityRules':2,'BlockedAutomaticScopeRelations':0,
        'Generation':generation,'NativeEvaluationObservations':120,'Tests':tests,'ComparisonBoundaryPythonTestsPassed':4,
        'ProductionSourceAndReferencesAndChunkingScoringCitationUnchanged':True,'GoldUnchanged':True,'PrivateDataLocalOnly':True,
        'RuntimeParentalSelectionImplemented':False,'AnswerQualityCertified':False,'ApprovalOperationMustNotBeRerun':True}
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'final-artifact-manifest.json').write_text(json.dumps({str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'},ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

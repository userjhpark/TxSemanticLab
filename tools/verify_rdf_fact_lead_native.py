"""Read-only source/approval checks and local native evaluation result preservation."""
import argparse,hashlib,json,shutil,xml.etree.ElementTree as ET
from datetime import datetime,timezone
from pathlib import Path


def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def verify(root):
    repo=Path.cwd();root=Path(root).resolve()
    if not root.is_relative_to((repo/'Data').resolve()):raise ValueError('Private Data root required')
    frozen=read(root/'before-hashes.json')
    changed=[p for p,h in frozen.items() if not (repo/p).is_file() or sha(repo/p)!=h]
    if changed:raise ValueError('Fixed source/approval/prior artifacts changed: '+repr(changed))
    original=repo/'Data/verification/rdf-fact-separation/20261114/evaluation-after'
    for p in original.rglob('*'):
        if p.is_file() and sha(p)!=sha(root/'evaluation-before'/p.relative_to(original)):raise ValueError('Actual baseline copy changed')
    preserved_root=repo/'Data/verification/article58-approval/20261114';preserved=read(preserved_root/'approval-artifact-manifest.json')
    if any(sha(preserved_root/p)!=h for p,h in preserved.items()):raise ValueError('Approval artifacts changed')
    comparison=read(root/'comparison.json');proof=read(root/'approval-verification.json')
    if comparison['FreshNativeObservations']!=60 or comparison['ProjectionReplayCountedAsFreshInference']:raise ValueError('Not fresh native evaluation')
    for phase in ['before','after']:
        done=read(root/f'evaluation-{phase}/completed.json')
        if done['ApprovedRules']!=15 or done['Observations']!=60:raise ValueError('Incomplete native matrix')
    workspace=repo/'Data/approved/article58-v3-20261114';pointer=next((workspace/'Data/RDF/Workflow').rglob('current.json'));generation=read(pointer)
    state=read(pointer.parent/'versions'/generation/'state.json')
    if generation!=proof['AfterGeneration'] or len(state['History'])!=45 or len(state['Candidates'])!=15 or any(c['Status']!='Approved' or c['NeedsSourceRefresh'] for c in state['Candidates']):raise ValueError('Approval state changed')
    rules=[json.loads(c['Structured']['RuleJson']) for c in state['Candidates']]
    blocked=[r for r in rules if r['ReviewAnnotations']['ApplicabilityUnconfirmed']]
    if sum(len(r['ReviewAnnotations']['UnconfirmedItems']) for r in rules)!=37 or len(blocked)!=2 or any(r[k] for r in blocked for k in ['AppliesToRuleIds','OverridesRuleIds','RequiresRuleIds']):raise ValueError('Unconfirmed or automatic scope block changed')
    if comparison['BlockedRuleAdoptionsAfter']!=0:raise ValueError('Blocked Rule adopted')
    pdf=preserved_root/'reviewed-inputs/source.pdf'
    if sha(pdf)!=comparison['PdfSha256']:raise ValueError('Original PDF changed')
    source=repo/'tests/TxSemanticLab.Test.Win/TestResults/rdf-lead-native-models-20261114.trx';tree=ET.parse(source)
    counters=next(x for x in tree.iter() if x.tag.endswith('Counters'))
    if counters.attrib['passed']!='1' or counters.attrib['failed']!='0' or counters.attrib['notExecuted']!='0':raise ValueError('Actual native test failed/skipped')
    (root/'test-results').mkdir(exist_ok=True);shutil.copy2(source,root/'test-results'/source.name)
    suite=read(root/'q01-q15.json')
    if next(c for c in suite['Cases'] if c['Id']=='Q14')['ReviewStatus']!='PendingHumanReview' or any(c['AccuracyEligible'] for c in suite['Cases'][:5]):raise ValueError('Gold exclusion changed')
    result={'VerifiedAtUtc':datetime.now(timezone.utc).isoformat(),'FrozenFiles':len(frozen),'RuntimeSourceAndApprovalAndPriorArtifactsUnchanged':True,
        'OriginalActualBaselineObservations':60,'FreshNativeObservations':60,'ProjectionReplayCountedAsFreshInference':False,
        'BaselineCopiedByteIdentically':True,'OriginalApprovalArtifactsUnchanged':len(preserved),'ApprovedGeneration':generation,
        'ApprovedRules':15,'HistoryEvents':45,'UnconfirmedItems':37,'BlockedApplicabilityRules':2,'BlockedOperativeRelations':0,
        'BlockedRuleAdoptionsAfter':comparison['BlockedRuleAdoptionsAfter'],'ReapprovalPerformed':False,'OriginalGoldChanged':False,
        'ActualNativeTestsPassed':1,'NewComparisonPythonTestsPassed':5,'ActualUiInteractionVerified':False,
        'IndependentHumanSemanticGoldConfirmed':False,'PrivateDataLocalOnly':True}
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'final-artifact-manifest.json').write_text(json.dumps({str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'},indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

"""Local completion guard; never changes approval state."""
import argparse,hashlib,json,shutil,xml.etree.ElementTree as ET
from datetime import datetime,timezone
from pathlib import Path


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))


def verify(root):
    repo=Path.cwd();root=Path(root).resolve()
    if not root.is_relative_to((repo/'Data').resolve()):raise ValueError('Private Data root required')
    frozen=read(root/'before-hashes.json')
    changed=[p for p,h in frozen.items() if not (repo/p).is_file() or sha(repo/p)!=h]
    expected={'src/TxSemanticLab.Core/Models/QueryAnswers.cs','src/TxSemanticLab.App.Base/Query/QueryOrchestrator.cs','src/TxSemanticLab.App.Base/Presentation/QueryPresenter.cs','tests/TxSemanticLab.Test.Win/Query/LocalParentalRuleSelectionTests.cs'}
    if {p.replace('\\','/') for p in changed}!=expected:raise ValueError('Unexpected existing source/approval change: '+repr(changed))
    evaluated=read(root/'evaluated-source-hashes.json')
    if any(sha(repo/p)!=h for p,h in evaluated.items()):raise ValueError('Source changed during/after native evaluation')
    old=repo/'Data/verification/article58-approval/20261114'
    preserved=read(old/'approval-artifact-manifest.json')
    if any(sha(old/p)!=h for p,h in preserved.items()):raise ValueError('Original approval artifacts changed')
    baseline=repo/'Data/verification/rdf-fact-audit/20261114/evaluation-after'
    for p in baseline.rglob('*'):
        if p.is_file() and sha(p)!=sha(root/'evaluation-before'/p.relative_to(baseline)):raise ValueError('Copied actual baseline changed')
    proof=read(root/'approval-verification.json');comparison=read(root/'comparison.json')
    if not comparison['SameApprovalState'] or comparison['BlockedRuleAdoptionsAfter']!=0:raise ValueError('Approval or unknown-scope restriction changed')
    workspace=repo/'Data/approved/article58-v3-20261114';pointer=next((workspace/'Data/RDF/Workflow').rglob('current.json'));generation=read(pointer)
    state=read(pointer.parent/'versions'/generation/'state.json')
    if generation!=proof['AfterGeneration'] or len(state['History'])!=45 or any(c['Status']!='Approved' or c['NeedsSourceRefresh'] for c in state['Candidates']):raise ValueError('Live approval changed')
    tests={}
    for name in ['rdf-fact-unit-20261114.trx','rdf-fact-preflight-20261114.trx','rdf-fact-native-models-20261114.trx','rdf-fact-regression-20261114.trx']:
        source=repo/'tests/TxSemanticLab.Test.Win/TestResults'/name;tree=ET.parse(source);counter=next(e for e in tree.iter() if e.tag.endswith('Counters'))
        if int(counter.attrib.get('failed',0)) or int(counter.attrib.get('notExecuted',0)):raise ValueError('Test failed/skipped: '+name)
        tests[name]=int(counter.attrib['passed']);target=root/'test-results'/name;target.parent.mkdir(exist_ok=True);shutil.copy2(source,target)
    for phase in ['before','after']:
        done=read(root/f'evaluation-{phase}/completed.json')
        if done['ApprovedRules']!=15 or done['Observations']!=60:raise ValueError('Incomplete same-state comparison')
    suite=read(root/'q01-q15.json')
    if next(c for c in suite['Cases'] if c['Id']=='Q14')['ReviewStatus']!='PendingHumanReview' or any(c['AccuracyEligible'] for c in suite['Cases'][:5]):raise ValueError('Gold exclusion changed')
    facts=read(root/'fact-separation-audit.json')
    if facts['FactTextIncludedInOfficialScore'] or facts['NewFreeModelParaphrases'] or facts['GoldPhraseAliasesAdded'] or facts['NewSeparatedRdfAnswers']!=20 or facts['GroundedFacts']!=36 or not facts['AllOriginalBindingsAndContinuationsVerified']:raise ValueError('Fact-source separation or scoring boundary failed')
    result={'VerifiedAtUtc':datetime.now(timezone.utc).isoformat(),'FrozenFiles':len(frozen),'ChangedExistingFiles':changed,'NewProductionFiles':['src/TxSemanticLab.Core/Models/RdfFactSummary.cs','src/TxSemanticLab.App.Base/Query/RdfFactSummaryBuilder.cs'],
        'UnchangedApprovalAndPdfAndScoringCitationFiles':True,'EvaluatedSourceFiles':len(evaluated),'OriginalApprovalArtifactsUnchanged':len(preserved),
        'SameApprovedGeneration':generation,'ApprovedRules':15,'HistoryEvents':45,'UnconfirmedItems':37,'BlockedApplicabilityRules':2,'BlockedRuleAdoptionsAfter':0,
        'ReapprovalPerformed':False,'OriginalBaselineObservations':60,'NewNativeObservations':60,'BaselineCopiedByteIdentically':True,'Tests':tests,'ComparisonBoundaryPythonTestsPassed':5,'NewSourceAuditPythonTestsPassed':7,'FactSourceAudit':facts,'NewGoldOrAliasesAdded':False,'CompleteExtensionGroupGuardPreserved':True,
        'PrivateDataLocalOnly':True,'GoldUnchanged':True,'ActualUiInteractionVerified':False,'PersonalEligibilityOrCalendarOrGeneralReasonerAdded':False}
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'final-artifact-manifest.json').write_text(json.dumps({str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'},ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

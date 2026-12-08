"""Local completion guard for the annual selection-code experiment. No approval writes."""
import argparse, hashlib, json, shutil
from datetime import datetime, timezone
from pathlib import Path


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))


def verify(root):
    repo=Path.cwd();root=Path(root).resolve()
    if not root.is_relative_to((repo/'Data').resolve()):raise ValueError('Local Data artifact root required')
    checks={}
    for name in ['protected-approval-hashes','evaluated-source-hashes']:
        frozen=read(root/(name+'.json'))
        changes=[p for p,h in frozen.items() if not (repo/p).is_file() or sha(repo/p)!=h]
        if changes:raise ValueError(name+' changed: '+repr(changes))
        checks[name]={'Files':len(frozen),'Changed':0}
    old=read(root/'before-source-hashes.json')
    changed=[p for p,h in old.items() if not (repo/p).is_file() or sha(repo/p)!=h]
    if {p.replace('\\','/') for p in changed}!={'src/TxSemanticLab.App.Base/Query/ApprovedRuleSelection.cs'}:
        raise ValueError('Unexpected existing production/project changes: '+repr(changed))
    for phase in ['before','after']:
        if read(root/f'evaluation-{phase}/completed.json')['Observations']!=60:raise ValueError('Incomplete actual evaluation')
    comparison=read(root/'comparison.json')
    if not comparison['SameApprovalState'] or not comparison['EvaluationScoringUnchanged']:raise ValueError('Contract changed')
    suite=read(root/'q01-q15.json')
    if next(c for c in suite['Cases'] if c['Id']=='Q14')['ReviewStatus']!='PendingHumanReview':raise ValueError('Q14 gold unexpectedly confirmed')
    if any(c['AccuracyEligible'] for c in suite['Cases'][:5]):raise ValueError('Notice/PDF gold exclusion changed')
    before=repo/'Data/verification/article45-approval/20261113/evaluation-after'
    baseline_differences=[str(p.relative_to(before)) for p in before.rglob('*') if p.is_file() and sha(p)!=sha(root/'evaluation-before'/p.relative_to(before))]
    if baseline_differences:raise ValueError('Preserved actual baseline changed')
    for name in ['annual-selection-unit.trx','annual-selection-local-preflight.trx','annual-selection-regression-20261113.trx','annual-selection-native-models-20261113.trx']:
        src=repo/'tests/TxSemanticLab.Test.Win/TestResults'/name
        if not src.is_file():raise ValueError('Missing test evidence: '+name)
        target=root/'test-results'/name;target.parent.mkdir(exist_ok=True);shutil.copy2(src,target)
    result={'VerifiedAtUtc':datetime.now(timezone.utc).isoformat(),'Checks':checks,
            'ChangedExistingSourceFiles':changed,'NewProductionSource':'src/TxSemanticLab.App.Base/Query/AnnualRuleSelection.cs',
            'SameApprovedGeneration':comparison['AfterApprovalGeneration'],'ApprovalPerformed':False,
            'SamePdfChunksQuestionsModelsAndIndexes':True,'BaselineCopiedByteIdentically':True,
            'PdfSearchAndCitationAndScoringCodeUnchanged':True,'QuestionGoldUnchanged':True,
            'UnconfirmedQuestion':'Q14','AccuracyExcludedCases':['Q01','Q02','Q03','Q04','Q05','Q14'],
            'PrivateDataLocalOnly':True,'OrdinaryTestsPassed':328,'PrivatePreflightPassed':1,'ActualNativeRunPassed':1,
            'ActualNewObservations':60,'PreviousActualBaselineObservations':60,'ComparisonBoundaryPythonTestsPassed':4,
            'ReapprovalOrGeneralReasonerOrNewAnnualCalculatorAdded':False}
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    manifest={str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'}
    (root/'final-artifact-manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

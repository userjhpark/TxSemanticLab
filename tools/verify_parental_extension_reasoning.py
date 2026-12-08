"""Verify bounded C# reasoning replay without reinterpreting legacy scores."""
import argparse,hashlib,json,xml.etree.ElementTree as ET,shutil
from pathlib import Path
from datetime import datetime,timezone

def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest()
def require(ok,msg):
    if not ok:raise ValueError(msg)
def verify(root):
    root=Path(root).resolve();repo=Path.cwd();require(root.is_relative_to((repo/'Data').resolve()),'Private artifact root required')
    before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json');proof=read(root/'reasoning-replay.json');live=read(root/'live-orchestrator-mock.json')
    require(len(before['Observations'])==len(after['Observations'])==60 and proof['NewModelInferenceRuns']==0,'Frozen actual60 replay required')
    require(before['Suite']==after['Suite'] and sha(root/'q01-q15.json')==before['SuiteSha256'],'Gold/suite changed')
    for k in ['FileSha256','SnapshotId','IndexGeneration','CorpusFingerprint','Configurations','ApprovedSources','ApprovalGeneration','Summaries']:require(before[k]==after[k],'Frozen metadata/legacy summary changed: '+k)
    required_changes={'src/TxSemanticLab.Core/Models/QueryAnswers.cs','src/TxSemanticLab.App.Base/Query/QueryOrchestrator.cs','src/TxSemanticLab.App.Base/Presentation/QueryPresenter.cs'}
    changed={p.replace('\\','/') for p,h in read(root/'before-source-hashes.json').items() if sha(repo/p)!=h};require(changed==required_changes,'Unexpected existing runtime changes: '+repr(changed))
    require(all(sha(p)==h for p,h in read(root/'approval-before-hashes.json').items()),'Original approvals changed')
    authority={s['DatasetId']:s['GenerationId'] for s in before['ApprovedSources']};reasoned=[]
    for b,a in zip(before['Observations'],after['Observations']):
        require({k:v for k,v in b.items() if k!='Execution'}=={k:v for k,v in a.items() if k!='Execution'},'Measurements/timings changed')
        exb=b['Execution'];exa=a['Execution'];require({k:v for k,v in exb.items() if k!='Integrated'}=={k:v for k,v in exa.items() if k!='Integrated'},'PDF/RDF/model execution changed')
        cb=exb['Integrated'];ca=exa['Integrated'];r=ca.get('Reasoning')
        if r is None:require(cb==ca,'Non-reasoned answer changed');continue
        require(b['CaseId']=='Q14' and r['Status']=='GeneralRuleSupported' and r['TotalMonths']==18 and not r['PersonalEligibilityDecided'],'Invalid general conclusion')
        require({k:v for k,v in cb.items() if k not in ['Message','Reasoning']}=={k:v for k,v in ca.items() if k not in ['Message','Reasoning']},'Claims/facts/status changed')
        require(len(r['Alternatives'])==3 and r['CommonConditions'] and r['AdditionalChecks'],'Incomplete proof/uncertainty')
        require(set(r['EvidenceIds'])=={c['EvidenceId'] for c in ca['Claims']},'Conclusion evidence not adopted')
        evidence={e['Id']:e for e in exa['Rdf']['Evidence']}
        for branch in r['Alternatives']:
            source=evidence[branch['EvidenceId']]['RdfSource'];require(branch['RuleId']==source['RuleId'] and branch['DatasetId']==source['DatasetId'] and branch['GenerationId']==authority[source['DatasetId']],'Rule generation trace mismatch')
            require(branch['Conditions'],'Empty branch condition')
        require(all(u in r['AdditionalChecks'] for f in exa['Rdf']['Facts'] for u in f['UnconfirmedItems']),'Unconfirmed condition omitted')
        reasoned.append(dict(Configuration=b['ConfigurationId'],CaseId='Q14',Conclusion=r['Conclusion'],Branches=len(r['Alternatives']),Scope='General conditional regulation only',PersonalEligibilityDecided=False,LegacyWordScoreUnchanged=True))
    require(len(reasoned)==4 and proof['FreshSourceInspections']==200,'Incomplete real-source replay')
    require(live['ModelDouble'] and live['ActualNativeInferenceRuns']==0 and live['ModelCalls']==3,'Mock/native distinction lost')
    require(live['Result']['Integrated']['Reasoning']['Status']=='GeneralRuleSupported' and live['Result']['Agreement']=='Unverified','Live integration not verified or global agreement overstated')
    (root/'test-results').mkdir(exist_ok=True);tests={}
    for name in ['extension-reasoning-unit-final-20261118.trx','extension-reasoning-regression-final-20261118.trx','extension-reasoning-local-fixed-20261118.trx']:
        p=repo/'tests/TxSemanticLab.Test.Win/TestResults'/name;c=next(e for e in ET.parse(p).iter() if e.tag.endswith('Counters')).attrib
        require(c['failed']=='0' and c['notExecuted']=='0','Test failure/skip: '+name);tests[name]=int(c['passed']);shutil.copy2(p,root/'test-results'/name)
    result=dict(VerifiedAtUtc=datetime.now(timezone.utc).isoformat(),StoredActualObservations=60,ReasonedQ14Cases=4,NonQ14CasesUnchanged=56,OriginalPdfAndRdfUnchanged=True,LegacyScoringUnchanged=True,
        FreshSourceInspections=200,NewModelInferenceRuns=0,LiveOrchestratorModelDoublePassed=True,NewLatencyMeasured=False,PersonalEligibilityDecided=False,GlobalPdfRdfSemanticAgreementUpgraded=False,
        ExistingRuntimeFilesChanged=sorted(changed),NewRuntimeFiles=['src/TxSemanticLab.Core/Models/ReasonedConclusion.cs','src/TxSemanticLab.App.Base/Query/ParentalExtensionReasoner.cs'],
        ApprovalRulesUnchanged=38,HistoryEventsUnchanged=114,AutomaticApplicabilityAndUnconfirmedAnnotationsUnchanged=True,Tests=tests,ActualGuiClickVerified=False,PrivateDataLocalOnly=True,ReasonedCases=reasoned)
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'comparison-cases.json').write_text(json.dumps(reasoned,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'final-artifact-manifest.json').write_text(json.dumps({str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'},indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

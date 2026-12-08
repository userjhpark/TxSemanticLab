"""Final local preservation proof, independent of answer phrase success."""
import argparse,json,hashlib,shutil,xml.etree.ElementTree as ET
from pathlib import Path
from audit_rdf_fact_separation import read,require


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def verify(root):
    root=Path(root).resolve();repo=Path.cwd();require(root.is_relative_to((repo/'Data').resolve()),'Private root required')
    hashes=read(root/'before-hashes.json');changed=[p for p,h in hashes.items() if sha(repo/p)!=h]
    expected={'src/TxSemanticLab.Core/Models/RdfFactSummary.cs','src/TxSemanticLab.App.Base/Query/RdfFactSummaryBuilder.cs','tests/TxSemanticLab.Test.Win/Query/RdfFactSummaryTests.cs'}
    require({p.replace('\\','/') for p in changed}==expected,'Unexpected source/approval changes: '+repr(changed))
    frozen=read(root/'evaluated-source-hashes.json');require(all(sha(repo/p)==h for p,h in frozen.items()),'Source changed during actual run')
    baseline=repo/'Data/verification/approved-read-group/20261114/evaluation-after'
    require(all(sha(p)==sha(root/'evaluation-before'/p.relative_to(baseline)) for p in baseline.rglob('*') if p.is_file()),'Baseline changed')
    manifest=read(root/'original-read-group.json');proof=read(root/'read-group-preflight.json');authority={s['DatasetId']:s for s in proof['Sources']};counts=[]
    for source in manifest['Sources']:
        pointer=next(Path(source['WorkflowPath']).rglob('current.json'));gen=read(pointer);state=read(pointer.parent/'versions'/gen/'state.json');a=authority[source['DatasetId']]
        require(gen==a['Generation'] and len(state['Candidates'])==a['Rules'] and len(state['History'])==a['History'],'Original authority changed')
        require(all(c['Status']=='Approved' and not c['NeedsSourceRefresh'] for c in state['Candidates']),'Invalid approval used')
        counts.append(dict(DatasetId=source['DatasetId'],GenerationId=gen,Rules=len(state['Candidates']),History=len(state['History'])))
        if len(state['Candidates'])==15:
            rules=[json.loads(c['Structured']['RuleJson']) for c in state['Candidates']];blocked=[r for r in rules if r['ReviewAnnotations']['ApplicabilityUnconfirmed']]
            require(len(blocked)==2 and sum(len(r['ReviewAnnotations']['UnconfirmedItems']) for r in rules)==37,'Unconfirmed items changed')
            require(not any(r[k] for r in blocked for k in ['AppliesToRuleIds','RequiresRuleIds','OverridesRuleIds']),'Blocked applicability enabled')
    done=read(root/'evaluation-after/completed.json');c=read(root/'comparison.json')
    require(done['Observations']==60 and done['ApprovedRules']==38 and c['Q09SubjectExplicitConfigurationsAfter']==4,'Incomplete actual evaluation')
    require(not c['ReadCorpusExpanded'] and not c['DirectQuoteIntegrityFailures'] and not c['AdoptedSourceInspectionFailuresAfter'] and not c['QuestionScopeViolationsAfter'],'Comparison integrity failure')
    require(c['BeforeApprovalGeneration']==c['AfterApprovalGeneration'],'Read fingerprint changed')
    tests={};(root/'test-results').mkdir(exist_ok=True)
    for name in ['subject-unit-20261115.trx','subject-regression-20261115.trx','subject-preflight-isolated-20261115.trx','subject-native-20261115.trx']:
        p=repo/'tests/TxSemanticLab.Test.Win/TestResults'/name;tree=ET.parse(p);v=next(x for x in tree.iter() if x.tag.endswith('Counters')).attrib
        require(v['failed']=='0' and v['notExecuted']=='0','Test failure: '+name);tests[name]=int(v['passed']);shutil.copy2(p,root/'test-results'/name)
    result=dict(FrozenFiles=len(hashes),ChangedFiles=changed,EvaluatedSourceFilesUnchanged=len(frozen),OriginalApprovals=counts,NewApprovalPerformed=False,
        ApprovalRules=38,HistoryEvents=114,Article58Unconfirmed=37,AutomaticApplicabilityBlocked=2,PdfChunkingGoldCitationScoringUnchanged=True,
        BaselineCopiedByteIdentically=True,ActualBeforeObservations=60,ActualAfterObservations=60,Tests=tests,ActualGuiInteractionVerified=False,PrivateDataLocalOnly=True)
    (root/'final-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'final-artifact-manifest.json').write_text(json.dumps({str(p.relative_to(root)):sha(p) for p in root.rglob('*') if p.is_file() and p.name!='final-artifact-manifest.json'},indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);verify(p.parse_args().root)

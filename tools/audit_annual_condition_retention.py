"""Local-only annual source-condition audit. Does not change answers, gold or scoring."""
import argparse
import hashlib
import json
from collections import Counter
from pathlib import Path
from audit_source_condition_retention import read


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('root',type=Path)
    root=parser.parse_args().root.resolve()
    if not root.is_relative_to(Path('Data').resolve()): parser.error('Local Data root required')
    before=read(read(root/'baseline.json')['BaselineReport'])
    after=read(Path(read(root/'latest-run.json')['Directory'])/'Data/Results/results.json')
    criterion=read(root/'q09-source-conditions.json')
    spans=criterion['Spans']
    assert [hashlib.sha256(v.encode()).hexdigest() for v in spans.values()]==criterion['SpanHashes']
    assert all(hashlib.sha256(Path(f).read_bytes()).hexdigest()==digest for f,digest in read(root/'unchanged-gates.json').items())
    key=lambda r:(r['ConfigurationId'],r['CaseId'],r['Repetition'])
    old={key(r):r for r in before['Observations']}
    assert len(old)==len(after['Observations'])==60
    cases=[];changes=[];operations=[]
    for row in after['Observations']:
        prior=old[key(row)];a=row['Execution'];b=prior['Execution'];assert a and b
        operations += [dict(Configuration=row['ConfigurationId'],CaseId=row['CaseId'],**op) for op in a.get('SourceConditionRetentions',[])]
        for kind in ['Pdf','Rdf','Integrated']:
            different=[f for f in ['Status','Message','Claims'] if a[kind][f]!=b[kind][f]]
            if different: changes.append(dict(Configuration=row['ConfigurationId'],CaseId=row['CaseId'],Kind=kind,Differences=different))
        if row['CaseId']==criterion['CaseId']:
            bc=b['Pdf']['Claims'];ac=a['Pdf']['Claims']
            cases.append(dict(Configuration=row['ConfigurationId'],Before={name:any(span in c['Quote'] for c in bc) for name,span in spans.items()},After={name:any(span in c['Quote'] for c in ac) for name,span in spans.items()},PriorClaimsPreserved=all(c in ac for c in bc),AddedByCode=len(a.get('SourceConditionRetentions',[])),BeforeMilliseconds=prior['EndToEndMilliseconds'],AfterMilliseconds=row['EndToEndMilliseconds']))
    executions=[r['Execution'] for r in after['Observations']]
    eligible=sum(c['ReviewStatus']=='Confirmed' and c.get('AccuracyEligible',True) for c in after['Suite']['Cases'])
    assert all(s['ConfirmedFactAccuracy']['Denominator']==eligible for s in after['Summaries'])
    result=dict(Method='Exact original source spans; diagnostic only, no modified gold',Observations=60,Q09=cases,BeforeComplete=sum(all(r['Before'].values()) for r in cases),AfterComplete=sum(all(r['After'].values()) for r in cases),AnswerChanges=changes,RetentionOperations=operations,OperationsByReason=dict(Counter(op['Reason'] for op in operations)),CalculationResults=sum(e.get('AnnualLeave') is not None for e in executions),Conversations=sum(e.get('Conversation') is not None for e in executions),SystemResponses=sum('SystemClockOnly' in e['Integrated']['Warnings'] or e.get('StructuredDate') is not None for e in executions),PdfAnswerCalls=sum(s['Purpose']=='PdfAnswer' for e in executions for s in e['GenerationSteps']),AccuracyEligible=eligible,UnchangedValidatorScoringChunker=True,ApprovedCompanyRdf=0,PrivateDataLocalOnly=True)
    (root/'annual-source-retention-audit.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({k:v for k,v in result.items() if k not in ['AnswerChanges','RetentionOperations']},ensure_ascii=False,indent=2))
    assert len(cases)==4 and all(all(c['After'].values()) and c['PriorClaimsPreserved'] for c in cases),'Q09 source bundle preservation failed'


if __name__=='__main__':main()

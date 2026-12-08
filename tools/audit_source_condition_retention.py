"""Local-only source-condition retention audit; does not modify gold or scoring."""
import argparse
import hashlib
import json
from pathlib import Path


def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('root', type=Path)
    args = parser.parse_args()
    root = args.root.resolve()
    if not root.is_relative_to(Path('Data').resolve()):
        parser.error('Local Data output required')
    meta = read(root/'baseline.json')
    before = read(meta['BaselineReport'])
    after = read(Path(read(root/'latest-run.json')['Directory'])/'Data/Results/results.json')
    criterion = read(root/'q02-source-condition-criterion.json')
    span = criterion['Span']
    assert hashlib.sha256(span.encode()).hexdigest() == criterion['SpanSha256']
    gates = read(root/'unchanged-gates.json')
    assert all(hashlib.sha256(Path(p).read_bytes()).hexdigest() == digest for p, digest in gates.items())
    key = lambda row: (row['ConfigurationId'], row['CaseId'], row['Repetition'])
    old = {key(row): row for row in before['Observations']}
    assert len(after['Observations']) == len(old) == 60
    changes, cases, operations = [], [], []
    for row in after['Observations']:
        prior = old[key(row)]
        execution = row['Execution']
        assert execution is not None and prior['Execution'] is not None
        for kind in ['Pdf','Rdf','Integrated']:
            a, b = prior['Execution'][kind], execution[kind]
            differences = [field for field in ['Status','Message','Claims'] if a[field] != b[field]]
            if differences:
                changes.append(dict(Configuration=row['ConfigurationId'], CaseId=row['CaseId'], Kind=kind, Differences=differences))
        retained = execution.get('SourceConditionRetentions', [])
        operations += [dict(Configuration=row['ConfigurationId'],CaseId=row['CaseId'],**operation) for operation in retained]
        if row['CaseId'] == criterion['CaseId']:
            old_claims, new_claims = prior['Execution']['Pdf']['Claims'], execution['Pdf']['Claims']
            cases.append(dict(Configuration=row['ConfigurationId'],
                BeforeCovered=any(span in c['Quote'] for c in old_claims),
                AfterCovered=any(span in c['Quote'] for c in new_claims),
                PriorClaimsPreserved=all(c in new_claims for c in old_claims),
                AddedByCode=len(retained), ModelAlreadySelectedCondition=not retained and any(span in c['Quote'] for c in new_claims)))
    executions = [r['Execution'] for r in after['Observations']]
    eligible = sum(c['ReviewStatus']=='Confirmed' and c.get('AccuracyEligible',True) for c in after['Suite']['Cases'])
    assert all(s['ConfirmedFactAccuracy']['Denominator']==eligible for s in after['Summaries'])
    result = dict(Method='Exact original-span diagnostic only; not semantic correctness or changed gold',
        Observations=len(executions), BeforeCoverage=sum(r['BeforeCovered'] for r in cases),
        AfterCoverage=sum(r['AfterCovered'] for r in cases), Q02=cases, AnswerChanges=changes,
        RetentionOperations=operations, RetentionOperationCount=len(operations), UnchangedValidatorScoringChunker=True,
        CalculationResults=sum(e.get('AnnualLeave') is not None for e in executions),
        Conversations=sum(e.get('Conversation') is not None for e in executions),
        SystemResponses=sum('SystemClockOnly' in e['Integrated']['Warnings'] or e.get('StructuredDate') is not None for e in executions),
        AccuracyEligible=eligible, ApprovedCompanyRdf=0, PrivateDataLocalOnly=True)
    (root/'source-retention-audit.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({k:v for k,v in result.items() if k not in ['RetentionOperations','AnswerChanges']},ensure_ascii=False,indent=2))
    assert len(cases)==4 and all(c['AfterCovered'] and c['PriorClaimsPreserved'] for c in cases), 'Q02 preservation failed; inspect local audit'


if __name__ == '__main__':
    main()

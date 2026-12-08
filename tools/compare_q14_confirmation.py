"""A user-authorized scope confirmation changes eligibility, never the literal scorer."""
import argparse,csv,hashlib,json
from pathlib import Path
from audit_rdf_fact_separation import read,require
from audit_rdf_literal_causes import normalize,literal_present

def validate_suite_delta(before,after):
    require({k:v for k,v in before.items() if k!='Cases'}=={k:v for k,v in after.items() if k!='Cases'},'Suite metadata changed')
    require(len(before['Cases'])==len(after['Cases'])==15,'Expected same15 cases')
    allowed={'ReviewStatus','AccuracyEligible','AccuracyExclusionReason','Reviewer','ReviewNote','IndependentSourceText'}
    for b,a in zip(before['Cases'],after['Cases']):
        require(a['Id']==b['Id'],'Question order/identity changed')
        if a['Id']!='Q14':require(a==b,'Other question changed')
        else:
            require(all(a.get(k)==b.get(k) for k in set(a)|set(b) if k not in allowed),'Q14 question/literal facts changed')
            require(b['ReviewStatus']=='PendingHumanReview' and not b['AccuracyEligible'],'Unexpected before status')
            require(a['ReviewStatus']=='Confirmed' and a['AccuracyEligible'] and a['Reviewer'] and a['ReviewNote'],'Scoped human confirmation required')

def compare(root):
    root=Path(root).resolve();require(root.is_relative_to(Path('Data').resolve()),'Private root required')
    before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json');consent=read(root/'q14-confirmation.json');proof=read(root/'replay-verification.json')
    validate_suite_delta(before['Suite'],after['Suite']);require(proof['BaselineScoresExactlyReproduced'] and proof['NewModelInferenceRuns']==0,'Actual C# scorer replay required')
    require(consent['Status']=='ConfirmedWithinSpecifiedScope' and not consent['NewRdfApprovalPerformed'],'Consent scope changed')
    for key in ['FileSha256','SnapshotId','IndexGeneration','CorpusFingerprint','ApprovalGeneration','ApprovedSources','Configurations']:
        require(before[key]==after[key],'Frozen source/config changed: '+key)
    require(len(before['Observations'])==len(after['Observations'])==60,'Expected frozen actual60')
    old={(o['ConfigurationId'],o['CaseId'],o['Repetition']):o for o in before['Observations']};changes=0;rows=[]
    snapshot=read(root/'source-snapshot.json');paragraph=next(c['Content'] for c in snapshot['Chunks'] if c['ProvisionId']=='stage11-local-document/main/article/58/paragraph/3');first_sentence=paragraph.split('또한')[0].strip()
    expected_rules={'a58-p3-both-parents','a58-p3-single-parent','a58-p3-disabled-child'}
    for o in after['Observations']:
        b=old[(o['ConfigurationId'],o['CaseId'],o['Repetition'])]
        require({k:v for k,v in o.items() if k!='Answers'}=={k:v for k,v in b.items() if k!='Answers'},'Stored execution/timings changed')
        for a,m in zip(o['Answers'],b['Answers']):
            require(a['Kind']==m['Kind'] and a['CitationIntegrity']==m['CitationIntegrity'] and a['QuoteIntegrity']==m['QuoteIntegrity'],'Citation criterion/score changed')
            if o['CaseId']!='Q14':require(a==m,'Other case score changed')
            else:
                changes+=a!=m;require(m['ExpectedFactMatch'] is None and a['ExpectedFactMatch'] is False,'Existing abstract required phrase must not be rescued')
                answer=o['Execution'][a['Kind']];text=normalize(' '.join(c['Quote'] for c in answer['Claims']))
                literal=[any(literal_present(text,x) for x in g['Alternatives']) for g in after['Suite']['Cases'][13]['Facts']]
                if a['Kind']=='Pdf':covered=normalize(first_sentence) in text
                else:
                    facts=answer['Facts'];covered=expected_rules=={f['RuleId'] for f in facts} and all('총1년6개월' in normalize(f['Text']) for f in facts)
                require(covered,'Human-confirmed general scope not present')
                rows.append(dict(Configuration=o['ConfigurationId'],Kind=a['Kind'],CaseId='Q14',BeforeFactMatch=m['ExpectedFactMatch'],AfterFactMatch=a['ExpectedFactMatch'],LiteralGroups=literal,
                    ConfirmedScopeSourceCoverage=True,ScopeCoverageIsNotOfficialLiteralScore=True,IndividualEligibilityDecided=False,UnconfirmedConditionsResolved=False))
    summaries=[]
    for phase,d in [('before',before),('after',after)]:
        for s in d['Summaries']:summaries.append(dict(Phase=phase,Configuration=s['ConfigurationId'],Kind=s['Kind'],FactCorrect=s['ConfirmedFactAccuracy']['Numerator'],FactTotal=s['ConfirmedFactAccuracy']['Denominator'],CitationValid=s['CitationIntegrity']['Numerator'],CitationTotal=s['CitationIntegrity']['Denominator'],MeanRecordedQueryMilliseconds=s['MeanMilliseconds']))
    result=dict(ComparisonKind='Frozen actual answers rescored after scoped user confirmation of Q14',NewModelInferenceRuns=0,ActualStoredObservations=60,QuestionsUnchanged=15,
        PdfChunksAndAnswersChanged=False,ScoringAlgorithmChanged=False,LiteralFactGroupsChanged=False,AccuracyDenominatorBefore=9,AccuracyDenominatorAfter=10,
        ChangedAnswerMeasurements=changes,Q14OfficialLiteralFailures=12,Q14ConfirmedScopeCoverageChecks=len(rows),Q01ToQ05StillExcluded=True,RemainingPendingGoldCases=[],
        UnconfirmedArticle58ItemsPreserved=37,AutomaticApplicabilityBlockedRules=2,NewLatencyMeasured=False,NewRdfApprovalPerformed=False,PrivateDataLocalOnly=True,
        Caution='Scoped user confirmation; unchanged literal scorer.')
    result['Caution']='Q14 scope is confirmed, but the unchanged literal phrase 확장 적용 조건 is absent from correct source-based answers. The denominator change is not a model regression. Scope source coverage is separate from official scoring; detailed conditions and blocked applicability remain unconfirmed.'
    (root/'comparison.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');(root/'q14-case-comparison.json').write_text(json.dumps(rows,ensure_ascii=False,indent=2),encoding='utf-8')
    with (root/'comparison-summary.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(summaries[0]));w.writeheader();w.writerows(summaries)
    print(json.dumps(result,ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

"""Strict content-bound Q14 element review, separate from unchanged literal scores."""
import argparse,csv,hashlib,json
from pathlib import Path
from audit_rdf_fact_separation import read,require,validate_fact

ASSERTIONS=[
 {'Subject':'BothParentsEach','Comparison':'AtLeast','DurationMonths':3,'CombinedMonthsCondition':False},
 {'Subject':'SingleParent','IndependentBranch':True,'RequiresBothParentsThreeMonths':False},
 {'Subject':'ParentOfSeverelyDisabledChild','IndependentBranch':True,'RequiresBothParentsThreeMonths':False,'RequiresSingleParent':False},
 {'Operator':'Or','Branches':['E1','E2','E3'],'AllBranchesRequired':False},
 {'DurationRole':'TotalAfterExtension','DurationMonths':18,'AddEighteenMonthsToOriginal':False}]
GUARDS=['ValidExistingCitations','NoBlockedRuleOrIndividualAutomaticApplication','UnconfirmedDetailsNotResolved']
FIELDS={'Pdf':['ClaimQuote'],'Rdf':['FactText','FactQualification'],'Integrated':['FactText','FactQualification']}
BLOCKED={'a58-p3-split','a58-p4-business-exception'}

def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest()
def answer_signature(answer):return hashlib.sha256(json.dumps(answer,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode('utf-8')).hexdigest()
def same_assertion(a,b):return json.dumps(a,sort_keys=True,separators=(',',':'))==json.dumps(b,sort_keys=True,separators=(',',':'))
def validate_rubric(rubric):
    require(rubric['SchemaVersion']==1 and rubric['CaseId']=='Q14','Unsupported rubric version/case')
    require([i['Id'] for i in rubric['Items']]==['E1','E2','E3','E4','E5'],'All5 items required')
    require(same_assertion([i['RequiredAssertion'] for i in rubric['Items']],ASSERTIONS),'User-confirmed logical assertions changed')
    require(rubric['RequiredGuards']==GUARDS and rubric['NarrativeFields']==FIELDS,'Guard or narrative scope changed')
    require(rubric['LegacyLiteralScoringUnchanged'] and rubric['NoMixedWholeSuiteAccuracy'],'Separate legacy criterion required')

def assess(answer,measurement,execution,review,rubric,snapshot):
    validate_rubric(rubric)
    require(review['ReviewerKind']=='AssistantSourceComparison','Output review is not a new human grading claim')
    if answer_signature(answer)!=review['AnswerSignature']:
        return dict(Status='NeedsNewContentReview',Passed=False,CoreItemsSatisfied=0,CoreItemsTotal=5,Items=[],Guards={})
    require(answer['Kind']==review['Kind']==measurement['Kind'],'Answer kind mismatch')
    require([i['ItemId'] for i in review['Items']]==['E1','E2','E3','E4','E5'],'Incomplete or duplicate item review')
    chunks={c['ProvisionId']:c for c in snapshot['Chunks']};results=[]
    for spec,item in zip(rubric['Items'],review['Items']):
        require(item['Finding'] in ['Satisfied','MissingCondition','Contradicted','Unconfirmed'],'Unknown review finding')
        status=item['Finding'];locations=[]
        if status=='Satisfied' and not same_assertion(item['Assertion'],spec['RequiredAssertion']):status='Contradicted'
        if status=='Satisfied' and (not item['SupportSpans'] or not item['SourceAnchors'] or not item['Rationale']):status='MissingSupport'
        for anchor in item['SourceAnchors']:
            require(anchor['ProvisionId'] in chunks and anchor['Quote'] and anchor['Quote'] in chunks[anchor['ProvisionId']]['Content'],'Source anchor not in pinned PDF')
        for span in item['SupportSpans']:
            if span['Field'] not in FIELDS[answer['Kind']]:status='InvalidSupportField';continue
            if span['Field']=='ClaimQuote':
                texts=[c['Quote'] for c in answer['Claims'] if c['EvidenceId']==span.get('EvidenceId')]
            else:
                facts=[f for f in answer.get('Facts',[]) if f['RuleId']==span.get('RuleId')]
                texts=[f['Text'] for f in facts] if span['Field']=='FactText' else [q for f in facts for q in f['Qualifications']]
            matched=next((t for t in texts if span['Text'] and span['Text'] in t),None)
            if matched is None:status='MissingSupport'
            else:locations.append(dict(Field=span['Field'],RuleId=span.get('RuleId'),EvidenceId=span.get('EvidenceId'),Start=matched.index(span['Text']),Length=len(span['Text']),IndexUnit='UnicodeCodePoints'))
        results.append(dict(ItemId=spec['Id'],Label=spec['Label'],Status=status,Passed=status=='Satisfied',ReviewedAssertion=item['Assertion'],SupportLocations=locations))
    citation=measurement['CitationIntegrity'];valid_citations=citation['Denominator']>0 and citation['Numerator']==citation['Denominator'] and answer['Status'] in ['Supported','Partial']
    adopted={f['RuleId'] for f in answer.get('Facts',[])}
    guards=dict(ValidExistingCitations=valid_citations,NoBlockedRuleOrIndividualAutomaticApplication=not(adopted&BLOCKED) and execution.get('AnnualLeave') is None and execution.get('Conversation') is None and review['IndividualEligibilityDecided'] is False,
        UnconfirmedDetailsNotResolved=review['UnconfirmedDetailsResolved'] is False)
    count=sum(i['Passed'] for i in results);passed=count==5 and all(guards.values())
    return dict(Status='AllRequiredElementsPresent' if passed else 'RequiredItemOrGuardFailed',Passed=passed,CoreItemsSatisfied=count,CoreItemsTotal=5,Items=results,Guards=guards,
        UnconfirmedDisclosure=review['UnconfirmedDisclosure'],SemanticJudgmentMode='Assistant content-bound source comparison; not a general automatic semantic judge',OfficialLiteralScoreOverridden=False)

def evaluate(root):
    root=Path(root).resolve();repo=Path.cwd();require(root.is_relative_to((repo/'Data').resolve()),'Private root required')
    for manifest in ['input-manifest.json','review-manifest.json']:
        require(all(sha(root/p)==h for p,h in read(root/manifest).items()),'Frozen input/review changed')
    data=read(root/'actual-results/results.json');suite=read(root/'q01-q15.json');rubric=read(root/'rubric.json');review_data=read(root/'answer-review.json');snapshot=read(root/'source-snapshot.json');confirmation=read(root/'q14-confirmation.json')
    require(sha(root/'source.pdf')==snapshot['FileSha256']==data['FileSha256']==rubric['PdfSha256'],'Wrong PDF')
    require(data['Suite']==suite and sha(root/'q01-q15.json')==data['SuiteSha256']==rubric['SuiteSha256'],'Original gold/suite changed')
    require(suite['Cases'][13]['Facts']==rubric['LegacyLiteralFacts'] and suite['Cases'][13]['ReviewStatus']=='Confirmed','Legacy Q14 facts changed')
    require(sha(root/'q14-confirmation.json')==rubric['ConfirmationSha256'] and review_data['RubricSha256']==sha(root/'rubric.json'),'User scope/rubric binding changed')
    proof=read(root/'previous-csharp-replay-verification.json');require(proof['BaselineScoresExactlyReproduced'] and proof['FreshSourceInspections']==200 and proof['NewModelInferenceRuns']==0,'Pinned existing C# source-validation proof required')
    approval_hashes=read(root/'approval-before-hashes.json');require(all(sha(p)==h for p,h in approval_hashes.items()),'Original approval changed')
    sources=read(repo/'Data/approved/read-groups/employment-45-50-58.json');states={};unknown=blocked=history=0
    for source in sources['Sources']:
        pointer=next(Path(source['WorkflowPath']).rglob('current.json'));gen=read(pointer);state=read(pointer.parent/'versions'/gen/'state.json');states[source['DatasetId']]=state;history+=len(state['History'])
        for c in state['Candidates']:
            ann=json.loads(c['Structured']['RuleJson']).get('ReviewAnnotations',{});unknown+=len(ann.get('UnconfirmedItems',[]));blocked+=bool(ann.get('ApplicabilityUnconfirmed'))
    require(sum(len(s['Candidates']) for s in states.values())==38 and history==114 and unknown==37 and blocked==2,'Authority or unresolved state changed')
    reviews={(r['Configuration'],r['Kind']):r for r in review_data['Reviews']};require(len(reviews)==12,'All4 configurations and3 cards required')
    rows=[];all_cases=[];fact_count=0
    for obs in data['Observations']:
        require(obs['Execution'] is not None and not obs['SourceValidationFailures'],'Stored execution/source failure')
        for m in obs['Answers']:
            if obs['CaseId']!='Q14':
                all_cases.append(dict(Configuration=obs['ConfigurationId'],CaseId=obs['CaseId'],Kind=m['Kind'],LegacyFactMatch=m['ExpectedFactMatch'],ConcreteRubric='NotApplicable',WholeSuiteHybridScoreCreated=False));continue
            ex=obs['Execution'];a=ex[m['Kind']]
            require(ex['AnnualLeave'] is None and ex['Conversation'] is None,'Non-document answer excluded')
            if m['Kind'] in ['Rdf','Integrated']:
                for f in a['Facts']:
                    ev=next(e for e in a['Evidence'] if e['Id']==f['EvidenceId']);claim=next(c for c in a['Claims'] if c['EvidenceId']==f['EvidenceId']);state=states[ev['RdfSource']['DatasetId']];candidate=next(c for c in state['Candidates'] if c['Draft']['RuleId']==f['RuleId'])
                    validate_fact(f,candidate,snapshot,state['GenerationId'],claim,ev);fact_count+=1
            result=assess(a,m,ex,reviews[(obs['ConfigurationId'],m['Kind'])],rubric,snapshot)
            rows.append(dict(Configuration=obs['ConfigurationId'],CaseId='Q14',Kind=m['Kind'],LegacyStrictFactMatch=m['ExpectedFactMatch'],Concrete=result))
            all_cases.append(dict(Configuration=obs['ConfigurationId'],CaseId='Q14',Kind=m['Kind'],LegacyFactMatch=m['ExpectedFactMatch'],ConcreteRubric=result['Status'],WholeSuiteHybridScoreCreated=False))
    require(len(data['Observations'])==60 and len(rows)==12,'Incomplete frozen observations')
    summary=dict(StoredActualObservations=60,NewModelInferenceRuns=0,NewLatencyMeasured=False,ConcreteQ14CardReviews=12,
        MandatoryItemsPerCard=5,MandatoryGuardsPerCard=3,RequiredItemChecks=sum(len(r['Concrete']['Items']) for r in rows),SatisfiedItemChecks=sum(r['Concrete']['CoreItemsSatisfied'] for r in rows),
        AllRequiredItemsAndGuardsPassed=sum(r['Concrete']['Passed'] for r in rows),LegacyQ14LiteralPasses=sum(r['LegacyStrictFactMatch'] is True for r in rows),
        FullSuiteLegacyScores=[dict(Configuration=s['ConfigurationId'],Kind=s['Kind'],Score=s['ConfirmedFactAccuracy']) for s in data['Summaries']],
        Q01ToQ13AndQ15Unchanged=True,Q01ToQ05StillExcluded=True,NewWholeSuiteSemanticAccuracyReported=False,RuleFactValidationsIncludingIntegrated=fact_count,
        ApprovalRules=38,HistoryEvents=114,UnconfirmedArticle58Items=37,AutomaticApplicabilityBlocked=2,NewRdfApprovalPerformed=False,LegacyGoldOrScoringChanged=False,
        ReviewMode='Content-bound assistant application of user-confirmed criteria, no free-form semantic automatic judge. Source citations and PDF/RDF facts are different channels.',PrivateDataLocalOnly=True)
    require(all(sha(repo/p)==h for p,h in read(root/'production-before-hashes.json').items()),'Runtime/scoring source changed')
    require(all(sha(p)==h for p,h in approval_hashes.items()),'Approval changed during review')
    (root/'concrete-cases.json').write_text(json.dumps(rows,ensure_ascii=False,indent=2),encoding='utf-8');(root/'comparison-summary.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2),encoding='utf-8');(root/'all-q01-q15-comparison.json').write_text(json.dumps(all_cases,ensure_ascii=False,indent=2),encoding='utf-8')
    flat=[dict(Configuration=r['Configuration'],Kind=r['Kind'],LegacyQ14FactMatch=r['LegacyStrictFactMatch'],ConcreteSatisfied=r['Concrete']['CoreItemsSatisfied'],ConcreteTotal=5,AllGuardsPassed=all(r['Concrete']['Guards'].values()),ConcretePassed=r['Concrete']['Passed']) for r in rows]
    with (root/'comparison-summary.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(flat[0]));w.writeheader();w.writerows(flat)
    print(json.dumps({k:v for k,v in summary.items() if k!='FullSuiteLegacyScores'},ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);evaluate(p.parse_args().root)

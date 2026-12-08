"""Local assistant source re-review. No runtime, original gold, or citation scorer mutation."""
import argparse,csv,hashlib,json
from collections import Counter
from pathlib import Path
from evaluate_rdf_fact_elements import review_answer,classify,summary_text
from audit_rdf_literal_causes import normalize,literal_present
from audit_rdf_fact_separation import read,require,validate_fact


def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest()
def assess(case,facts,review,snapshot):
    require(review['OriginalGoldGroups']==case['Facts'],'Original gold groups changed')
    require([g['GoldFactIndex'] for g in review['Groups']]==list(range(len(case['Facts']))),'Required group omitted')
    detail=review_answer(facts,review,snapshot)
    return classify(case,detail,True),detail

def evaluate(root):
    root=Path(root).resolve();repo=Path.cwd();require(root.is_relative_to((repo/'Data').resolve()),'Private Data root required')
    pins=read(root/'input-manifest.json');require(all(sha(root/p)==h for p,h in pins.items()),'Frozen input changed')
    review_pin=read(root/'review-manifest.json');require(all(sha(root/p)==h for p,h in review_pin.items()),'Reviewed ledger or page image changed')
    data=read(root/'actual-results/results.json');suite=read(root/'q01-q15.json');snapshot=read(root/'source-snapshot.json');ledger=read(root/'element-review.json')
    require(len(data['Observations'])==60 and read(root/'actual-results/completed.json')['Observations']==60,'Incomplete actual source run')
    require(data['Suite']==suite and sha(root/'q01-q15.json')==data['SuiteSha256'],'Original suite/gold changed')
    require(sha(root/'source.pdf')==data['FileSha256']==snapshot['FileSha256']==ledger['PdfSha256'],'PDF changed')
    require(snapshot['SnapshotId']==data['SnapshotId'] and sha(root/'source-snapshot.json')==ledger['SnapshotSha256'],'Snapshot changed')
    require(ledger['SuiteSha256']==data['SuiteSha256'] and ledger['ReviewerKind']=='AssistantSourceComparison' and not ledger['HumanGoldChanged'] and not ledger['HumanApprovedSemanticGold'],'Review cannot promote human gold')
    manifest=read(repo/'Data/approved/read-groups/employment-45-50-58.json');authorities={s['DatasetId']:s for s in data['ApprovedSources']};states={};approval_hashes={};unknown=blocked=history=0
    for source in manifest['Sources']:
        pointer=next(Path(source['WorkflowPath']).rglob('current.json'));gen=read(pointer);state=read(pointer.parent/'versions'/gen/'state.json');a=authorities[source['DatasetId']]
        require(a['GenerationId']==gen and a['ApprovedRules']==len(state['Candidates']),'Original authority changed')
        require(all(c['Status']=='Approved' and not c['NeedsSourceRefresh'] for c in state['Candidates']),'Unapproved source')
        for f in Path(source['WorkflowPath']).rglob('*'):
            if f.is_file() and f.name not in ['.workflow.lock','.import.lock']:approval_hashes[str(f)]=sha(f)
        history+=len(state['History']);states[source['DatasetId']]=state
        for c in state['Candidates']:
            annotations=json.loads(c['Structured']['RuleJson']).get('ReviewAnnotations',{})
            unknown+=len(annotations.get('UnconfirmedItems',[]));blocked+=bool(annotations.get('ApplicabilityUnconfirmed'))
    require(len(authorities)==3 and sum(a['ApprovedRules'] for a in authorities.values())==38 and history==114 and unknown==37 and blocked==2,'Approval/unknown state changed')
    cases={c['Id']:c for c in suite['Cases']};reviews={c['CaseId']:c for c in ledger['Cases']};require(set(cases)==set(reviews),'All15 questions must be reviewed')
    oldrows=read(root/'previous-element-review-cases.json');previous={(r['Configuration'],r['CaseId']):r for r in oldrows if r['Phase']=='after'};rows=[];fact_count=quotes=contexts=0
    for obs in data['Observations']:
        case=cases[obs['CaseId']];ex=obs['Execution'];require(ex is not None,'Actual execution unavailable');answer=ex['Rdf'];facts=answer['Facts']
        require(ex['Integrated']['Facts']==facts and not ex['Pdf']['Facts'],'RDF fact isolation failed')
        require(len(facts)==len(answer['Claims']),'Missing fact projection')
        for fact in facts:
            ev=next(e for e in answer['Evidence'] if e['Id']==fact['EvidenceId']);claim=next(c for c in answer['Claims'] if c['EvidenceId']==fact['EvidenceId']);state=states[ev['RdfSource']['DatasetId']];candidate=next(c for c in state['Candidates'] if c['Draft']['RuleId']==fact['RuleId'])
            validate_fact(fact,candidate,snapshot,state['GenerationId'],claim,ev)
            require(fact['RuleId'] not in ['a58-p3-split','a58-p4-business-exception'],'Blocked applicability adopted')
            fact_count+=1;quotes+=len(fact['OriginalQuotes']);contexts+=bool(fact.get('SubjectContext'))
        category,detail=assess(case,facts,reviews[case['Id']],snapshot)
        literal=[any(literal_present(normalize(summary_text(facts)),a) for a in g['Alternatives']) for g in case['Facts']]
        if case['Id']=='Q09':cause='PreviouslyImplicitSubjectNowExplicitInText'
        elif category=='AccuracyExcluded':cause='PdfSourceComparedButOriginalAccuracyExcluded'
        elif category=='UnconfirmedGold':cause='SourceComparedButHumanGoldPending'
        elif category=='SourceReviewedElementsPresent':cause='ExpressionDifference' if not all(literal) else 'RequiredPhrasesPresent'
        else:cause=category
        prev=previous[(obs['ConfigurationId'],case['Id'])]
        rows.append(dict(Configuration=obs['ConfigurationId'],CaseId=case['Id'],Question=case['Question'],PreviousCategory=prev['Category'],PreviousUnreviewedText=prev.get('SourceReview',{}).get('UnreviewedText',False),Category=category,Cause=cause,
            OriginalAccuracyEligible=case['AccuracyEligible'],OriginalReviewStatus=case['ReviewStatus'],OriginalStrictRdfFactMatch=next(a['ExpectedFactMatch'] for a in obs['Answers'] if a['Kind']=='Rdf'),
            SummaryLiteralGroupMatches=literal,SourceReview=detail,ActualMissingConditionOrException=detail['Category']=='ActualConditionOrExceptionGap',
            RdfAndIntegratedFactReviewShared=True,NewHumanGoldConfirmed=False))
    summaries=[]
    for config in [c['Id'] for c in data['Configurations']]:
        rs=[r for r in rows if r['Configuration']==config]
        summaries.append(dict(Configuration=config,Categories=dict(Counter(r['Category'] for r in rs)),Causes=dict(Counter(r['Cause'] for r in rs)),
            ActualConditionExceptionGapCases=sum(r['ActualMissingConditionOrException'] for r in rs),NeedsNewSourceReview=sum(r['Category']=='NeedsNewSourceReview' for r in rs),
            OriginalRdfScore=next(s['ConfirmedFactAccuracy'] for s in data['Summaries'] if s['ConfigurationId']==config and s['Kind']=='Rdf'),HumanSemanticAccuracyReported=False))
    require(all(sha(repo/p)==h for p,h in read(root/'production-before-hashes.json').items()),'Production/scoring source changed')
    require(all(sha(p)==h for p,h in approval_hashes.items()),'Approval files changed during review')
    result=dict(ActualStoredObservationsReviewed=60,NewModelInferenceRuns=0,ProductionCodeChanged=False,OriginalGoldAndCitationScoringChanged=False,
        ReviewedQuestions=15,ReviewedEligibleQuestions=9,ExcludedQuestions=['Q01','Q02','Q03','Q04','Q05'],PendingHumanGold=['Q14'],
        SourceVerifiedFacts=fact_count,OriginalQuoteExcerpts=quotes,VerifiedSubjectContexts=contexts,
        ReviewedRequiredGroups=sum(len(r['SourceReview']['Groups']) for r in rows),ReviewedConditionExceptionGuards=sum(len(r['SourceReview']['Guards']) for r in rows),
        ActualConditionExceptionGapCases=sum(r['ActualMissingConditionOrException'] for r in rows),NeedsNewSourceReview=sum(r['Category']=='NeedsNewSourceReview' for r in rows),
        ApprovalRules=38,HistoryEvents=history,UnconfirmedArticle58Items=unknown,AutomaticApplicabilityBlocked=blocked,ApprovalFilesUnchanged=len(approval_hashes),
        ReviewerKind='AssistantSourceComparison',HumanGoldChanged=False,HumanApprovedSemanticGold=False,SemanticAccuracyReported=False,PrivateDataLocalOnly=True,Summaries=summaries,
        ReviewScope='Question-required elements plus explicit existing guards, not every provision or a general semantic reasoner. Source equivalence is an assistant review requiring human confirmation; excluded and pending cases stay out of official accuracy.')
    (root/'rereview-cases.json').write_text(json.dumps(rows,ensure_ascii=False,indent=2),encoding='utf-8');(root/'rereview-summary.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    flat=[{k:r[k] for k in ['Configuration','CaseId','PreviousCategory','Category','Cause','OriginalAccuracyEligible','OriginalReviewStatus','OriginalStrictRdfFactMatch','ActualMissingConditionOrException']} for r in rows]
    with (root/'rereview-cases.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(flat[0]));w.writeheader();w.writerows(flat)
    (root/'approval-preservation.json').write_text(json.dumps(approval_hashes,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);evaluate(p.parse_args().root)

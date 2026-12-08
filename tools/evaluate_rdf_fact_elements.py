"""Separate source-reviewed factual elements from unchanged quote scoring.
This verifies a content-bound assistant review ledger, not a general semantic judge.
Only Text/Qualifications can support a factual element. OriginalQuotes, Conditions,
UnconfirmedItems, titles, messages and warning strings cannot rescue an omitted fact.
"""
import argparse,csv,hashlib,json
from collections import Counter
from pathlib import Path
from audit_rdf_literal_causes import normalize,literal_present
from audit_rdf_fact_separation import validate_fact


def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest()
def require(ok,message):
    if not ok:raise ValueError(message)
def summary_signature(facts):
    rows=sorted([{'RuleId':f['RuleId'],'Text':f['Text'],'Qualifications':f['Qualifications']} for f in facts],key=lambda x:x['RuleId'])
    return hashlib.sha256(json.dumps(rows,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode('utf-8')).hexdigest()
def summary_text(facts):return ' '.join(' '.join([f['Text'],*f['Qualifications']]) for f in facts)

def review_answer(facts,review,snapshot):
    if summary_signature(facts)!=review['SummarySignature']:
        return {'Category':'NeedsNewSourceReview','Groups':[],'Guards':[],'UnreviewedText':True}
    by_rule={f['RuleId']:f for f in facts};chunks={c['ProvisionId']:c for c in snapshot['Chunks']}
    require(len(by_rule)==len(facts),'Duplicate Rule in fact summary')
    def evaluate(element):
        require(element['Finding'] in ['PresentEquivalent','MissingCondition','MissingException','Contradicted','Unresolved'],'Unknown review finding')
        require(bool(element['Rationale']),'Review rationale required')
        for anchor in element['SourceAnchors']:
            require(anchor['ProvisionId'] in chunks and anchor['Quote'] and anchor['Quote'] in chunks[anchor['ProvisionId']]['Content'],'Source anchor not in pinned original snapshot')
        require(bool(element['SourceAnchors']),'Independent source anchor required')
        spans=element['SummarySpans'];locations=[]
        if element['Finding']=='PresentEquivalent':require(bool(spans),'Original quote cannot substitute for a missing factual summary span')
        for span in spans:
            require(span['Field'] in ['Text','Qualifications'],'Only factual narrative fields can support an element')
            require(span['RuleId'] in by_rule and bool(span['Text']),'Unknown fact span')
            f=by_rule[span['RuleId']];texts=[f['Text']] if span['Field']=='Text' else f['Qualifications']
            require(any(span['Text'] in text for text in texts),'Reviewed factual span is absent')
            locations.append(span['Field'])
        return {**element,'LocatedIn':sorted(set(locations)),'AssistantSourceReviewOnly':True}
    groups=[evaluate(e) for e in review['Groups']];guards=[evaluate(e) for e in review['Guards']]
    findings=[g['Finding'] for g in groups+guards]
    category='SourceReviewedElementsPresent' if all(x=='PresentEquivalent' for x in findings) else 'ActualConditionOrExceptionGap' if any(x.startswith('Missing') for x in findings) else 'ContradictedOrUnresolved'
    return {'Category':category,'Groups':groups,'Guards':guards,'UnreviewedText':False}


def classify(case,detail,within):
    if case['ReviewStatus']=='PendingHumanReview':return 'UnconfirmedGold'
    if not case['AccuracyEligible']:return 'AccuracyExcluded'
    if not within:return 'OutsideApprovedDatasetCoverage'
    return detail['Category']


def evaluate(root):
    repo=Path.cwd();root=Path(root).resolve();require(root.is_relative_to((repo/'Data').resolve()),'Private local Data root required')
    manifest=read(root/'input-manifest.json')
    require(all(sha(root/n)==h for n,h in manifest.items()),'Frozen evaluation input changed')
    data=read(root/'results.json');suite=read(root/'q01-q15.json');snapshot=read(root/'source-snapshot.json');ledger=read(root/'element-review.json')
    require(data['Suite']==suite and sha(root/'q01-q15.json')==data['SuiteSha256'],'Original gold changed')
    require(snapshot['FileSha256']==data['FileSha256']==ledger['PdfSha256'] and snapshot['SnapshotId']==data['SnapshotId'],'Wrong PDF/snapshot')
    pdf=repo/'Data/verification/article58-approval/20261114/reviewed-inputs/source.pdf'
    require(sha(pdf)==data['FileSha256'],'Original local PDF hash changed')
    require(ledger['SuiteSha256']==data['SuiteSha256'] and ledger['SnapshotSha256']==sha(root/'source-snapshot.json'),'Review source/gold binding changed')
    require(ledger['ReviewerKind']=='AssistantSourceComparison' and not ledger['HumanGoldChanged'] and not ledger['HumanApprovedSemanticGold'],'Review must not become human-approved gold')
    pointer=next((repo/'Data/approved/article58-v3-20261114/Data/RDF/Workflow').rglob('current.json'));generation=read(pointer)
    require(generation==data['ApprovalGeneration'],'Approval generation changed')
    state=read(pointer.parent/'versions'/generation/'state.json');candidates={c['Draft']['RuleId']:c for c in state['Candidates']}
    require(len(candidates)==15 and len(state['History'])==45,'Approval/history changed')
    reviewed={c['CaseId']:c for c in ledger['Cases']};cases={c['Id']:c for c in suite['Cases']};rows=[]
    require(len(data['Observations'])==60,'Incomplete actual matrix')
    for obs in data['Observations']:
        c=cases[obs['CaseId']];ex=obs['Execution'];require(ex is not None,'Actual execution unavailable')
        answer=ex['Rdf'];facts=answer.get('Facts',[]);official=next(x for x in obs['Answers'] if x['Kind']=='Rdf')
        for fact in facts:
            claim=next(x for x in answer['Claims'] if x['EvidenceId']==fact['EvidenceId']);evidence=next(x for x in answer['Evidence'] if x['Id']==fact['EvidenceId'])
            validate_fact(fact,candidates[fact['RuleId']],snapshot,generation,claim,evidence)
        require(len(facts)==len(answer['Claims']),'Fact projection incomplete')
        require(not any(f['RuleId'] in ['a58-p3-split','a58-p4-business-exception'] for f in facts),'Scope-blocked rule adopted')
        eligible=c['AccuracyEligible'] and c['ReviewStatus']=='Confirmed';within=58 in c['RelevantArticles']
        literal=[any(literal_present(normalize(summary_text(facts)),a) for a in group['Alternatives']) for group in c['Facts']]
        detail={'Category':'NoSummaryToReview','Groups':[],'Guards':[]}
        if within and facts:
            require(c['Id'] in reviewed,'Missing source review for factual answer')
            review=reviewed[c['Id']]
            require(review['OriginalGoldGroups']==c['Facts'] and [g['GoldFactIndex'] for g in review['Groups']]==list(range(len(c['Facts']))),'Reviewed elements must cover every unchanged gold group')
            detail=review_answer(facts,review,snapshot)
        category=classify(c,detail,within)
        cause='ExpressionDifference' if category=='SourceReviewedElementsPresent' and not all(literal) else category
        rows.append({'Configuration':obs['ConfigurationId'],'CaseId':c['Id'],'Question':c['Question'],'AccuracyEligibleUnchanged':eligible,
            'ExpectedReviewStatusUnchanged':c['ReviewStatus'],'OriginalStrictQuoteFactMatch':official['ExpectedFactMatch'],
            'OriginalCitationIntegrity':official['CitationIntegrity'],'SummaryLiteralGroupMatches':literal,
            'SummaryLiteralAllRequiredGroups':all(literal) if eligible and facts else False if eligible else None,
            'Category':category,'CauseClassification':cause,'SourceReview':detail,'UnconfirmedItems':[x for f in facts for x in f['UnconfirmedItems']],
            'GoldGroupsWithExplicitSupportInQualifications':[g['GoldFactIndex'] for g in detail['Groups'] if 'Qualifications' in g['LocatedIn']],
            'NoRawQuoteOrConditionLabelUsedForFactSupport':True,'IsIndependentHumanSemanticAccuracy':False})
    summaries=[]
    for config in [x['Id'] for x in data['Configurations']]:
        selected=[r for r in rows if r['Configuration']==config];covered=[r for r in selected if r['AccuracyEligibleUnchanged'] and r['Category']=='SourceReviewedElementsPresent']
        summaries.append({'Configuration':config,'Categories':dict(Counter(r['Category'] for r in selected)),
            'OriginalOfficialRdfScore':next(x['ConfirmedFactAccuracy'] for x in data['Summaries'] if x['ConfigurationId']==config and x['Kind']=='Rdf'),
            'SummaryLiteralOnly':{'Numerator':sum(r['SummaryLiteralAllRequiredGroups'] is True for r in selected),'Denominator':sum(r['AccuracyEligibleUnchanged'] for r in selected)},
            'ProvisionalReviewedGoldElementsPresent':sum(g['Finding']=='PresentEquivalent' for r in covered for g in r['SourceReview']['Groups']),
            'ProvisionalReviewedGoldElementsTotal':sum(len(r['SourceReview']['Groups']) for r in covered),
            'SourceConditionGuardsPresent':sum(g['Finding']=='PresentEquivalent' for r in covered for g in r['SourceReview']['Guards']),
            'SemanticReviewRequiresHumanConfirmation':True,'IsNewOfficialAccuracy':False})
    result={'ActualObservationsReevaluated':60,'NewModelInferenceRuns':0,'RuntimeSourceChanged':False,
        'ExistingQuoteScoringAndValidationUnchanged':True,'SummaryReviewUsesOnlyTextAndQualifications':True,
        'ReviewerKind':ledger['ReviewerKind'],'HumanApprovedSemanticGold':False,'Summaries':summaries,
        'Caution':'Content-bound assistant source-review ledger, not an independent human semantic benchmark or a general automatic entailment judge. Changed factual narrative requires new review. Q01-Q05 excluded, Q14 pending. Coverage gaps stay in original denominator.'}
    (root/'element-evaluation-cases.json').write_text(json.dumps(rows,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'element-evaluation-summary.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    flat=[{k:r[k] for k in ['Configuration','CaseId','AccuracyEligibleUnchanged','ExpectedReviewStatusUnchanged','OriginalStrictQuoteFactMatch','SummaryLiteralAllRequiredGroups','Category']} for r in rows]
    with (root/'element-evaluation-cases.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(flat[0]));w.writeheader();w.writerows(flat)
    print(json.dumps(result,ensure_ascii=False));return result


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);evaluate(p.parse_args().root)

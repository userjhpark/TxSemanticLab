"""Compare actual archived selections replayed through current C# projection.
No new model inference, end-to-end latency estimate, official score, or human gold.
"""
import argparse,copy,hashlib,json
from pathlib import Path
from audit_rdf_fact_separation import validate_fact,require,read
from evaluate_rdf_fact_elements import summary_signature,review_answer,classify


def compare(root):
    root=Path(root).resolve();repo=Path.cwd();require(root.is_relative_to((repo/'Data').resolve()),'Private Data root required')
    baseline=read(root/'baseline.json');replay=read(root/'projection-replay.json');ledger=read(root/'before-element-review.json')
    snapshot=read(repo/'Data/verification/article58-approval/20261114/reviewed-inputs/source-snapshot.json')
    require(replay['PdfSha256']==baseline['FileSha256']==snapshot['FileSha256'] and replay['SnapshotId']==baseline['SnapshotId']==snapshot['SnapshotId'],'Different source')
    require(replay['ExistingScoringRecomputedByDotnetAndUnchanged'] and replay['NewModelInferenceRuns']==0,'Must be score-verified projection replay')
    require(hashlib.sha256((root/'q01-q15.json').read_bytes()).hexdigest()==baseline['SuiteSha256'],'Question/gold changed')
    pointer=next((repo/'Data/approved/article58-v3-20261114/Data/RDF/Workflow').rglob('current.json'));generation=read(pointer)
    require(generation==baseline['ApprovalGeneration']==replay['ApprovalGeneration'],'Approval changed')
    state=read(pointer.parent/'versions'/generation/'state.json');candidates={c['Draft']['RuleId']:c for c in state['Candidates']}
    oldrows={(o['ConfigurationId'],o['CaseId']):o for o in baseline['Observations']}
    newrows={(o['ConfigurationId'],o['CaseId']):o for o in replay['Observations']}
    require(len(oldrows)==len(newrows)==60 and oldrows.keys()==newrows.keys(),'Incomplete same matrix')
    cases={c['Id']:c for c in baseline['Suite']['Cases']};newledger=copy.deepcopy(ledger)
    # Re-check the repositioned approved clauses against the original source review.
    # A new, explicitly recorded assistant review is needed because content signatures changed.
    for review in newledger['Cases']:
        row=newrows[('Qwen3-Cpu-SQLite',review['CaseId'])];facts=row['After']['Facts'];by_rule={f['RuleId']:f for f in facts}
        for element in review['Groups']+review['Guards']:
            for span in element['SummarySpans']:
                fact=by_rule[span['RuleId']];needle=span['Text'];found=False
                for text in [needle,needle.rstrip('.')]:
                    if text in fact['Text']:span.update(Field='Text',Text=text);found=True;break
                    if any(text in q for q in fact['Qualifications']):span.update(Field='Qualifications',Text=text);found=True;break
                require(found,'Reviewed element lost; cannot move its annotation')
            element['ReviewStatus']='AssistantRecheckedAfterLeadProjectionNotHumanGold'
        review['SummarySignature']=summary_signature(facts)
    newledger['Method']='Rechecked approved clauses and unchanged PDF anchors after punctuation-only promotion into lead; no new words, no new human gold.'
    (root/'after-element-review.json').write_text(json.dumps(newledger,ensure_ascii=False,indent=2),encoding='utf-8')
    before_reviews={c['CaseId']:c for c in ledger['Cases']};after_reviews={c['CaseId']:c for c in newledger['Cases']}
    details=[];changed_facts=0;changed_observations=0;verified_quotes=0;targets=[]
    for key,row in newrows.items():
        old=oldrows[key];c=cases[key[1]];a=row['After'];b=row['Before']
        for field in ['Kind','Status','Message','Claims','Evidence','Warnings']:
            require(a[field]==b[field]==old['Execution']['Rdf'][field],'Non-projection answer content changed: '+field)
        require(row['Measurements']==old['Answers'],'Official dotnet scoring changed')
        for field in ['Kind','Status','Message','Claims','Evidence','Warnings']:
            require(row['IntegratedAfter'][field]==old['Execution']['Integrated'][field],'Integrated citation/status changed')
        require(row['IntegratedAfter']['Facts']==a['Facts'],'Fact projection not propagated')
        has_change=False
        for fact in a['Facts']:
            previous=next(f for f in b['Facts'] if f['RuleId']==fact['RuleId'])
            native=next(f for f in old['Execution']['Rdf']['Facts'] if f['RuleId']==fact['RuleId'])
            require({k:v for k,v in previous.items() if k!='ProjectionVersion'}==native,'Replay baseline differs from actual recorded fact')
            for f in [previous,fact]:
                claim=next(x for x in a['Claims'] if x['EvidenceId']==f['EvidenceId']);evidence=next(x for x in a['Evidence'] if x['Id']==f['EvidenceId'])
                validate_fact(f,candidates[f['RuleId']],snapshot,generation,claim,evidence)
            for field in ['OriginalQuotes','Conditions','UnconfirmedItems','RuleId','EvidenceId','ApprovalGeneration']:
                require(previous[field]==fact[field],'Preserved source/condition changed')
            verified_quotes+=len(fact['OriginalQuotes'])
            if previous['Text']!=fact['Text']:changed_facts+=1;has_change=True
        changed_observations+=has_change
        old_detail={'Category':'NoSummaryToReview','Groups':[],'Guards':[]};new_detail=old_detail
        if a['Facts']:
            old_detail=review_answer(b['Facts'],before_reviews[c['Id']],snapshot)
            new_detail=review_answer(a['Facts'],after_reviews[c['Id']],snapshot)
            require(old_detail['Category']==new_detail['Category']=='SourceReviewedElementsPresent','Element/condition lost or unreviewed')
        for id,phrase in [('Q11','또는 관계'),('Q12','자동 금지로 바꾸지 않는다')]:
            if c['Id']==id:
                targets.append({'Configuration':key[0],'CaseId':id,'BeforeExplicitInLead':any(phrase in f['Text'] for f in b['Facts']),
                    'AfterExplicitInLead':any(phrase in f['Text'] for f in a['Facts'])})
        details.append({'Configuration':key[0],'CaseId':c['Id'],'BeforeCategory':classify(c,old_detail,58 in c['RelevantArticles']),
            'AfterCategory':classify(c,new_detail,58 in c['RelevantArticles']),'BeforeReview':old_detail,'AfterReview':new_detail,
            'LeadChanged':has_change,'OfficialScoresAndCitationsUnchanged':True})
    require(len(targets)==8 and not any(t['BeforeExplicitInLead'] for t in targets) and all(t['AfterExplicitInLead'] for t in targets),'Target lead did not improve')
    require(changed_facts==16 and changed_observations==8 and verified_quotes==44,'Unexpected projection/source change')
    result={'ComparisonMethod':'Actual60 archived model selections replayed through current C# builder; no new inference/end-to-end timing',
        'SamePdfSha256':replay['PdfSha256'],'SameSuiteSha256':baseline['SuiteSha256'],'SameSnapshotId':replay['SnapshotId'],'SameApprovedGeneration':generation,
        'Observations':60,'TargetObservations':8,'ExplicitCriticalLeadBefore':0,'ExplicitCriticalLeadAfter':8,
        'ChangedFactLeads':changed_facts,'ChangedRdfAnswerPresentations':changed_observations,'OtherObservationsUnchanged':52,
        'OriginalPdfAndRdfAndIntegratedClaimsUnchanged':True,'OfficialMeasurementsRecomputedByDotnetAndUnchanged':True,
        'RdfOfficialQuoteScoresByConfiguration':[{ 'Configuration':s['ConfigurationId'],'Score':s['ConfirmedFactAccuracy']} for s in baseline['Summaries'] if s['Kind']=='Rdf'],
        'OriginalQuoteExcerptsVerified':verified_quotes,'NewCitationOrSourceErrors':0,'AllApprovedClausesAndConditionsPreserved':True,
        'UnconfirmedItemsPreserved':True,'SourceReviewedElementCoverageUnchanged':True,'IndependentHumanSemanticGold':False,
        'NewModelInferenceRuns':0,'NewEndToEndLatencyMeasurements':0,'TargetLeadCases':targets}
    (root/'comparison.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'element-comparison-cases.json').write_text(json.dumps(details,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

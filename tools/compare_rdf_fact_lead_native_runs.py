"""Fresh native inference comparison with frozen element-review ledgers."""
import argparse,json,statistics
from pathlib import Path
import compare_rdf_fact_separation_runs as base
from audit_rdf_fact_separation import read,require
from evaluate_rdf_fact_elements import review_answer,classify


def critical_lead_visible(case_id,facts):
    if case_id=='Q11':
        required={'a58-p1-child-age','a58-p1-child-grade'}
        selected=[f for f in facts if f['RuleId'] in required]
        return {f['RuleId'] for f in selected}==required and all('또는 관계' in f['Text'] for f in selected)
    if case_id=='Q12':
        selected=[f for f in facts if f['RuleId']=='a58-p1-tenure-exception']
        return len(selected)==1 and '자동 금지로 바꾸지 않는다' in selected[0]['Text']
    return False


def compare(root):
    root=Path(root).resolve();require(root.is_relative_to(Path('Data').resolve()),'Private Data root required')
    base.compare(root) # Exact suite/PDF/snapshot/index/model IDs+revision+config, current approval, source audit.
    before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json')
    require(read(root/'evaluation-after/completed.json')['Observations']==60,'Fresh native evaluation incomplete')
    snapshot=read(Path('Data/verification/article58-approval/20261114/reviewed-inputs/source-snapshot.json'))
    cases={c['Id']:c for c in before['Suite']['Cases']};details=[];targets=[];summary=[]
    ledgers={phase:read(root/(phase+'-element-review.json')) for phase in ['before','after']}
    for phase,ledger in ledgers.items():
        require(not ledger['HumanGoldChanged'] and not ledger['HumanApprovedSemanticGold'],'Review cannot replace human gold')
        require(ledger['SuiteSha256']==before['SuiteSha256'] and ledger['PdfSha256']==before['FileSha256'],'Review scope changed')
        records={c['CaseId']:c for c in ledger['Cases']};data=before if phase=='before' else after
        for obs in data['Observations']:
            c=cases[obs['CaseId']];ex=obs['Execution'];facts=ex['Rdf'].get('Facts',[]) if ex else []
            result={'Category':'AnswerOrCitationUnavailable','Groups':[],'Guards':[]}
            if facts:
                require(c['Id'] in records,'Unreviewed factual scope')
                require(records[c['Id']]['OriginalGoldGroups']==c['Facts'],'Gold elements changed')
                result=review_answer(facts,records[c['Id']],snapshot)
            category=classify(c,result,58 in c['RelevantArticles'])
            details.append({'Phase':phase,'Configuration':obs['ConfigurationId'],'CaseId':c['Id'],'Category':category,'SourceReview':result,
                'OriginalAccuracyEligible':c['AccuracyEligible'],'OriginalReviewStatus':c['ReviewStatus'],
                'IndependentHumanSemanticGold':False})
            if c['Id'] in ['Q11','Q12']:
                targets.append({'Phase':phase,'Configuration':obs['ConfigurationId'],'CaseId':c['Id'],
                    'CriticalExplanationExplicitInLead':critical_lead_visible(c['Id'],facts),
                    'WholeQuerySeconds':obs['EndToEndMilliseconds']/1000,
                    'RdfStatus':ex['Rdf']['Status'] if ex else 'ExecutionError','ActualFactLeads':[f['Text'] for f in facts],
                    'ElementReviewCategory':category,'ExecutionError':obs['ErrorCode']})
        for config in [c['Id'] for c in data['Configurations']]:
            rows=[r for r in details if r['Phase']==phase and r['Configuration']==config]
            confirmed=[r for r in rows if r['OriginalAccuracyEligible'] and r['OriginalReviewStatus']=='Confirmed' and r['Category']=='SourceReviewedElementsPresent']
            summary.append({'Phase':phase,'Configuration':config,'SourceReviewCategories':{k:sum(r['Category']==k for r in rows) for k in sorted({r['Category'] for r in rows})},
                'SourceReviewedGoldElementsPresent':sum(g['Finding']=='PresentEquivalent' for r in confirmed for g in r['SourceReview']['Groups']),
                'SourceConditionGuardsPresent':sum(g['Finding']=='PresentEquivalent' for r in confirmed for g in r['SourceReview']['Guards']),
                'NotOfficialSemanticAccuracy':True,'HumanConfirmationStillRequired':True})
    target_comparisons=[]
    for old in [t for t in targets if t['Phase']=='before']:
        new=next(t for t in targets if t['Phase']=='after' and t['Configuration']==old['Configuration'] and t['CaseId']==old['CaseId'])
        target_comparisons.append({'Configuration':old['Configuration'],'CaseId':old['CaseId'],
            'BeforeExplicitInLead':old['CriticalExplanationExplicitInLead'],'AfterExplicitInLead':new['CriticalExplanationExplicitInLead'],
            'BeforeWholeQuerySeconds':old['WholeQuerySeconds'],'AfterWholeQuerySeconds':new['WholeQuerySeconds'],
            'BeforeElementCategory':old['ElementReviewCategory'],'AfterElementCategory':new['ElementReviewCategory']})
    path=root/'comparison.json';result=read(path)
    result['ComparisonKind']='Fresh native Qwen/Phi same-PDF15 evaluation after reviewed critical-lead projection'
    result['FreshNativeObservations']=60;result['ProjectionReplayCountedAsFreshInference']=False
    result['TargetLeadComparison']=target_comparisons;result['ElementReviewComparison']=summary
    result['BeforeTargetLeadsExplicit']=sum(t['CriticalExplanationExplicitInLead'] for t in targets if t['Phase']=='before')
    result['AfterTargetLeadsExplicit']=sum(t['CriticalExplanationExplicitInLead'] for t in targets if t['Phase']=='after')
    result['TargetLeadObservationCountPerPhase']=8
    result['Caution']='Fresh actual60 versus previous actual60; same inputs and frozen assistant source review, not new human gold. Original quote score unchanged in method. Single repeats at different times; do not claim causal latency improvement. Q14 pending/Q01-Q05 excluded/37 unresolved/two automatic-applicability blocks remain.'
    path.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'first-lead-cases.json').write_text(json.dumps(targets,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'element-review-cases.json').write_text(json.dumps(details,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({'FreshNativeObservations':60,'BeforeTargetLeadsExplicit':result['BeforeTargetLeadsExplicit'],
        'AfterTargetLeadsExplicit':result['AfterTargetLeadsExplicit'],'ElementReviewComparison':summary,'TargetLeadComparison':target_comparisons},ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

"""Compare single-article actual baseline and expanded approved read-group actual runs.
Original quote scorer is untouched; corpus expansion is explicit, not a new approval.
"""
import argparse,hashlib,json
from pathlib import Path
import compare_rdf_approval_runs as base
from audit_rdf_fact_separation import validate_fact,require,read
from compare_rdf_fact_lead_native_runs import critical_lead_visible
from evaluate_rdf_fact_elements import review_answer,classify


def validate_read_boundary(before,after,proof):
    require(after.get('FederatedApprovedRead') is True and len(after['ApprovedSources'])==3,'Expected original3-source read group')
    expected={s['DatasetId']:s for s in proof['Sources']};actual={s['DatasetId']:s for s in after['ApprovedSources']}
    require(set(expected)==set(actual) and sum(s['ApprovedRules'] for s in actual.values())==38,'Read membership changed')
    for dataset,e in expected.items():require(actual[dataset]['GenerationId']==e['Generation'] and actual[dataset]['ApprovedRules']==e['Rules'],'Original approval changed')
    require(after['ApprovalGeneration']==proof['ReadFingerprint'] and after['ApprovalGeneration'].startswith('read-group-sha256:'),'Read fingerprint must not masquerade as approval')
    if before.get('FederatedApprovedRead'):
        require(before['ApprovalGeneration']==after['ApprovalGeneration'] and before['ApprovedSources']==after['ApprovedSources'],'Same read-group source approvals required')
    else:
        require(before['ApprovalGeneration']==expected['article58-conditions-review-20261114']['Generation'],'Wrong actual58 baseline')
    return actual


def compare(root):
    root=Path(root).resolve();require(root.is_relative_to(Path('Data').resolve()),'Private local Data root required')
    before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json');proof=read(root/'read-group-preflight.json')
    actual=validate_read_boundary(before,after,proof)
    expected={s['DatasetId']:s for s in proof['Sources']}
    require(read(root/'evaluation-after/completed.json')['ApprovedRules']==38,'New evaluation incomplete')
    base.compare(root) # Exact PDF/suite/index/models, complete actual60+60; separate approval IDs intentionally differ.
    snapshot=read(Path('Data/verification/article58-approval/20261114/reviewed-inputs/source-snapshot.json'))
    manifest=read(root/'read-group.json');states={}
    for source in manifest['Sources']:
        pointer=next(Path(source['WorkflowPath']).rglob('current.json'));gen=read(pointer)
        require(gen==expected[source['DatasetId']]['Generation'],'Live source changed')
        states[source['DatasetId']]=read(pointer.parent/'versions'/gen/'state.json')
    candidates={(ds,c['Draft']['RuleId']):c for ds,state in states.items() for c in state['Candidates']}
    cases={c['Id']:c for c in before['Suite']['Cases']};source_rows=[];coverage=[];quote_count=0;fact_count=0;targets=[]
    for phase,data in [('before',before),('after',after)]:
        for o in data['Observations']:
            c=cases[o['CaseId']];ex=o['Execution'];answer=ex['Rdf'] if ex else {'Claims':[],'Evidence':[],'Facts':[],'Status':'ExecutionError'}
            ev={e['Id']:e for e in answer['Evidence']};foreign=[]
            for claim in answer['Claims']:
                e=ev[claim['EvidenceId']];ds=e['RdfSource']['DatasetId'];require(ds in states,'Undeclared approval authority')
                if not any('/main/article/'+str(n)+'/' in e['Source']['ProvisionId']+'/' for n in c['RelevantArticles']):foreign.append(e['Id'])
            if phase=='after':
                for f in answer.get('Facts',[]):
                    e=ev[f['EvidenceId']];ds=e['RdfSource']['DatasetId'];cl=next(cl for cl in answer['Claims'] if cl['EvidenceId']==f['EvidenceId'])
                    validate_fact(f,candidates[(ds,f['RuleId'])],snapshot,actual[ds]['GenerationId'],cl,e)
                    require(f['RuleId'] not in ['a58-p3-split','a58-p4-business-exception'],'Blocked applicability adopted')
                    fact_count+=1;quote_count+=len(f['OriginalQuotes'])
            trace=ex.get('RdfTrace') if ex else None
            source_rows.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],'RdfStatus':answer['Status'],
                'RdfClaims':len(answer['Claims']),'ActualDatasets':sorted({e['RdfSource']['DatasetId'] for e in answer['Evidence']}),
                'QuestionIrrelevantEvidenceIds':foreign,'ScopeViolation':bool(foreign),'HasSourceSpecificSparqlTraces':bool(trace and len(trace.get('SourceQueries',[]))==3),
                'HasUnconfirmedAnnotations':any(f['UnconfirmedItems'] for f in answer.get('Facts',[]))})
            if o['CaseId'] in ['Q11','Q12']:targets.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],'CriticalLeadExplicit':critical_lead_visible(o['CaseId'],answer.get('Facts',[]))})
        for config in [c['Id'] for c in data['Configurations']]:
            rows=[r for r in source_rows if r['Phase']==phase and r['Configuration']==config]
            coverage.append({'Phase':phase,'Configuration':config,'RdfAnswered':sum(r['RdfClaims']>0 for r in rows),'TotalQuestions':15,
                'QuestionScopeViolations':sum(r['ScopeViolation'] for r in rows),'Claims':sum(r['RdfClaims'] for r in rows)})
    # Frozen assistant source-review ledgers: never become new human gold.
    ledgers={phase:read(root/(phase+'-element-review.json')) for phase in ['before','after']};element_rows=[]
    for phase,data in [('before',before),('after',after)]:
        ledger=ledgers[phase];require(not ledger['HumanGoldChanged'] and not ledger['HumanApprovedSemanticGold'],'Gold promoted by diagnostic review')
        reviews={c['CaseId']:c for c in ledger['Cases']}
        for o in data['Observations']:
            c=cases[o['CaseId']];ex=o['Execution'];facts=ex['Rdf'].get('Facts',[]) if ex else []
            detail={'Category':'AnswerOrCitationUnavailable','Groups':[],'Guards':[]}
            if facts and c['Id'] in reviews:
                require(reviews[c['Id']]['OriginalGoldGroups']==c['Facts'],'Original required groups changed')
                detail=review_answer(facts,reviews[c['Id']],snapshot)
            within=bool(set(c['RelevantArticles'])&({45,50,58} if data.get('FederatedApprovedRead') else {58}))
            category=classify(c,detail,within)
            if category=='ContradictedOrUnresolved' and any(g.get('ProblemType')=='SubjectImplicit' for g in detail['Groups']):category='SubjectImplicitRequiresHumanReview'
            element_rows.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':c['Id'],'Category':category,'SourceReview':detail,
                'OriginalAccuracyEligible':c['AccuracyEligible'],'HumanSemanticGoldConfirmed':False})
    path=root/'comparison.json';result=read(path)
    result.update({'ComparisonKind':('Actual same approved read-group comparison' if before.get('FederatedApprovedRead') else 'Actual read coverage expansion from original58 to original45+50+58 approvals'),
        'ReadCorpusExpanded':not bool(before.get('FederatedApprovedRead')),'SameApprovalGenerationClaimed':False,'OriginalSourceApprovalsPreserved':True,
        'OriginalSourceGenerations':actual,'ReadGroupFingerprintIsNotApproval':True,'NewApprovalPerformed':False,
        'RdfScopeDiagnostics':coverage,'ActualFactSummariesAfter':fact_count,'ActualOriginalQuoteExcerptsAfter':quote_count,
        'QuestionScopeViolationsAfter':sum(r['ScopeViolation'] for r in source_rows if r['Phase']=='after'),
        'BeforeCriticalLeads':sum(t['CriticalLeadExplicit'] for t in targets if t['Phase']=='before'),
        'AfterCriticalLeads':sum(t['CriticalLeadExplicit'] for t in targets if t['Phase']=='after'),
        'FixedSourceReviewCategories':[{'Phase':phase,'Configuration':config,'Categories':{k:sum(r['Category']==k for r in element_rows if r['Phase']==phase and r['Configuration']==config) for k in sorted({r['Category'] for r in element_rows if r['Phase']==phase and r['Configuration']==config})}} for phase,data in [('before',before),('after',after)] for config in [c['Id'] for c in data['Configurations']]],
        'Caution':('Same approved read membership; ' if before.get('FederatedApprovedRead') else 'Read corpus expands by adding two previously approved datasets; ')+'same original approval generations, no merged approval/TTL/reasoner. Original9-question strict scoring unchanged; Q01-Q05 excluded/Q14 pending. Assistant narrative review is not new human gold. Single-repeat timings at different times; request system timestamps can differ (including midnight). No causal performance or formal-semantic superiority claim.'})
    path.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'rdf-coverage-audit.json').write_text(json.dumps(source_rows,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'read-group-source-audit.json').write_text(json.dumps(source_rows,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'element-review-cases.json').write_text(json.dumps(element_rows,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'first-lead-cases.json').write_text(json.dumps(targets,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({'RdfCoverage':coverage,'FactSummariesAfter':fact_count,'OriginalQuoteExcerptsAfter':quote_count,'ScopeViolationsAfter':result['QuestionScopeViolationsAfter'],'AfterCriticalLeads':result['AfterCriticalLeads']},ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

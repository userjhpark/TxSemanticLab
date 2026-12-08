"""Same approved sources and strict scores; subject context is source attribution, not gold."""
import argparse,json
from pathlib import Path
import compare_approved_read_group_runs as group
from audit_rdf_fact_separation import read,require,validate_fact


def compare(root):
    root=Path(root).resolve()
    before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json')
    require(before['FederatedApprovedRead'] and after['FederatedApprovedRead'],'Grouped baseline required')
    require(before['ApprovedSources']==after['ApprovedSources'] and before['ApprovalGeneration']==after['ApprovalGeneration'],'Original read authority changed')
    group.compare(root)
    rows=[]
    for phase,data in [('before',before),('after',after)]:
        for obs in data['Observations']:
            ex=obs['Execution'];facts=ex['Rdf']['Facts']
            require(ex['Integrated']['Facts']==facts and not ex['Pdf']['Facts'],'Subject source leaked into PDF or missing in integration')
            if obs['CaseId']!='Q09':continue
            for fact in facts:
                context=fact.get('SubjectContext')
                rows.append(dict(Phase=phase,Configuration=obs['ConfigurationId'],RuleId=fact['RuleId'],FactText=fact['Text'],SubjectContext=context,
                    ExplicitLiteralAncestorHeading=bool(context and fact['Text'].startswith(context['Text']+': ')),HumanSemanticGoldConfirmed=False))
    require(all(r['ExplicitLiteralAncestorHeading'] for r in rows if r['Phase']=='after'),'Q09 subject remains implicit')
    old={(o['ConfigurationId'],o['CaseId'],o['Repetition']):o for o in before['Observations']}
    def visible(o,kind):
        return [(f['RuleId'],f['Text'],f['Qualifications'],f['Conditions'],f['UnconfirmedItems']) for f in o['Execution'][kind]['Facts']]
    changed={kind:sum(visible(o,kind)!=visible(old[(o['ConfigurationId'],o['CaseId'],o['Repetition'])],kind) for o in after['Observations']) for kind in ['Rdf','Integrated']}
    from collections import Counter
    order_only=body_changes=claim_set_changes=0
    for o in after['Observations']:
        prior=old[(o['ConfigurationId'],o['CaseId'],o['Repetition'])]
        ac=[c['Quote'] for c in o['Execution']['Rdf']['Claims']];bc=[c['Quote'] for c in prior['Execution']['Rdf']['Claims']]
        order_only+=ac!=bc and Counter(ac)==Counter(bc);claim_set_changes+=Counter(ac)!=Counter(bc)
        def body(item):
            rows=[]
            for f in item['Execution']['Rdf']['Facts']:
                text=f['Text'];context=f.get('SubjectContext')
                if context:
                    require(text.startswith(context['Text']+': '),'Invalid subject projection prefix')
                    text=text[len(context['Text'])+2:]
                rows.append((f['RuleId'],text,f['Qualifications'],f['Conditions'],f['UnconfirmedItems']))
            return sorted(rows)
        body_changes+=body(o)!=body(prior)
    comparison=read(root/'comparison.json')
    comparison.update(ComparisonKind='Actual same-PDF/Q01-Q15/same-approved45-50-58 subject projection comparison',ReadCorpusExpanded=False,
        RdfCitationOrderOnlyChanges=order_only,AdoptedCitationMultisetChanges=claim_set_changes,ReviewedFactBodyChanges=body_changes,
        ChangedRdfFactAnswers=changed['Rdf'],ChangedIntegratedFactAnswers=changed['Integrated'],
        OriginalGoldAndQuoteScoringChanged=False,SubjectContextCountAfter=sum(bool(f.get('SubjectContext')) for o in after['Observations'] for f in o['Execution']['Rdf']['Facts']),
        Q09SubjectExplicitConfigurationsAfter=len({r['Configuration'] for r in rows if r['Phase']=='after' and r['ExplicitLiteralAncestorHeading']}),
        SubjectExplanation='Literal same-snapshot ancestor heading explicitly names the subject. Original approved summary and quote scoring remain unchanged. Not a new human semantic gold.')
    (root/'comparison.json').write_text(json.dumps(comparison,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'subject-context-cases.json').write_text(json.dumps(rows,ensure_ascii=False,indent=2),encoding='utf-8')
    # Preserve the old phrase-group diagnosis verbatim; distinguish source-named subject separately.
    elements=read(root/'element-review-cases.json')
    for row in elements:
        if row['CaseId']=='Q09' and row['Phase']=='after':
            row['LegacyElementCategory']=row['Category'];row['Category']='SubjectExplicitInVerifiedAncestorHeading';row['HumanSemanticGoldConfirmed']=False
    (root/'element-review-cases.json').write_text(json.dumps(elements,ensure_ascii=False,indent=2),encoding='utf-8')
    comparison['FixedSourceReviewCategories']=[{'Phase':phase,'Configuration':config,'Categories':{k:sum(x['Category']==k for x in elements if x['Phase']==phase and x['Configuration']==config) for k in sorted({x['Category'] for x in elements if x['Phase']==phase and x['Configuration']==config})}} for phase,data in [('before',before),('after',after)] for config in [c['Id'] for c in data['Configurations']]]
    (root/'comparison.json').write_text(json.dumps(comparison,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({k:comparison[k] for k in ['ObservationsBefore','ObservationsAfter','ReadCorpusExpanded','DirectQuoteIntegrityFailures','QuestionScopeViolationsAfter','Q09SubjectExplicitConfigurationsAfter','SubjectContextCountAfter']},ensure_ascii=False))

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

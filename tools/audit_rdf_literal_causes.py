"""Diagnostic only: replay unchanged literal checks and attach explicit source review.
Never changes gold, aliases, citation validation, approval or runtime responses.
"""
import argparse,hashlib,json,re,unicodedata,itertools
from pathlib import Path


def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def normalize(value):return re.sub(r'\s+','',unicodedata.normalize('NFC',value)).upper()
def literal_present(text,alternative):
    phrase=normalize(alternative)
    left=r'(?<![0-9])' if phrase[0] in '0123456789' else ''
    right=r'(?![0-9])' if phrase[-1] in '0123456789' else ''
    return re.search(left+re.escape(phrase)+right,text) is not None


def audit(root):
    root=Path(root).resolve()
    if not root.is_relative_to(Path('Data').resolve()):raise ValueError('Private Data root required')
    before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json')
    if before['Suite']!=after['Suite'] or before['SuiteSha256']!=after['SuiteSha256']:raise ValueError('Question/gold changed')
    if hashlib.sha256((root/'q01-q15.json').read_bytes()).hexdigest()!=before['SuiteSha256']:raise ValueError('Question bytes changed')
    if before['ApprovalGeneration']!=after['ApprovalGeneration']:raise ValueError('Approval changed')
    cases={c['Id']:c for c in before['Suite']['Cases']}
    findings=read(root/'source-review-findings.json');required={q['CaseId']:q['SelectedRuleIds'] for q in read(root/'selection-preflight.json')['Questions']}
    candidate=read(Path('Data/verification/article58-approval/20261114/reviewed-inputs/candidates.json'))
    approved_articles={int(re.search(r'/main/article/([0-9]+)(?:/|$)',s['ProvisionId'])[1]) for r in candidate['Rules'] for s in r['Sources']}
    # Upper bound only: even include all15 approved summaries, although runtime
    # blocks two. Never sends blocked rules to the model or applies their conditions.
    texts=[r['Summary'] for r in candidate['Rules']]
    possible=[normalize(' '.join(parts)) for n in range(1,4) for parts in itertools.product(texts,repeat=n)]
    attainable=[]
    for c in cases.values():
        if c['AccuracyEligible'] and c['ReviewStatus']=='Confirmed' and set(c['RelevantArticles'])&approved_articles:
            attainable.append({'CaseId':c['Id'],'MaximumClaims':3,'WholeApprovedSummaryCandidates':len(texts),
                'OrderedCandidateSelectionsChecked':len(possible),'AnyCandidateSelectionContainsAllGoldLiterals':any(all(any(literal_present(t,a) for a in f['Alternatives']) for f in c['Facts']) for t in possible),
                'FactFeasibility':[{'AlternativesUnchanged':f['Alternatives'],'CanOccurUnderAnyCandidateSelection':any(any(literal_present(t,a) for a in f['Alternatives']) for t in possible)} for f in c['Facts']],
                'DiagnosticOnly':True,'UpperBoundAllowsRepeatedSummaries':True,'IncludesBlockedRulesForUpperBoundOnly':True,'RuntimeScopeRestrictionsChanged':False})
    (root/'literal-attainability.json').write_text(json.dumps(attainable,ensure_ascii=False,indent=2),encoding='utf-8')
    details=[];summaries=[]
    for phase,data in [('before',before),('after',after)]:
        if len(data['Observations'])!=60:raise ValueError('Incomplete actual matrix')
        for o in data['Observations']:
            c=cases[o['CaseId']];ex=o['Execution'];answer=ex['Rdf'] if ex else {'Status':'Error','Claims':[],'Evidence':[]}
            measured=next(x for x in o['Answers'] if x['Kind']=='Rdf') if o['Answers'] else None
            joined=normalize(' '.join(x['Quote'] for x in answer['Claims']))
            fact_checks=[{'AlternativesUnchanged':f['Alternatives'],'LiteralPresent':any(literal_present(joined,a) for a in f['Alternatives'])} for f in c['Facts']]
            eligible=c['AccuracyEligible'] and c['ReviewStatus']=='Confirmed'
            in_scope=bool(set(c['RelevantArticles'])&approved_articles)
            sources={e['Id']:e for e in answer['Evidence']}
            adopted=[sources[x['EvidenceId']]['RdfSource']['RuleId'] for x in answer['Claims'] if x['EvidenceId'] in sources]
            complete=bool(answer['Claims']) and answer['Status'] in ['Partial','Supported'] and measured is not None and measured['CitationIntegrity']['Numerator']==len(answer['Claims'])
            replay=(complete and measured['RelevantArticleCited'] and all(x['LiteralPresent'] for x in fact_checks)) if c['ExpectedAnswerable'] else not answer['Claims'] and answer['Status']=='NotFound'
            if eligible and measured is not None and replay!=measured['ExpectedFactMatch']:raise ValueError('Diagnostic literal replay differs from official scorer: '+o['CaseId'])
            if not eligible:category='UnconfirmedGold' if c['ReviewStatus']=='PendingHumanReview' else 'AccuracyExcluded'
            elif not in_scope:category='OutsideApprovedDatasetCoverage'
            elif not complete:category='AnswerOrCitationUnavailable'
            elif required[c['Id']] and not set(required[c['Id']]).issubset(adopted):category='SelectedApprovedConditionMissing'
            else:category=findings['Cases'].get(c['Id'],{}).get('Category','SourceReviewRequired')
            details.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':c['Id'],'Question':c['Question'],
                'AccuracyEligible':eligible,'RelevantArticles':c['RelevantArticles'],'ApprovedDatasetArticles':sorted(approved_articles),
                'RecordedOfficialFactMatch':measured['ExpectedFactMatch'] if measured else None,'LiteralFactChecks':fact_checks,
                'DiagnosticCategory':category,'AdoptedRuleIds':adopted,'MissingSelectedRuleIds':sorted(set(required[c['Id']])-set(adopted)),
                'SourceComparisonFinding':findings['Cases'].get(c['Id']),'IsNewGoldOrSemanticAccuracy':False,
                'OriginalQuotes':[x['Quote'] for x in answer['Claims']]})
        for config in [x['Id'] for x in data['Configurations']]:
            selected=[x for x in details if x['Phase']==phase and x['Configuration']==config]
            official=next(x['ConfirmedFactAccuracy'] for x in data['Summaries'] if x['ConfigurationId']==config and x['Kind']=='Rdf')
            categories={k:sum(x['DiagnosticCategory']==k for x in selected) for k in sorted({x['DiagnosticCategory'] for x in selected})}
            summaries.append({'Phase':phase,'Configuration':config,'OfficialStrictRdfScoreUnchanged':official,'Categories':categories,
                'CoveredEligibleCases':sum(x['AccuracyEligible'] and bool(set(x['RelevantArticles'])&approved_articles) for x in selected),
                'NoScoringOrGoldRelaxation':True,'IndependentHumanSemanticGrade':False})
    (root/'literal-cause-cases.json').write_text(json.dumps(details,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'literal-cause-summary.json').write_text(json.dumps({'DiagnosticOnly':True,'SourceReviewIsNotNewGold':True,'Summaries':summaries},ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(summaries,ensure_ascii=False))


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);audit(p.parse_args().root)

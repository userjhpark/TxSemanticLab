"""Summarize a completed local evaluation without printing private questions/answers.
Uses the C# report's observations; stores only diagnostic aggregates beside the local report.
"""
import argparse
import json
from collections import Counter
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument('report', type=Path)
p.add_argument('--allow-partial', action='store_true')
a = p.parse_args()
if 'Data' not in a.report.parts or str(a.report).startswith('\\\\'):
    p.error('Use a local ignored Data report')
r = json.loads(a.report.read_text(encoding='utf-8-sig'))
expected = len(r['Suite']['Cases']) * len(r['Configurations']) * r['Repetitions']
rows = r['Observations']
keys = [(o['CaseId'], o['ConfigurationId'], o['Repetition']) for o in rows]
if len(keys) != len(set(keys)) or (len(rows) != expected and not a.allow_partial):
    p.error('Duplicate or incomplete observations')
cases = {c['Id'] for c in r['Suite']['Cases']}
configs = {c['Id'] for c in r['Configurations']}
if any(c not in cases or config not in configs or not 1 <= rep <= r['Repetitions'] for c, config, rep in keys):
    p.error('Observation outside declared matrix')

groups = []
for config in r['Configurations']:
    group = [o for o in rows if o['ConfigurationId'] == config['Id']]
    if not group:
        continue
    times = sorted(o['EndToEndMilliseconds'] for o in group if o['ErrorCode'] is None)
    recall = [o['ArticleRecallAt5'] for o in group if o['ArticleRecallAt5'] is not None]
    steps = [s for o in group if o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution']]
    cards = {}
    for kind in ('Pdf', 'Rdf', 'Integrated'):
        answers = [s for o in group for s in o['Answers'] if s['Kind'] == kind]
        cards[kind] = dict(
            Answered=sum(s['Answered'] for s in answers),
            Error=sum(s['Status'] == 'Error' for s in answers),
            NotFound=sum(s['Status'] == 'NotFound' for s in answers),
            Conflict=sum(s['Status'] == 'Conflict' for s in answers),
            CitationValid=sum(s['CitationIntegrity']['Numerator'] for s in answers),
            CitationTotal=sum(s['CitationIntegrity']['Denominator'] for s in answers),
            QuoteValid=sum(s['QuoteIntegrity']['Numerator'] for s in answers),
            QuoteTotal=sum(s['QuoteIntegrity']['Denominator'] for s in answers),
            TargetArticleCited=sum(s['RelevantArticleCited'] for s in answers),
            ConfirmedCorrect=sum(s['ExpectedFactMatch'] is True for s in answers),
            ConfirmedTotal=sum(s['ExpectedFactMatch'] is not None for s in answers))
    groups.append(dict(Configuration=config['Id'], Runs=len(group), QueryExceptions=sum(o['ErrorCode'] is not None for o in group),
        MeanWholeQueryMs=sum(times)/len(times) if times else None,
        MeanFixedSearchMs=sum(o['SearchMilliseconds'] for o in group)/len(group),
        MeanArticleRecallAt5=sum(recall)/len(recall) if recall else None,
        RecallDenominator=len(recall),
        ActualProviders=dict(Counter(s['Execution']['ExecutionProvider'] for s in steps)),
        ActualDevices=dict(Counter(s['Execution']['Device'] for s in steps)),
        CpuFallbackCalls=sum(s['Execution']['CpuFallback'] for s in steps),
        TokenLimitCalls=sum(s['Execution']['StopReason'] == 'TokenLimit' for s in steps),
        Cards=cards))
overview = dict(SourceReport=str(a.report.resolve()), Completed=len(rows) == expected, Observations=len(rows),
    ExpectedObservations=expected, PendingCases=sum(c['ReviewStatus'] == 'PendingHumanReview' for c in r['Suite']['Cases']),
    ConfirmedCases=sum(c['ReviewStatus'] == 'Confirmed' for c in r['Suite']['Cases']),
    AccuracyEligibleCases=sum(c['ReviewStatus'] == 'Confirmed' and c.get('AccuracyEligible', True) for c in r['Suite']['Cases']),
    PendingCaseIds=[c['Id'] for c in r['Suite']['Cases'] if c['ReviewStatus'] == 'PendingHumanReview'],
    ReviewedButExcludedIds=[c['Id'] for c in r['Suite']['Cases'] if c['ReviewStatus'] == 'Confirmed' and not c.get('AccuracyEligible', True)],
    HumanSemanticAccuracy=None, SemanticFaithfulness=None, Note='Technical citation/quote checks are not semantic answer accuracy. Target article recall uses draft labels.', Configurations=groups)
out = a.report.with_name('comparison-overview.json')
out.write_text(json.dumps(overview, indent=2, ensure_ascii=False), encoding='utf-8')
print(json.dumps(overview, indent=2, ensure_ascii=False))

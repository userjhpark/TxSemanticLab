"""Offline source-span diagnostics, NOT semantic grading or a replacement gold standard.
Uses frozen local criteria; never supplies gold/criteria to query services or prints private text.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import unicodedata

read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
digest = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
norm = lambda s: re.sub(r'\s+', '', unicodedata.normalize('NFC', s)).upper()

def source_quantities(span):
    # Units as well as numbers can wrap across PDF physical lines (e.g. 2개\n월).
    return list(dict.fromkeys(m.group() for m in re.finditer(r'\d+(?:개월|년|세|학년|일|%|퍼[가-힣]{2})', norm(span))))

def literal(text, phrase):
    p = norm(phrase)
    return bool(re.search(('(?<![0-9])' if p[0].isascii() and p[0].isdigit() else '') + re.escape(p) +
                          ('(?![0-9])' if p[-1].isascii() and p[-1].isdigit() else ''), text))

def audit(report, criteria, source_texts=None):
    cases = {c['Id']: c for c in report['Suite']['Cases']}
    result = []
    for o in report['Observations']:
        c = cases[o['CaseId']]
        criterion = next((r for r in criteria['Cases'] if r['CaseId'] == c['Id']), None)
        if criterion is None:
            continue
        # An extraction-version comparison can supply separately frozen, glyph-verified
        # diagnostic text. Never mutate the report suite or its expected facts.
        source = source_texts[c['Id']] if source_texts is not None else c['IndependentSourceText']
        expected_span = source[criterion['Start']:criterion['End']]
        # Coverage is the union of literal source character positions, not bag-of-words overlap.
        normalized_source = norm(source)
        start = len(norm(source[:criterion['Start']]))
        end = start + len(norm(expected_span))
        covered = set()
        quotes = []
        execution = o['Execution']
        if execution and execution['Pdf']['Status'] in ('Partial', 'Supported'):
            for claim in execution['Pdf']['Claims']:
                evidence = [e for e in execution['Pdf']['Evidence'] if e['Id'] == claim['EvidenceId']]
                if len(evidence) != 1 or claim['EvidenceId'] in o.get('SourceValidationFailures', {}):
                    continue
                e = evidence[0]
                if not any(re.search(rf'(?:^|/)main/article/{n}(?:/|$)', e['Source']['ProvisionId']) for n in c['RelevantArticles']):
                    continue
                if not any(e['Source']['PageStart'] <= p <= e['Source']['PageEnd'] for p in c['PhysicalPages']):
                    continue
                if not claim['Quote'] or claim['Quote'] not in e['Content']:
                    continue
                q = norm(claim['Quote'])
                quotes.append(q)
                for m in re.finditer(re.escape(q), normalized_source):
                    covered.update(range(max(start, m.start()), min(end, m.end())))
        text = ''.join(quotes)
        fragments = [dict(Index=i + 1, LiteralInFullSource=any(literal(normalized_source, a) for a in f['Alternatives']),
                          LiteralInAnswer=any(literal(text, a) for a in f['Alternatives'])) for i, f in enumerate(c['Facts'])]
        # Exact numbers AND units from the applicable span; no 5/15 or 1/11 substring matches.
        quantities = source_quantities(expected_span)
        quantity_presence = [dict(SourceQuantity=q, Present=literal(text, q)) for q in quantities]
        result.append(dict(CaseId=c['Id'], Configuration=o['ConfigurationId'], Repetition=o['Repetition'],
            LiteralElements=fragments, ApplicableSourceSpanCovered=len(covered) == end - start,
            SourceCharactersCovered=len(covered), SourceCharactersRequired=end - start,
            SourceQuantities=quantity_presence, SourceQuantitiesAllPresent=all(q['Present'] for q in quantity_presence),
            Interpretation=criterion['Interpretation'], HumanSemanticAccuracy=None, HumanConfirmation=False))
    summaries = []
    for config in report['Configurations']:
        rows = [r for r in result if r['Configuration'] == config['Id']]
        summaries.append(dict(Configuration=config['Id'], Eligible=len(rows),
            LiteralElementsMatched=sum(f['LiteralInAnswer'] for r in rows for f in r['LiteralElements']),
            LiteralElementsTotal=sum(len(r['LiteralElements']) for r in rows),
            FullApplicableSourceSpanCovered=sum(r['ApplicableSourceSpanCovered'] for r in rows),
            SourceQuantitiesAllPresent=sum(r['SourceQuantitiesAllPresent'] for r in rows),
            SourceQuantityCount=sum(len(r['SourceQuantities']) for r in rows),
            MissingSourceQuantities=sum(not q['Present'] for r in rows for q in r['SourceQuantities'])))
    return dict(Rows=result, Summaries=summaries)

def main():
    p = argparse.ArgumentParser()
    p.add_argument('--baseline', type=Path, required=True)
    p.add_argument('--criteria', type=Path, required=True)
    p.add_argument('--after', type=Path)
    p.add_argument('--frozen-audit', type=Path, help='Previously saved before-only audit; required with --after')
    p.add_argument('--output', type=Path, required=True)
    a = p.parse_args()
    meta = read(a.baseline)
    baseline_path = Path(meta['BaselineReport'])
    if digest(baseline_path).lower() != meta['BaselineReportSha256'].lower():
        p.error('Pinned baseline changed')
    before, criteria = read(baseline_path), read(a.criteria)
    if before['SuiteSha256'].lower() != criteria['SuiteSha256'].lower():
        p.error('Criteria target a different suite')
    cases = {c['Id']: c for c in before['Suite']['Cases']}
    eligible = {c['Id'] for c in cases.values() if c['ReviewStatus'] == 'Confirmed' and c.get('AccuracyEligible', True)}
    if len(criteria['Cases']) != len(eligible) or {r['CaseId'] for r in criteria['Cases']} != eligible:
        p.error('Diagnostic criteria must cover every eligible case exactly once')
    if any(not 0 <= r['Start'] < r['End'] <= len(cases[r['CaseId']]['IndependentSourceText']) or
           cases[r['CaseId']]['IndependentSourceText'][r['Start']:r['End']] != r['SourceSpan'] for r in criteria['Cases']):
        p.error('Diagnostic source span is not an exact range in the frozen source')
    output = dict(CriteriaSha256=digest(a.criteria), BeforeReportSha256=digest(baseline_path),
        SupplementaryDiagnosticOnly=True, SemanticAccuracy=None, Before=audit(before, criteria))
    output['LiteralAvailabilityCeiling'] = dict(
        CasesWithAllElementsInFullExtractedSource=[c['Id'] for c in cases.values() if c['Id'] in eligible and
            all(any(literal(norm(c['IndependentSourceText']), alt) for alt in f['Alternatives']) for f in c['Facts'])],
        Eligible=len(eligible),
        MissingLiteralElementsInFullSource=sum(not any(literal(norm(c['IndependentSourceText']), alt) for alt in f['Alternatives'])
            for c in cases.values() if c['Id'] in eligible for f in c['Facts']),
        Note='Literal ceiling for this extracted source and unchanged gold, NOT semantic accuracy.')
    if a.after:
        if not a.frozen_audit:
            p.error('--after requires the previously frozen before-only audit')
        frozen = read(a.frozen_audit)
        if frozen['CriteriaSha256'] != digest(a.criteria) or frozen['BeforeReportSha256'] != digest(baseline_path) or frozen['Before'] != output['Before']:
            p.error('Criteria or before measurement changed since the diagnostic was frozen')
        after = read(a.after)
        if before['Suite'] != after['Suite'] or before['FileSha256'] != after['FileSha256'] or before['Configurations'] != after['Configurations']:
            p.error('Question, gold, PDF or configuration changed')
        keys = lambda r: [(o['CaseId'], o['ConfigurationId'], o['Repetition']) for o in r['Observations']]
        if len(set(keys(after))) != len(keys(before)) or sorted(keys(before)) != sorted(keys(after)):
            p.error('Incomplete or duplicate after observations')
        output.update(After=audit(after, criteria), AfterReportSha256=digest(a.after))
    if a.output.exists() or 'Data' not in a.output.parts or str(a.output).startswith('\\\\'):
        p.error('Use a new local Data output file')
    a.output.write_text(json.dumps(output, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({phase: output[phase]['Summaries'] for phase in ('Before', 'After') if phase in output}, indent=2))

if __name__ == '__main__':
    main()

"""Local-only before/after comparison; never prints questions, source text or answer quotes.
Requires unchanged PDF, suite bytes, configurations and logical chunk corpus. Internal import IDs may differ.
"""
import argparse
from collections import Counter
import csv
import hashlib
import json
from pathlib import Path
import re
import statistics

p = argparse.ArgumentParser()
p.add_argument('--baseline', type=Path, required=True, help='Pinned baseline.json metadata')
p.add_argument('--after', type=Path, required=True, help='Completed results.json')
p.add_argument('--output', type=Path, required=True, help='New local Data directory')
a = p.parse_args()
if 'Data' not in a.output.parts or str(a.output).startswith('\\\\') or a.output.exists():
    p.error('Use a new local Data output directory')
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
digest = lambda path: hashlib.sha256(path.read_bytes()).hexdigest()
meta = read(a.baseline)
before_path = Path(meta['BaselineReport'])
if digest(before_path).lower() != meta['BaselineReportSha256'].lower():
    p.error('Baseline changed since it was pinned')
before, after = read(before_path), read(a.after)
if before['FileSha256'] != after['FileSha256'] or before['SuiteSha256'] != after['SuiteSha256'] or before['Suite'] != after['Suite']:
    p.error('PDF or question/expectation suite differs')
if before['Configurations'] != after['Configurations'] or before['Repetitions'] != after['Repetitions']:
    p.error('Comparison settings differ')
def model_identities(report, config):
    return {(s['Execution']['Model'], s['Execution']['Repository'], s['Execution']['Revision'], s['Execution']['ConfigurationHash'])
            for o in report['Observations'] if o['ConfigurationId']==config and o['Execution']
            for s in o['Execution']['GenerationSteps'] if s['Execution']}
if any(model_identities(before, c['Id']) != model_identities(after, c['Id']) for c in before['Configurations']):
    p.error('Observed model identity, revision or configuration hash differs')

def corpus(path):
    candidates = list((path.parent.parent / 'Index').rglob('corpus.json'))
    if len(candidates) != 1:
        raise ValueError('Select an immutable single-generation evaluation corpus')
    records = read(candidates[0])
    ids = {r['Chunk']['ChunkId']: r['Chunk']['ProvisionId'] for r in records}
    normalized = []
    for record in records:
        chunk = dict(record['Chunk'])
        chunk['ParentProvisionId'] = ids.get(chunk.pop('ParentChunkId'), None)
        chunk.pop('ChunkId')
        normalized.append(dict(Chunk=chunk, Tokens=record['Tokens'], Searchable=record['Searchable']))
    return sorted(normalized, key=lambda r: r['Chunk']['ProvisionId'])

old_corpus, new_corpus = corpus(before_path), corpus(a.after)
if old_corpus != new_corpus:
    p.error('Logical chunk contents, hierarchy, pages, hashes or indexed tokens changed')
logical_hash = hashlib.sha256(json.dumps(old_corpus, ensure_ascii=False, sort_keys=True, separators=(',', ':')).encode()).hexdigest()

cases = {c['Id']: c for c in before['Suite']['Cases']}
expected_count = len(cases) * len(before['Configurations']) * before['Repetitions']
def keys(report):
    return [(o['CaseId'], o['ConfigurationId'], o['Repetition']) for o in report['Observations']]
if len(keys(before)) != expected_count or len(keys(after)) != expected_count or len(set(keys(after))) != expected_count or set(keys(before)) != set(keys(after)):
    p.error('Incomplete, duplicate or mismatched observations')

def target(source, case):
    return any(re.search(rf'(?:^|/)main/article/{n}(?:/|$)', source['ProvisionId']) for n in case['RelevantArticles']) and any(source['PageStart'] <= page <= source['PageEnd'] for page in case['PhysicalPages'])
def heading_only(text):
    return bool(re.fullmatch(r'제\s*\d+\s*조(?:\s*의\s*\d+)?\s*[(（][^\r\n)）]+[)）]\s*', text.strip()))

def measurements(report, config):
    observations = [o for o in report['Observations'] if o['ConfigurationId'] == config]
    answers = [next(s for s in o['Answers'] if s['Kind'] == 'Pdf') for o in observations]
    times = [o['EndToEndMilliseconds'] for o in observations if o['ErrorCode'] is None]
    warnings = [w.split(':')[0] for o in observations if o['Execution'] for w in o['Execution']['Pdf']['Warnings']]
    steps = [s['Execution'] for o in observations if o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution']]
    trace_available = all(o['Execution'] is not None and 'PdfRetrievedSources' in o['Execution'] for o in observations)
    body_target = 0
    heading_count = 0
    for o in observations:
        if not o['Execution']:
            continue
        answer = o['Execution']['Pdf']
        heading_count += sum(heading_only(c['Quote']) for c in answer['Claims'])
        body_target += any(not heading_only(c['Quote']) and any(e['Id']==c['EvidenceId'] and target(e['Source'], cases[o['CaseId']]) for e in answer['Evidence']) for c in answer['Claims'])
    return dict(Runs=len(observations), PdfAnswered=sum(s['Answered'] for s in answers),
        PdfError=sum(s['Status'] == 'Error' for s in answers), NotFound=sum(s['Status'] == 'NotFound' for s in answers),
        TargetArticleCited=sum(s['RelevantArticleCited'] for s in answers),
        TargetArticleBodyCited=body_target, HeadingOnlyClaims=heading_count,
        RuntimeRetrievalTargetHit=sum(any(target(src, cases[o['CaseId']]) for src in o['Execution']['PdfRetrievedSources'][:5]) for o in observations) if trace_available else None,
        CitationValid=sum(s['CitationIntegrity']['Numerator'] for s in answers), CitationTotal=sum(s['CitationIntegrity']['Denominator'] for s in answers),
        QuoteValid=sum(s['QuoteIntegrity']['Numerator'] for s in answers), QuoteTotal=sum(s['QuoteIntegrity']['Denominator'] for s in answers),
        ConfirmedFactMatch=sum(s['ExpectedFactMatch'] is True for s in answers), EligibleCases=sum(s['ExpectedFactMatch'] is not None for s in answers),
        MeanMilliseconds=statistics.mean(times) if times else None, MedianMilliseconds=statistics.median(times) if times else None,
        FixedLexicalRecallAt5=statistics.mean(o['ArticleRecallAt5'] for o in observations if o['ArticleRecallAt5'] is not None),
        WarningCounts=dict(Counter(warnings)), GenerationCalls=len(steps), Providers=dict(Counter(s['ExecutionProvider'] for s in steps)),
        CitationValidationErrors=sum(w in {'InvalidCitationOrQuote','InvalidPassageId','HeadingOnlyCitation','EmbeddedCitation'} for w in warnings),
        RdfAnswered=sum(bool(o['Execution']['Rdf']['Claims']) for o in observations if o['Execution']),
        QueryExceptions=sum(o['ErrorCode'] is not None for o in observations))

rows = [dict(Configuration=c['Id'], Before=measurements(before, c['Id']), After=measurements(after, c['Id'])) for c in before['Configurations']]
old = {k:o for k,o in zip(keys(before), before['Observations'])}
paired = []
for key, obs in zip(keys(after), after['Observations']):
    def fields(o):
        score = next(s for s in o['Answers'] if s['Kind'] == 'Pdf')
        return dict(Status=score['Status'], TargetArticleCited=score['RelevantArticleCited'], CitationIntegrity=score['CitationIntegrity'],
            Milliseconds=o['EndToEndMilliseconds'], AdoptedProvisions=[e['Source']['ProvisionId'] for e in o['Execution']['Pdf']['Evidence']] if o['Execution'] else [])
    paired.append(dict(CaseId=key[0], Configuration=key[1], Repetition=key[2], Before=fields(old[key]), After=fields(obs)))

result = dict(PdfSha256=after['FileSha256'], SuiteSha256=after['SuiteSha256'], BaselineReport=str(before_path.resolve()),
    AfterReport=str(a.after.resolve()), BaselineUnchanged=True, LogicalCorpusIdentical=True, LogicalChunkCount=len(new_corpus),
    LogicalCorpusSha256=logical_hash, InternalCorpusFingerprintsDiffer=before['CorpusFingerprint'] != after['CorpusFingerprint'],
    Note='Reimport-generated chunk IDs differ; full text, hierarchy, pages, content hashes and search tokens are identical. Any missing runtime retrieval trace is null (unmeasured), not zero. Both traces are used when present. Single observations at different times are descriptive; prompt/context/model work can differ. No statistical speedup or semantic accuracy is inferred.',
    PendingCaseIds=[c['Id'] for c in after['Suite']['Cases'] if c['ReviewStatus']=='PendingHumanReview'],
    ExcludedReviewedCaseIds=[c['Id'] for c in after['Suite']['Cases'] if c['ReviewStatus']=='Confirmed' and not c.get('AccuracyEligible',True)],
    HumanSemanticAccuracy=None, SemanticFaithfulness=None, Configurations=rows, PairedCases=paired)
a.output.mkdir(parents=True)
(a.output/'before-after.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
with (a.output/'before-after.csv').open('w', newline='', encoding='utf-8-sig') as f:
    writer=csv.writer(f)
    writer.writerow(['Configuration','Phase','Runs','TargetArticleCited','RuntimeRetrievalTargetHit','CitationValid','CitationTotal','CitationValidationErrors','PdfError','MeanMilliseconds','MedianMilliseconds','EligibleCases','ConfirmedFactMatch'])
    for row in rows:
        for phase in ['Before','After']:
            m=row[phase]; writer.writerow([row['Configuration'],phase,*[m[k] for k in ['Runs','TargetArticleCited','RuntimeRetrievalTargetHit','CitationValid','CitationTotal','CitationValidationErrors','PdfError','MeanMilliseconds','MedianMilliseconds','EligibleCases','ConfirmedFactMatch']]])
print(json.dumps({k:v for k,v in result.items() if k!='PairedCases'}, ensure_ascii=False, indent=2))

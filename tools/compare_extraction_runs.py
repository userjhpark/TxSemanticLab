"""Compare a glyph-recovery evaluation without changing gold or pretending corpus text stayed identical.
All source references must have been frozen before generation. Private text remains under local Data.
"""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import statistics
from collections import Counter
from audit_answer_completeness import audit, norm

read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
digest = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()

def corpus(report_path):
    files = list((report_path.parent.parent / 'Index').rglob('corpus.json'))
    if len(files) != 1:
        raise ValueError('Expected one immutable index corpus')
    rows = read(files[0]); ids = {r['Chunk']['ChunkId']: r['Chunk']['ProvisionId'] for r in rows}
    result = {}
    for row in rows:
        c = dict(row['Chunk']); c['ParentProvisionId'] = ids.get(c.pop('ParentChunkId')); c.pop('ChunkId')
        result[c['ProvisionId']] = dict(Chunk=c, Tokens=row['Tokens'], Searchable=row['Searchable'])
    if len(result) != len(rows):
        raise ValueError('Duplicate provisions')
    return result

def metrics(report, configuration):
    rows = [o for o in report['Observations'] if o['ConfigurationId'] == configuration]
    answers = [next(a for a in o['Answers'] if a['Kind'] == 'Pdf') for o in rows]
    times = [o['EndToEndMilliseconds'] for o in rows]
    warnings = [w.split(':')[0] for o in rows if o['Execution'] for w in o['Execution']['Pdf']['Warnings']]
    return dict(Runs=len(rows), PdfAnswered=sum(a['Answered'] for a in answers), PdfError=sum(a['Status']=='Error' for a in answers),
        NotFound=sum(a['Status']=='NotFound' for a in answers), TargetArticleCited=sum(a['RelevantArticleCited'] for a in answers),
        CitationValid=sum(a['CitationIntegrity']['Numerator'] for a in answers), CitationTotal=sum(a['CitationIntegrity']['Denominator'] for a in answers),
        QuoteValid=sum(a['QuoteIntegrity']['Numerator'] for a in answers), QuoteTotal=sum(a['QuoteIntegrity']['Denominator'] for a in answers),
        ConfirmedFactMatch=sum(a['ExpectedFactMatch'] is True for a in answers), Eligible=sum(a['ExpectedFactMatch'] is not None for a in answers),
        CitationErrors=sum(w in {'InvalidCitationOrQuote','InvalidPassageId','InvalidAnswerJson','HeadingOnlyCitation','EmbeddedCitation'} for w in warnings),
        MeanMilliseconds=statistics.mean(times), MedianMilliseconds=statistics.median(times),
        FixedLexicalRecallAt5=statistics.mean(o['ArticleRecallAt5'] for o in rows if o['ArticleRecallAt5'] is not None),
        QueryExceptions=sum(o['ErrorCode'] is not None for o in rows), RdfAnswered=sum(bool(o['Execution']['Rdf']['Claims']) for o in rows if o['Execution']),
        Providers=dict(Counter(s['Execution']['ExecutionProvider'] for o in rows if o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution'])))

def main():
    p = argparse.ArgumentParser(); p.add_argument('--root', type=Path, required=True); p.add_argument('--after', type=Path, required=True)
    a = p.parse_args(); root = a.root
    if not root.resolve().is_relative_to(Path('Data').resolve()) or (root/'comparison-verified.json').exists():
        p.error('Use this workspace local Data root with no completed comparison')
    meta = read(root/'baseline.json'); before_path = Path(meta['BaselineReport']); before = read(before_path); after = read(a.after)
    if digest(before_path).lower() != meta['BaselineReportSha256'].lower() or before['Suite'] != after['Suite'] or before['SuiteSha256'] != after['SuiteSha256'] or before['FileSha256'] != after['FileSha256'] or before['Configurations'] != after['Configurations']:
        p.error('Pinned baseline, PDF, gold, questions or configurations changed')
    prepared = read(root/'prepared-reference.json')
    for filename, key in [('source-references-after.json','ReferenceSha256'), ('source-span-criteria-after.json','AfterCriteriaSha256'), ('source-span-criteria-before.json','BeforeCriteriaSha256'), ('snapshot-transition.json','SnapshotTransitionSha256')]:
        if digest(root/filename) != prepared[key]: p.error('Prepared references changed after freezing')
    keys = lambda r: [(o['CaseId'], o['ConfigurationId'], o['Repetition']) for o in r['Observations']]
    if sorted(keys(before)) != sorted(keys(after)) or len(set(keys(after))) != 60: p.error('Incomplete/duplicate observations')
    identities = lambda r,c: {(s['Execution']['Model'],s['Execution']['Repository'],s['Execution']['Revision'],s['Execution']['ConfigurationHash']) for o in r['Observations'] if o['ConfigurationId']==c and o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution']}
    if any(identities(before,c['Id']) != identities(after,c['Id']) for c in before['Configurations']): p.error('Model identity changed')
    old_corpus,new_corpus=corpus(before_path),corpus(a.after)
    if old_corpus.keys()!=new_corpus.keys(): p.error('Chunk structure/provisions changed')
    changed=0; tokens_changed=0
    for key,old in old_corpus.items():
        new=new_corpus[key]; b=dict(old['Chunk']); n=dict(new['Chunk'])
        bt=b.pop('Content'); nt=n.pop('Content'); b.pop('ContentHash'); n.pop('ContentHash')
        if b!=n or old['Searchable']!=new['Searchable']: p.error('Chunk kind, titles, hierarchy, pages or scope changed')
        if len(bt)!=len(nt) or any(x!=y and not (0xac00<=ord(x)<=0xd7a3 and 0xac00<=ord(y)<=0xd7a3) for x,y in zip(bt,nt)):
            p.error('Corpus changes exceed the prepared single-Hangul glyph recovery')
        changed+=bt!=nt;tokens_changed+=old['Tokens']!=new['Tokens']
    refs=read(root/'source-references-after.json'); criteria_before=read(root/'source-span-criteria-before.json'); criteria_after=read(root/'source-span-criteria-after.json')
    for case in after['Suite']['Cases']:
        production='\n'.join(r['Chunk']['Content'] for r in new_corpus.values() if any(re.search(rf'(?:^|/)main/article/{n}(?:/|$)',r['Chunk']['ProvisionId']) for n in case['RelevantArticles']) and r['Chunk']['Kind'] in (3,'Article'))
        if norm(production)!=norm(refs[case['Id']]):p.error('Actual production text differs from the prepared recovered reference')
    before_audit=audit(before,criteria_before)
    if before_audit != read(root/'before-audit.json')['Before']: p.error('Before diagnostic changed')
    after_audit=audit(after,criteria_after,refs)
    configurations=[]; csv_rows=[]
    for c in before['Configurations']:
        row=dict(Configuration=c['Id'])
        for phase,report,details in [('Before',before,before_audit),('After',after,after_audit)]:
            m=metrics(report,c['Id']);d=next(x for x in details['Summaries'] if x['Configuration']==c['Id']);m.update(SourceSpanCovered=d['FullApplicableSourceSpanCovered'],LiteralElementsMatched=d['LiteralElementsMatched'],LiteralElementsTotal=d['LiteralElementsTotal'],MissingSourceQuantities=d['MissingSourceQuantities'])
            row[phase]=m;csv_rows.append(dict(Configuration=c['Id'],Phase=phase,**{k:v for k,v in m.items() if k!='Providers'}))
        configurations.append(row)
    result=dict(BeforeReport=str(before_path.resolve()),AfterReport=str(a.after.resolve()),GoldAndQuestionsUnchanged=True,PdfSha256=after['FileSha256'],SuiteSha256=after['SuiteSha256'],LogicalChunkStructureIdentical=True,Chunks=len(new_corpus),ChangedContentChunks=changed,ChangedTokenRecords=tokens_changed,
        TextCorpusIdentical=False,ReferenceMethod='Before original frozen text; after same normalized character coordinates in glyph-verified extraction, frozen before generation. Gold Facts and suite bytes unchanged.',
        HumanSemanticAccuracy=None,PendingCaseIds=[c['Id'] for c in after['Suite']['Cases'] if c['ReviewStatus']=='PendingHumanReview'],ExcludedReviewedCaseIds=[c['Id'] for c in after['Suite']['Cases'] if c['ReviewStatus']=='Confirmed' and not c['AccuracyEligible']],Configurations=configurations,BeforeDiagnostic=before_audit,AfterDiagnostic=after_audit)
    (root/'comparison-verified.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    with (root/'comparison-summary.csv').open('x',newline='',encoding='utf-8-sig') as f:
        w=csv.DictWriter(f,fieldnames=list(csv_rows[0]));w.writeheader();w.writerows(csv_rows)
    print(json.dumps({k:v for k,v in result.items() if k not in ['BeforeDiagnostic','AfterDiagnostic']},ensure_ascii=False,indent=2))

if __name__=='__main__':main()

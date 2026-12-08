"""Local-only frozen-corpus JSON selection comparison. Never prints private text.
Gold and validators are not modified; source spans are supplementary diagnostics.
"""
import argparse
import csv
import json
import shutil
from datetime import datetime, timezone
from pathlib import Path
from audit_answer_completeness import audit, norm
from compare_extraction_runs import corpus, digest, metrics, read
import re


def extra_metrics(report, config):
    m = metrics(report, config)
    rows = [o for o in report['Observations'] if o['ConfigurationId'] == config]
    warnings = [w.split(':')[0] for o in rows if o['Execution'] for w in o['Execution']['Pdf']['Warnings']]
    m['OutputFormatErrors'] = sum(w in {'InvalidAnswerJson', 'InvalidJsonEnvelope', 'UnexpectedJsonFields', 'InvalidClaims'} for w in warnings)
    m['CitationValidationErrors'] = sum(w in {'InvalidCitationOrQuote', 'InvalidPassageId', 'HeadingOnlyCitation', 'EmbeddedCitation'} for w in warnings)
    m['ResponseFormats'] = sorted({s['Execution'].get('ResponseFormat', 'Unconstrained') for o in rows if o['Execution']
                                 for s in o['Execution']['GenerationSteps'] if s['Execution'] and s['Purpose'] == 'PdfAnswer'})
    return m


def main():
    p = argparse.ArgumentParser()
    p.add_argument('--root', type=Path, required=True)
    p.add_argument('--prepare', type=Path, help='Previous completed evaluation root; freezes inputs before full evaluation')
    p.add_argument('--after', type=Path)
    a = p.parse_args(); root = a.root
    if not root.resolve().is_relative_to(Path('Data').resolve()): p.error('Local Data root required')
    if a.prepare:
        if (root/'baseline.json').exists(): p.error('Do not overwrite frozen baseline')
        root.mkdir(parents=True, exist_ok=True)
        baseline = Path(read(a.prepare/'latest-run.json')['Directory'])/'Data/Results/results.json'
        for source, target in [('q01-q15.json','q01-q15.json'),
                               ('source-references-after.json' if (a.prepare/'source-references-after.json').exists() else 'source-references.json','source-references.json'),
                               ('source-span-criteria-after.json' if (a.prepare/'source-span-criteria-after.json').exists() else 'source-span-criteria.json','source-span-criteria.json')]:
            shutil.copyfile(a.prepare/source, root/target)
        report = read(baseline)
        meta = dict(PreparedAtUtc=datetime.now(timezone.utc).isoformat(), BaselineReport=str(baseline.resolve()),
                    BaselineReportSha256=digest(baseline), PdfSha256=report['FileSha256'],
                    FrozenFiles={f:digest(root/f) for f in ['q01-q15.json','source-references.json','source-span-criteria.json']})
        (root/'baseline.json').write_text(json.dumps(meta, indent=2), encoding='utf-8')
        before_audit = audit(report, read(root/'source-span-criteria.json'), read(root/'source-references.json'))
        (root/'before-audit.json').write_text(json.dumps(before_audit, ensure_ascii=False, indent=2), encoding='utf-8')
        print(json.dumps({'Prepared':True, 'BaselineSha256':meta['BaselineReportSha256'], 'Before':before_audit['Summaries']}))
        return
    if not a.after or (root/'comparison-verified.json').exists(): p.error('Completed report and new comparison required')
    meta = read(root/'baseline.json'); before_path = Path(meta['BaselineReport'])
    if digest(before_path) != meta['BaselineReportSha256']: p.error('Baseline changed')
    if any(digest(root/f) != h for f,h in meta['FrozenFiles'].items()): p.error('Frozen inputs changed')
    before, after = read(before_path), read(a.after)
    if any(before[k] != after[k] for k in ['Suite','SuiteSha256','FileSha256','Configurations','Repetitions']):
        p.error('PDF, questions, gold or settings changed')
    if digest(root/'q01-q15.json') != after['SuiteSha256'].lower(): p.error('Suite bytes changed')
    keys = lambda r: [(o['CaseId'],o['ConfigurationId'],o['Repetition']) for o in r['Observations']]
    expected = len(before['Suite']['Cases'])*len(before['Configurations'])*before['Repetitions']
    if len(keys(before)) != expected or len(keys(after)) != expected or len(set(keys(after))) != expected or set(keys(before)) != set(keys(after)):
        p.error('Incomplete or duplicate observations')
    identities = lambda r,c: {(s['Execution']['Model'],s['Execution']['Repository'],s['Execution']['Revision'],s['Execution']['ConfigurationHash'])
        for o in r['Observations'] if o['ConfigurationId']==c and o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution']}
    if any(identities(before,c['Id']) != identities(after,c['Id']) for c in before['Configurations']): p.error('Model identity changed')
    old,new = corpus(before_path),corpus(a.after)
    if old != new: p.error('Recovered text, hashes, hierarchy, pages or indexed tokens changed')
    refs, criteria = read(root/'source-references.json'), read(root/'source-span-criteria.json')
    for case in after['Suite']['Cases']:
        production='\n'.join(r['Chunk']['Content'] for r in new.values() if any(re.search(rf'(?:^|/)main/article/{n}(?:/|$)',r['Chunk']['ProvisionId']) for n in case['RelevantArticles']) and r['Chunk']['Kind'] in (3,'Article'))
        if norm(production) != norm(refs[case['Id']]): p.error('Production text differs from frozen recovered source')
    ba, aa = audit(before,criteria,refs), audit(after,criteria,refs)
    if ba != read(root/'before-audit.json'): p.error('Frozen before diagnostic changed')
    configurations=[]; csv_rows=[]
    for c in before['Configurations']:
        row=dict(Configuration=c['Id'])
        for phase,report,details in [('Before',before,ba),('After',after,aa)]:
            m=extra_metrics(report,c['Id']); d=next(x for x in details['Summaries'] if x['Configuration']==c['Id'])
            m.update(SourceSpanCovered=d['FullApplicableSourceSpanCovered'],LiteralElementsMatched=d['LiteralElementsMatched'],
                     LiteralElementsTotal=d['LiteralElementsTotal'],MissingSourceQuantities=d['MissingSourceQuantities'])
            row[phase]=m; csv_rows.append(dict(Configuration=c['Id'],Phase=phase,**{k:v for k,v in m.items() if k not in ['Providers','ResponseFormats']}))
        configurations.append(row)
    result=dict(BeforeReport=str(before_path.resolve()),AfterReport=str(a.after.resolve()),GoldAndQuestionsUnchanged=True,
        PdfSha256=after['FileSha256'],SuiteSha256=after['SuiteSha256'],TextCorpusIdentical=True,Chunks=len(new),
        ReferenceMethod='Same recovered source text and same frozen source-span criteria in both phases; no gold supplied to generation.',
        TimingLimitation='One observation per configuration/question, at different times; no statistical speedup claim.',
        HumanSemanticAccuracy=None,SemanticFaithfulness=None,ApprovedCompanyRdf=0,
        PendingCaseIds=[c['Id'] for c in after['Suite']['Cases'] if c['ReviewStatus']=='PendingHumanReview'],
        ExcludedReviewedCaseIds=[c['Id'] for c in after['Suite']['Cases'] if c['ReviewStatus']=='Confirmed' and not c['AccuracyEligible']],
        Configurations=configurations,BeforeDiagnostic=ba,AfterDiagnostic=aa)
    (root/'comparison-verified.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    with (root/'comparison-summary.csv').open('x',newline='',encoding='utf-8-sig') as f:
        w=csv.DictWriter(f,fieldnames=list(csv_rows[0]));w.writeheader();w.writerows(csv_rows)
    paired=[]
    for phase,report in [('Before',before),('After',after)]:
        for o in report['Observations']:
            answer=next(x for x in o['Answers'] if x['Kind']=='Pdf')
            diagnostic=next((x for x in (ba if phase=='Before' else aa)['Rows'] if x['CaseId']==o['CaseId'] and x['Configuration']==o['ConfigurationId']),None)
            paired.append(dict(Phase=phase,Configuration=o['ConfigurationId'],CaseId=o['CaseId'],Status=answer['Status'],
                FactMatch=answer['ExpectedFactMatch'],SourceSpanCovered=diagnostic['ApplicableSourceSpanCovered'] if diagnostic else None,
                Milliseconds=o['EndToEndMilliseconds'],Warnings=';'.join(o['Execution']['Pdf']['Warnings']) if o['Execution'] else 'QueryException'))
    with (root/'comparison-cases.csv').open('x',newline='',encoding='utf-8-sig') as f:
        w=csv.DictWriter(f,fieldnames=list(paired[0]));w.writeheader();w.writerows(paired)
    print(json.dumps({k:v for k,v in result.items() if k not in ['BeforeDiagnostic','AfterDiagnostic']},ensure_ascii=False,indent=2))


if __name__ == '__main__': main()

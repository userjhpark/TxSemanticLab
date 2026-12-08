"""Compare local approval-state evaluations without editing gold, validators, or private inputs."""
import argparse,csv,hashlib,json,statistics
from pathlib import Path

def read(path):return json.loads(Path(path).read_text('utf-8-sig'))
def sha(path):return hashlib.sha256(Path(path).read_bytes()).hexdigest()
def rows(report):return {(r['ConfigurationId'],r['CaseId'],r['Repetition']):r for r in report['Observations']}
def claims(answer):return '\n'.join(c['Quote'] for c in answer['Claims'])
def context_answer(execution,kind):return execution.get('DocumentIntegrated') or execution['Integrated'] if kind=='Integrated' else execution[kind]
def model_ids(report,config):
 return sorted({(s['Execution']['Model'],s['Execution']['Repository'],s['Execution']['Revision'],s['Execution']['ConfigurationHash']) for o in report['Observations'] if o['ConfigurationId']==config and o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution']})

def compare(root):
 root=Path(root).resolve()
 if not root.is_relative_to(Path('Data').resolve()):raise ValueError('Local Data root required')
 before=read(root/'evaluation-before/results.json');after=read(root/'evaluation-after/results.json')
 if not (root/'evaluation-before/completed.json').exists() or not (root/'evaluation-after/completed.json').exists():raise ValueError('Both phases must be complete')
 for field in ['Suite','SuiteSha256','FileSha256','Configurations','DocumentId','SnapshotId','IndexGeneration','CorpusFingerprint','Repetitions']:
  if before[field]!=after[field]:raise ValueError('Input changed: '+field)
 if sha(root/'q01-q15.json')!=before['SuiteSha256']:raise ValueError('Question/gold bytes changed')
 b,a=rows(before),rows(after)
 if len(b)!=60 or len(a)!=60 or set(b)!=set(a):raise ValueError('Incomplete matrix')
 configs=[c['Id'] for c in before['Configurations']]
 for c in configs:
  if not model_ids(before,c) or model_ids(before,c)!=model_ids(after,c):raise ValueError('Model identity unavailable or changed: '+c)
 cases={c['Id']:c for c in before['Suite']['Cases']};summaries=[];changes=[];claims_audit=[];non_document=[];scope=[]
 for phase,report in [('before',before),('after',after)]:
  for o in report['Observations']:
   ex=o['Execution']
   if not ex:continue
   non_document.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],'Calculation':ex.get('AnnualLeave') is not None,'GeneralConversation':ex.get('Conversation') is not None,'SystemInformation':ex.get('StructuredDate') is not None,'DocumentIntegratedUsedForScoring':ex.get('DocumentIntegrated') is not None})
   for kind in ['Pdf','Rdf','Integrated']:
    answer=context_answer(ex,kind)
    for cl in answer['Claims']:
     matches=[e for e in answer['Evidence'] if e['Id']==cl['EvidenceId']]
     e=matches[0] if len(matches)==1 else None
     claims_audit.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],'Kind':kind,'EvidenceId':cl['EvidenceId'],'QuoteInEvidence':e is not None and cl['Quote'] in e['Content'],'SourceProvision':e['Source']['ProvisionId'] if e else None,'RdfRuleId':e['RdfSource']['RuleId'] if e and e.get('RdfSource') else None,'RdfGeneration':e['RdfSource']['DatasetVersionId'] if e and e.get('RdfSource') else None,'IntegratedSourceValidationFailure':o.get('SourceValidationFailures',{}).get(cl['EvidenceId'])})
   relevant=50 in cases[o['CaseId']]['RelevantArticles']
   scope.append({'Phase':phase,'Configuration':o['ConfigurationId'],'CaseId':o['CaseId'],'WithinApprovedArticle50Scope':relevant,'RdfClaims':len(ex['Rdf']['Claims']),'RdfStatus':ex['Rdf']['Status'],'RdfCitedArticles':sorted({int(e['Source']['ProvisionId'].split('/article/')[1].split('/')[0]) for e in ex['Rdf']['Evidence'] if '/article/' in e['Source']['ProvisionId']})})
 for config in configs:
  for kind in ['Pdf','Rdf','Integrated']:
   old=next(s for s in before['Summaries'] if s['ConfigurationId']==config and s['Kind']==kind);new=next(s for s in after['Summaries'] if s['ConfigurationId']==config and s['Kind']==kind)
   summaries.append({'Configuration':config,'Kind':kind,'Before':old,'After':new,'WholeQueryMeanDeltaMs':new['MeanMilliseconds']-old['MeanMilliseconds']})
  for case in cases:
   old,new=b[(config,case,1)],a[(config,case,1)]
   item={'Configuration':config,'CaseId':case,'AccuracyEligible':cases[case]['AccuracyEligible'],'ExpectedReviewStatus':cases[case]['ReviewStatus'],'BeforeMilliseconds':old['EndToEndMilliseconds'],'AfterMilliseconds':new['EndToEndMilliseconds'],'BeforeError':old['ErrorCode'],'AfterError':new['ErrorCode']}
   for kind in ['Pdf','Rdf','Integrated']:
    oa=context_answer(old['Execution'],kind) if old['Execution'] else None;na=context_answer(new['Execution'],kind) if new['Execution'] else None
    item[kind+'BeforeStatus']=oa['Status'] if oa else 'ExecutionError';item[kind+'AfterStatus']=na['Status'] if na else 'ExecutionError'
    item[kind+'BeforeQuotes']=claims(oa) if oa else '';item[kind+'AfterQuotes']=claims(na) if na else '';item[kind+'QuotesChanged']=item[kind+'BeforeQuotes']!=item[kind+'AfterQuotes']
   changes.append(item)
 timings=[]
 for phase,report in [('before',before),('after',after)]:
  for config in configs:
   observations=[o for o in report['Observations'] if o['ConfigurationId']==config];steps=[s for o in observations if o['Execution'] for s in o['Execution']['GenerationSteps'] if s['Execution']]
   bypurpose={purpose:sum(s['Purpose']==purpose for s in steps) for purpose in sorted({s['Purpose'] for s in steps})}
   purpose_metrics=[]
   for purpose in sorted({s['Purpose'] for s in steps}):
    selected=[s['Execution'] for s in steps if s['Purpose']==purpose]
    purpose_metrics.append({'Purpose':purpose,'Calls':len(selected),'MeanInputTokens':statistics.mean(e['InputTokens'] for e in selected),'MeanGeneratedTokens':statistics.mean(e['GeneratedTokens'] for e in selected),'MeanModelLoadMs':statistics.mean(duration_ms(e['ModelLoadTime']) for e in selected),'MeanGenerationMs':statistics.mean(duration_ms(e['GenerationTime']) for e in selected)})

   timings.append({'Phase':phase,'Configuration':config,'Calls':len(steps),'CallsByPurpose':bypurpose,'PurposeMetrics':purpose_metrics,'ActualDevices':sorted({s['Execution']['Device'] for s in steps}),'CpuFallbackCalls':sum(s['Execution']['CpuFallback'] for s in steps),'MeanWholeQueryMilliseconds':statistics.mean(o['EndToEndMilliseconds'] for o in observations),'MeanRecordedLlmMilliseconds':statistics.mean(sum(duration_ms(s['Execution']['TotalTime']) for s in o['Execution']['GenerationSteps'] if s['Execution']) if o['Execution'] else 0 for o in observations),'MeanRemainderMilliseconds':statistics.mean(o['EndToEndMilliseconds']-sum(duration_ms(s['Execution']['TotalTime']) for s in o['Execution']['GenerationSteps'] if s['Execution']) if o['Execution'] else o['EndToEndMilliseconds'] for o in observations),'MeanLoadMilliseconds':statistics.mean(s['Execution']['ModelLoadTime']['TotalMilliseconds'] if isinstance(s['Execution']['ModelLoadTime'],dict) else duration_ms(s['Execution']['ModelLoadTime']) for s in steps) if steps else None})
 def write(name,obj):(root/name).write_text(json.dumps(obj,ensure_ascii=False,indent=2),encoding='utf-8')
 result={'ObservationsBefore':60,'ObservationsAfter':60,'SuiteSha256':before['SuiteSha256'],'PdfSha256':before['FileSha256'],'SameSnapshotAndIndex':True,'SameModelsAndConfigurations':True,'AccuracyEligibleCases':sum(c['AccuracyEligible'] and c['ReviewStatus']=='Confirmed' for c in cases.values()),'ExcludedCases':[c['Id'] for c in cases.values() if not c['AccuracyEligible']],'PendingExpectedAnswers':[c['Id'] for c in cases.values() if c['ReviewStatus']=='PendingHumanReview'],'BeforeApprovalGeneration':before['ApprovalGeneration'],'AfterApprovalGeneration':after['ApprovalGeneration'],'Metrics':summaries,'Timings':timings,'ChangedPdfAnswers':sum(c['PdfQuotesChanged'] for c in changes),'ChangedRdfAnswers':sum(c['RdfQuotesChanged'] for c in changes),'ChangedIntegratedAnswers':sum(c['IntegratedQuotesChanged'] for c in changes),'DirectQuoteIntegrityFailures':sum(not c['QuoteInEvidence'] for c in claims_audit),'AdoptedSourceInspectionFailuresBefore':sum(len(o.get('SourceValidationFailures',{})) for o in before['Observations']),'AdoptedSourceInspectionFailuresAfter':sum(len(o.get('SourceValidationFailures',{})) for o in after['Observations']),'EvaluationScoringUnchanged':True,'IndependentHumanSemanticGradingPerformed':False,'ReasonerQualityOrCausalSpeedClaim':False,'Caution':'Whole three-card query timing; serial single repeats. After approval adds RDF intent/answer calls and integrity checks. Article50-covered Q01-Q05 remain excluded from gold accuracy. Current RDF answers use approved summaries, not a condition/date reasoning engine. CitationIntegrity is the unchanged scorer using adopted integrated evidence inspections; raw quote containment is supplementary only.'}
 result['RdfScopeDiagnostics']=[{'Phase':phase,'Configuration':config,'InArticle50ScopeAnswered':sum(x['RdfClaims']>0 and x['WithinApprovedArticle50Scope'] for x in scope if x['Phase']==phase and x['Configuration']==config),'OutsideArticle50ScopeAnswered':sum(x['RdfClaims']>0 and not x['WithinApprovedArticle50Scope'] for x in scope if x['Phase']==phase and x['Configuration']==config),'CoveredQuestionsStillExcludedFromAccuracy':True} for phase in ['before','after'] for config in configs]
 result['AnswerWarningCodes']=[{'Phase':phase,'Configuration':config,'Kind':kind,'Codes':{code:sum(any(w.split(':')[0]==code for w in context_answer(o['Execution'],kind)['Warnings']) for o in report['Observations'] if o['ConfigurationId']==config and o['Execution']) for code in sorted({w.split(':')[0] for o in report['Observations'] if o['ConfigurationId']==config and o['Execution'] for w in context_answer(o['Execution'],kind)['Warnings']})}} for phase,report in [('before',before),('after',after)] for config in configs for kind in ['Pdf','Rdf','Integrated']]
 write('comparison.json',result);write('source-claim-audit.json',claims_audit);write('non-document-exclusion-audit.json',non_document);write('rdf-coverage-audit.json',scope)
 with (root/'comparison-cases.csv').open('w',encoding='utf-8-sig',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(changes[0]));w.writeheader();w.writerows(changes)
 flat=[]
 for s in summaries:
  for phase,key in [('before','Before'),('after','After')]:
   m=s[key];flat.append({'Phase':phase,'Configuration':s['Configuration'],'Kind':s['Kind'],'FactCorrect':m['ConfirmedFactAccuracy']['Numerator'],'FactTotal':m['ConfirmedFactAccuracy']['Denominator'],'CitationValid':m['CitationIntegrity']['Numerator'],'CitationTotal':m['CitationIntegrity']['Denominator'],'Answered':m['AnswerRate']['Numerator'],'RelevantArticleCited':m['RelevantArticleCitationRate']['Numerator'],'Errors':m['Errors'],'Conflicts':m['ConflictCount'],'MeanWholeQueryMs':m['MeanMilliseconds']})
 with(root/'comparison-summary.csv').open('w',encoding='utf-8-sig',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(flat[0]));w.writeheader();w.writerows(flat)
 print(json.dumps({k:result[k] for k in ['ObservationsBefore','ObservationsAfter','ChangedPdfAnswers','ChangedRdfAnswers','ChangedIntegratedAnswers','DirectQuoteIntegrityFailures','AdoptedSourceInspectionFailuresBefore','AdoptedSourceInspectionFailuresAfter']}))

def duration_ms(s):
 if not s:return 0
 days=0
 if '.' in s.split(':')[0]:d,s=s.split('.',1);days=int(d)
 h,m,sec=s.split(':');return ((days*24+int(h))*3600+int(m)*60+float(sec))*1000

if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);compare(p.parse_args().root)

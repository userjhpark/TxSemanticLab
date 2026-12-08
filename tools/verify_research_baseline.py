from pathlib import Path
import argparse,hashlib,json,zipfile

def sha(path):
 h=hashlib.sha256()
 with Path(path).open('rb') as f:
  for block in iter(lambda:f.read(8*1024*1024),b''):h.update(block)
 return h.hexdigest()

def verify(root):
 root=Path(root).resolve();manifest=json.loads((root/'manifest.json').read_text('utf-8-sig'))
 assert sha(root/'manifest.json')==(root/'manifest.sha256').read_text().split()[0]
 assert (root/'COMPLETE').is_file()
 for entry in manifest['Files']:
  p=(root/entry['Path']).resolve();assert p.is_relative_to(root) and p.is_file()
  assert p.stat().st_size==entry['Bytes'] and sha(p)==entry['Sha256'],entry['Path']
 with zipfile.ZipFile(root/'source.zip') as z:
  for entry in json.loads((root/'source-files.json').read_text()):
   data=z.read(entry['Path']);assert len(data)==entry['Bytes'] and hashlib.sha256(data).hexdigest()==entry['Sha256']
 return manifest

def views(root,out):
 report=json.loads((root/'EvaluationRun/Data/Results/results.json').read_text('utf-8-sig'));rows=[]
 for obs in report['Observations']:
  e=obs['Execution'];assert e is not None
  final=e['Pdf']['Claims'];retentions=e.get('SourceConditionRetentions',[]);added=[]
  for operation in retentions:
   assert operation['Kind']=='Pdf'
   evidence=next(x for x in e['Pdf']['Evidence'] if x['Id']==operation['EvidenceId'])
   matches=[c for c in final if c['EvidenceId']==operation['EvidenceId'] and evidence['Content'][operation['SourceStart']:operation['SourceStart']+len(c['Quote'])]==c['Quote']]
   assert len(matches)==1;assert matches[0] not in added;added.append(matches[0])
  original=[c for c in final if c not in added]
  raw=list(dict.fromkeys(op['ModelSelection'] for op in retentions))
  assert len(raw)<=1
  if raw:assert len(json.loads(raw[0])['claims'])==len(original)
  rows.append({'CaseId':obs['CaseId'],'Configuration':obs['ConfigurationId'],'OriginalValidatedModelClaims':original,'RawSelectionJson':raw[0] if raw else None,'RawJsonAvailable':bool(raw),'FinalCodeRetainedClaims':final,'AddedClaims':added,'Operations':retentions,'CalculationResult':e.get('AnnualLeave'),'GeneralConversation':e.get('Conversation'),'SystemInformation':e.get('StructuredDate'),'ActualGenerationSteps':e['GenerationSteps']})
 out.mkdir(parents=True,exist_ok=True)
 (out/'paired-model-code-views.json').write_text(json.dumps({'Baseline':'Current context selection, including code narrowing; not pure unmodified RAG','Method':'Invert recorded additive source retentions; retain exact validated quotes. Raw JSON is absent for calls without logged retention. Not new inference.','ApprovalOrOntologyInferenceApplied':False,'Rows':rows},ensure_ascii=False,indent=2),encoding='utf-8')
 summary={'Observations':len(rows),'RowsWithCodeAdditions':sum(bool(r['AddedClaims']) for r in rows),'AddedClaims':sum(len(r['AddedClaims']) for r in rows),'RawJsonAvailableRows':sum(r['RawJsonAvailable'] for r in rows),'UnloggedRawJsonRows':sum(not r['RawJsonAvailable'] for r in rows),'RdfApprovedFacts':0,'CompanyRdfsOwlInferenceExecuted':False,'StoredRdfSummaries': [s for s in report['Summaries'] if s['Kind']=='Rdf'],'RdfQualityComparisonInterpretation':'No approved coverage; not a measured RDF inference capability score','ContextPolicy':'Current source-guided selectors, including annual basic/monthly/cap narrowing','PureRagCausalAblationExecuted':False,'NewInferenceCalls':0}
 (out/'baseline-layer-summary.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2),encoding='utf-8');return {k:v for k,v in summary.items() if k!='StoredRdfSummaries'}

if __name__=='__main__':
 parser=argparse.ArgumentParser();parser.add_argument('baseline',type=Path);parser.add_argument('--output',type=Path,required=True);a=parser.parse_args()
 assert a.baseline.resolve().is_relative_to(Path('Data').resolve()) and a.output.resolve().is_relative_to(Path('Data').resolve())
 m=verify(a.baseline);summary=views(a.baseline,a.output)
 result={'VerifiedFiles':len(m['Files']),'VerifiedSourceEntries':m['SourceEntries'],'VerifiedBytes':sum(f['Bytes'] for f in m['Files']),'ManifestSha256':sha(a.baseline/'manifest.json'),'PrivateDataLocalOnly':True,**summary}
 (a.output/'frozen-baseline-verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8');print(json.dumps(result,ensure_ascii=False,indent=2))

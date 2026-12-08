"""Synthetic tests for frozen-input comparison gates; no company data."""
import copy,hashlib,json,tempfile,unittest
from pathlib import Path
from compare_rdf_approval_runs import compare,duration_ms

class ApprovalComparisonTests(unittest.TestCase):
    def setUp(self):
        parent=Path('Data/verification/comparison-tool-tests');parent.mkdir(parents=True,exist_ok=True)
        self.temp=tempfile.TemporaryDirectory(dir=parent);self.root=Path(self.temp.name)
        cases=[{'Id':f'Q{i:02}','AccuracyEligible':6<=i<=15 and i!=14,'ReviewStatus':'PendingHumanReview' if i==14 else 'Confirmed','RelevantArticles':[50 if i<=5 else 45]} for i in range(1,16)]
        suite={'Cases':cases};raw=json.dumps(suite).encode();(self.root/'q01-q15.json').write_bytes(raw)
        card={'Claims':[],'Evidence':[],'Status':'NotFound','Warnings':[]}
        execution={'Pdf':card,'Rdf':card,'Integrated':card,'GenerationSteps':[{'Purpose':'PdfAnswer','Execution':{'Model':'Synthetic','Repository':'synthetic-only','Revision':'v1','ConfigurationHash':'f'*64,'Device':'Cpu','CpuFallback':False,'ModelLoadTime':'00:00:00.100','GenerationTime':'00:00:00.200','InputTokens':10,'GeneratedTokens':2,'TotalTime':'00:00:00.300'}}]}
        configs=[{'Id':f'c{i}'} for i in range(4)]
        observations=[{'ConfigurationId':c['Id'],'CaseId':q['Id'],'Repetition':1,'Execution':execution,'ErrorCode':None,'EndToEndMilliseconds':1,'SourceValidationFailures':{}} for c in configs for q in cases]
        summaries=[{'ConfigurationId':c['Id'],'Kind':k,'MeanMilliseconds':1,'ConfirmedFactAccuracy':{'Numerator':0,'Denominator':9},'CitationIntegrity':{'Numerator':0,'Denominator':0},'AnswerRate':{'Numerator':0,'Denominator':15},'RelevantArticleCitationRate':{'Numerator':0,'Denominator':15},'Errors':0,'ConflictCount':0} for c in configs for k in ['Pdf','Rdf','Integrated']]
        self.before={'Suite':suite,'SuiteSha256':hashlib.sha256(raw).hexdigest(),'FileSha256':'a'*64,'Configurations':configs,'DocumentId':'synthetic','SnapshotId':'synthetic','IndexGeneration':'synthetic','CorpusFingerprint':'synthetic','Repetitions':1,'ApprovalGeneration':'pending','Observations':observations,'Summaries':summaries}
        self.after=copy.deepcopy(self.before);self.after['ApprovalGeneration']='approved'
        self.write()
    def tearDown(self):self.temp.cleanup()
    def write(self):
        for name,value in [('before',self.before),('after',self.after)]:
            d=self.root/('evaluation-'+name);d.mkdir(exist_ok=True);(d/'results.json').write_text(json.dumps(value),encoding='utf-8');(d/'completed.json').write_text('{}')
    def test_same_inputs_preserve_excluded_and_pending_gold_and_time_units(self):
        compare(self.root);result=json.loads((self.root/'comparison.json').read_text('utf-8'));self.assertEqual(result['AccuracyEligibleCases'],9);self.assertEqual(result['PendingExpectedAnswers'],['Q14']);self.assertEqual(result['ObservationsAfter'],60);self.assertAlmostEqual(duration_ms('1.02:03:04.500'),93784500)
    def test_rejects_changed_gold_or_incomplete_matrix(self):
        self.after['Suite']['Cases'][0]['AccuracyEligible']=True;self.write()
        with self.assertRaises(ValueError):compare(self.root)
        self.after=copy.deepcopy(self.before);self.after['Observations'].pop();self.write()
        with self.assertRaises(ValueError):compare(self.root)
    def test_rejects_different_or_absent_actual_model_identity(self):
        self.after['Observations'][0]['Execution']['GenerationSteps'][0]['Execution']['Revision']='v2';self.write()
        with self.assertRaises(ValueError):compare(self.root)
        self.after=copy.deepcopy(self.before)
        for o in self.after['Observations']:o['Execution']['GenerationSteps']=[]
        self.write()
        with self.assertRaises(ValueError):compare(self.root)

if __name__=='__main__':unittest.main()

import copy,unittest
from compare_annual_approval_runs import validate_approval_boundary
class AnnualComparisonBoundaryTests(unittest.TestCase):
    def fixture(self):
        approval={'ApprovedRules':14,'CandidateRevision':3,'ContractVersion':2,'BeforeGeneration':'pending','AfterGeneration':'approved','DatasetId':'synthetic-annual'}
        before={'ApprovalGeneration':'pending','Observations':[{'Execution':{'Scope':{'DatasetId':'synthetic-annual'}}}]};after=copy.deepcopy(before);after['ApprovalGeneration']='approved'
        return before,after,approval
    def test_preserved_pending_vs_approved_scope_is_accepted(self):validate_approval_boundary(*self.fixture())
    def test_wrong_generation_or_revision_rejected(self):
        for name in ['generation','revision']:
            b,a,v=self.fixture()
            if name=='generation':a['ApprovalGeneration']='other'
            else:v['CandidateRevision']=2
            with self.subTest(name=name),self.assertRaises(ValueError):validate_approval_boundary(b,a,v)
    def test_cross_dataset_or_same_state_rejected(self):
        for name in ['scope','same-state']:
            b,a,v=self.fixture()
            if name=='scope':a['Observations'][0]['Execution']['Scope']['DatasetId']='other'
            else:a['ApprovalGeneration']='pending'
            with self.subTest(name=name),self.assertRaises(ValueError):validate_approval_boundary(b,a,v)
if __name__=='__main__':unittest.main()

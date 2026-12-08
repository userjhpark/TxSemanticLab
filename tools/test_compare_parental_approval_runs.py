import copy,unittest
from compare_parental_approval_runs import validate_approval_boundary
class ParentalComparisonBoundaryTests(unittest.TestCase):
    def fixture(self):
        approval={'ApprovedRules':15,'UnconfirmedItems':37,'BlockedApplicabilityRules':2,'BlockedAutomaticScopeRelations':0,'CandidateRevision':3,'ContractVersion':2,'BeforeGeneration':'pending','AfterGeneration':'approved','DatasetId':'synthetic-parental'}
        before={'ApprovalGeneration':'pending','Observations':[{'Execution':{'Scope':{'DatasetId':'synthetic-parental'}}}]};after=copy.deepcopy(before);after['ApprovalGeneration']='approved'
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
    def test_unresolved_items_and_scope_blocks_must_be_preserved(self):
        for field,value in [('UnconfirmedItems',0),('BlockedApplicabilityRules',0),('BlockedAutomaticScopeRelations',1)]:
            b,a,v=self.fixture();v[field]=value
            with self.subTest(field=field),self.assertRaises(ValueError):validate_approval_boundary(b,a,v)
if __name__=='__main__':unittest.main()

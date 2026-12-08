import copy
import unittest
from compare_parental_rule_selection_runs import validate_boundary


class ParentalSelectionComparisonBoundaryTests(unittest.TestCase):
    def fixture(self):
        approval = {'ApprovedRules':15,'UnconfirmedItems':37,'BlockedApplicabilityRules':2,'BlockedAutomaticScopeRelations':0,'CandidateRevision':3,'AfterGeneration':'approved','DatasetId':'synthetic'}
        before = {'ApprovalGeneration':'approved','Observations':[{'Execution':{'Scope':{'DatasetId':'synthetic'}}}]}
        return before, copy.deepcopy(before), approval

    def test_same_generation_accepted(self):
        validate_boundary(*self.fixture())

    def test_reapproval_or_pending_phase_rejected(self):
        for phase in [0, 1]:
            data = self.fixture();data[phase]['ApprovalGeneration']='other'
            with self.subTest(phase=phase), self.assertRaises(ValueError):validate_boundary(*data)

    def test_wrong_package_or_rule_count_rejected(self):
        for key, value in [('ApprovedRules',14),('CandidateRevision',2),('AfterGeneration','')]:
            data = self.fixture();data[2][key]=value
            with self.subTest(field=key), self.assertRaises(ValueError):validate_boundary(*data)

    def test_cross_dataset_rejected(self):
        data = self.fixture();data[1]['Observations'][0]['Execution']['Scope']['DatasetId']='other'
        with self.assertRaises(ValueError):validate_boundary(*data)


    def test_unresolved_scopes_cannot_disappear(self):
        for key,value in [('UnconfirmedItems',0),('BlockedApplicabilityRules',0),('BlockedAutomaticScopeRelations',1)]:
            data=self.fixture();data[2][key]=value
            with self.subTest(key=key), self.assertRaises(ValueError):validate_boundary(*data)

if __name__ == '__main__':unittest.main()

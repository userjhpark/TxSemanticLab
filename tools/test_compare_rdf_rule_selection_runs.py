import unittest
from compare_rdf_rule_selection_runs import validate_fixed_approval
class FixedApprovalTests(unittest.TestCase):
    def test_changed_approval_rejected(self):
        with self.assertRaises(ValueError):validate_fixed_approval({'ApprovalGeneration':'before'},{'ApprovalGeneration':'after'})
    def test_missing_approval_rejected(self):
        with self.assertRaises(ValueError):validate_fixed_approval({}, {})
    def test_same_approval_permitted(self):
        validate_fixed_approval({'ApprovalGeneration':'same'},{'ApprovalGeneration':'same'})
if __name__=='__main__':unittest.main()

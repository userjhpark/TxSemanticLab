import copy,unittest
from compare_approved_read_group_runs import validate_read_boundary


class ReadBoundaryTests(unittest.TestCase):
    def fixture(self):
        sources=[dict(DatasetId='article45-conditions-review-20261113',Generation='a',Rules=14),dict(DatasetId='article50-conditions-review-20261113',Generation='b',Rules=9),dict(DatasetId='article58-conditions-review-20261114',Generation='c',Rules=15)]
        proof=dict(Sources=sources,ReadFingerprint='read-group-sha256:synthetic')
        after=dict(FederatedApprovedRead=True,ApprovedSources=[dict(DatasetId=s['DatasetId'],GenerationId=s['Generation'],ApprovedRules=s['Rules']) for s in sources],ApprovalGeneration=proof['ReadFingerprint'])
        return dict(ApprovalGeneration='c'),after,proof
    def test_expansion_of_existing_original_approvals_is_accepted(self):
        self.assertEqual(3,len(validate_read_boundary(*self.fixture())))
    def test_any_changed_source_generation_is_rejected(self):
        b,a,p=self.fixture();a['ApprovedSources'][0]['GenerationId']='new-approval'
        with self.assertRaises(ValueError):validate_read_boundary(b,a,p)
    def test_foreign_or_missing_read_member_is_rejected(self):
        for action in ['add','drop']:
            b,a,p=self.fixture()
            if action=='add':a['ApprovedSources'].append(dict(DatasetId='foreign',GenerationId='x',ApprovedRules=1))
            else:a['ApprovedSources'].pop()
            with self.subTest(action=action),self.assertRaises(ValueError):validate_read_boundary(b,a,p)
    def test_different_rule_distribution_is_not_hidden_by_total38(self):
        b,a,p=self.fixture();a['ApprovedSources'][0]['ApprovedRules']=13;a['ApprovedSources'][1]['ApprovedRules']=10
        with self.assertRaises(ValueError):validate_read_boundary(b,a,p)
    def test_read_fingerprint_is_not_a_fabricated_approval_or_wrong_baseline(self):
        b,a,p=self.fixture();a['ApprovalGeneration']='c'
        with self.assertRaises(ValueError):validate_read_boundary(b,a,p)
        b,a,p=self.fixture();b['ApprovalGeneration']='not-original58'
        with self.assertRaises(ValueError):validate_read_boundary(b,a,p)


if __name__=='__main__':unittest.main()

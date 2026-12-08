import copy,unittest
from compare_q14_confirmation import validate_suite_delta

class GoldDeltaTests(unittest.TestCase):
    def fixture(self):
        b=dict(SchemaVersion=1,FileSha256='synthetic',Cases=[dict(Id=f'Q{i:02}',Question='same question '+str(i),Facts=[dict(Alternatives=['fixed phrase'])],ReviewStatus='PendingHumanReview' if i==14 else 'Confirmed',AccuracyEligible=i>5 and i!=14,Reviewer='original',ReviewNote='original',IndependentSourceText='original',AccuracyExclusionReason='pending' if i==14 else '') for i in range(1,16)])
        a=copy.deepcopy(b);a['Cases'][13].update(ReviewStatus='Confirmed',AccuracyEligible=True,Reviewer='explicit user',ReviewNote='only scoped confirmation',IndependentSourceText='same PDF restored text',AccuracyExclusionReason='');return b,a
    def test_only_authorized_review_delta_accepted(self):validate_suite_delta(*self.fixture())
    def test_literal_criterion_cannot_be_eased(self):
        b,a=self.fixture();a['Cases'][13]['Facts']=[dict(Alternatives=['easier'])]
        with self.assertRaises(ValueError):validate_suite_delta(b,a)
    def test_other_case_cannot_be_changed(self):
        b,a=self.fixture();a['Cases'][0]['AccuracyEligible']=True
        with self.assertRaises(ValueError):validate_suite_delta(b,a)
    def test_question_cannot_be_rewritten(self):
        b,a=self.fixture();a['Cases'][13]['Question']='changed'
        with self.assertRaises(ValueError):validate_suite_delta(b,a)
    def test_confirmation_must_have_reviewer_and_note(self):
        b,a=self.fixture();a['Cases'][13]['Reviewer']=''
        with self.assertRaises(ValueError):validate_suite_delta(b,a)
    def test_scope_cannot_expand_by_adding_unreviewed_flag(self):
        b,a=self.fixture();a['Cases'][13]['AutomaticallyApplySplit']=True
        with self.assertRaises(ValueError):validate_suite_delta(b,a)

if __name__=='__main__':unittest.main()

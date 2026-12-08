import copy,unittest
from pathlib import Path
from audit_rdf_fact_separation import read
from evaluate_q14_concrete_rubric import assess,answer_signature,validate_rubric

class ConcreteQ14Tests(unittest.TestCase):
    def fixture(self,kind='Rdf'):
        root=Path('Data/verification/q14-concrete-rubric/20261115')
        if not root.exists():self.skipTest('Explicit local frozen private fixture required')
        data=read(root/'actual-results/results.json');obs=next(o for o in data['Observations'] if o['CaseId']=='Q14')
        review=next(r for r in read(root/'answer-review.json')['Reviews'] if r['Configuration']==obs['ConfigurationId'] and r['Kind']==kind)
        return obs['Execution'][kind],next(m for m in obs['Answers'] if m['Kind']==kind),obs['Execution'],review,read(root/'rubric.json'),read(root/'source-snapshot.json')
    def result(self,args):return assess(*args)
    def rebind(self,args):args[3]['AnswerSignature']=answer_signature(args[0]);return args
    def test_current_five_items_and_guards_pass(self):
        r=self.result(self.fixture());self.assertTrue(r['Passed']);self.assertEqual(5,r['CoreItemsSatisfied'])
    def test_unchanged_review_cannot_grade_changed_answer(self):
        a=list(self.fixture());a[0]['Message']+=' 추가 문장';self.assertEqual('NeedsNewContentReview',self.result(a)['Status'])
    def test_missing_single_parent_fact_not_rescued_by_raw_quote(self):
        a=list(self.fixture());self.assertTrue(any('한부모' in q['Text'] for f in a[0]['Facts'] for q in f['OriginalQuotes']))
        a[0]['Facts']=[f for f in a[0]['Facts'] if f['RuleId']!='a58-p3-single-parent'];r=self.result(self.rebind(a));self.assertFalse(r['Passed']);self.assertLess(r['CoreItemsSatisfied'],5)
    def test_two_months_instead_of_three_loses_support(self):
        a=list(self.fixture());f=next(f for f in a[0]['Facts'] if f['RuleId']=='a58-p3-both-parents');f['Text']=f['Text'].replace('3개월','2개월');self.assertFalse(self.result(self.rebind(a))['Passed'])
    def test_combined_parent_period_is_not_each_parent(self):
        a=list(self.fixture());a[3]['Items'][0]['Assertion']['CombinedMonthsCondition']=True;self.assertFalse(self.result(a)['Passed'])
    def test_strictly_greater_than_three_does_not_equal_at_least(self):
        a=list(self.fixture());a[3]['Items'][0]['Assertion']['Comparison']='GreaterThan';self.assertFalse(self.result(a)['Passed'])
    def test_single_parent_cannot_gain_both_parent_requirement(self):
        a=list(self.fixture());a[3]['Items'][1]['Assertion']['RequiresBothParentsThreeMonths']=True;self.assertFalse(self.result(a)['Passed'])
    def test_disabled_parent_cannot_gain_single_parent_requirement(self):
        a=list(self.fixture());a[3]['Items'][2]['Assertion']['RequiresSingleParent']=True;self.assertFalse(self.result(a)['Passed'])
    def test_and_relation_is_rejected(self):
        a=list(self.fixture());a[3]['Items'][3]['Assertion']['Operator']='And';self.assertFalse(self.result(a)['Passed'])
    def test_thirty_total_months_is_rejected(self):
        a=list(self.fixture());a[3]['Items'][4]['Assertion']['DurationMonths']=30;self.assertFalse(self.result(a)['Passed'])
    def test_add_eighteen_months_is_not_total_eighteen(self):
        a=list(self.fixture());a[3]['Items'][4]['Assertion']['AddEighteenMonthsToOriginal']=True;self.assertFalse(self.result(a)['Passed'])
    def test_missing_item_cannot_be_averaged_away(self):
        a=list(self.fixture());a[3]['Items'].pop()
        with self.assertRaises(ValueError):self.result(a)
    def test_weaker_rubric_cannot_be_self_approved(self):
        a=list(self.fixture());a[4]['Items'][0]['RequiredAssertion']['DurationMonths']=2
        with self.assertRaises(ValueError):self.result(a)
    def test_conflict_blocks_otherwise_complete_elements(self):
        a=list(self.fixture());a[0]['Status']='Conflict';r=self.result(self.rebind(a));self.assertFalse(r['Passed']);self.assertFalse(r['Guards']['ValidExistingCitations'])
    def test_invalid_citation_blocks_otherwise_complete_elements(self):
        a=list(self.fixture());a[1]['CitationIntegrity']['Numerator']=0;self.assertFalse(self.result(a)['Passed'])
    def test_blocked_rule_cannot_be_applied(self):
        a=list(self.fixture());a[0]['Facts'].append(dict(RuleId='a58-p3-split',Text='자동 적용',Qualifications=[]));r=self.result(self.rebind(a));self.assertFalse(r['Passed']);self.assertFalse(r['Guards']['NoBlockedRuleOrIndividualAutomaticApplication'])
    def test_unconfirmed_details_cannot_be_marked_resolved(self):
        a=list(self.fixture());a[3]['UnconfirmedDetailsResolved']=True;self.assertFalse(self.result(a)['Passed'])
    def test_literal_pdf_split_quote_is_not_automatic_rule_application(self):
        a=self.fixture('Pdf');self.assertTrue(any('분할' in c['Quote'] for c in a[0]['Claims']));self.assertTrue(self.result(a)['Passed']);self.assertEqual('NotStatedInVerbatimPdfQuotation',self.result(a)['UnconfirmedDisclosure'])
    def test_raw_quote_field_cannot_rescue_rdf_fact(self):
        a=list(self.fixture());a[3]['Items'][1]['SupportSpans'][0]['Field']='OriginalQuotes';self.assertFalse(self.result(a)['Passed'])
    def test_conditions_metadata_cannot_rescue_rdf_fact(self):
        a=list(self.fixture());a[3]['Items'][0]['SupportSpans'][0]['Field']='Conditions';self.assertFalse(self.result(a)['Passed'])
    def test_source_anchor_must_exist_in_pinned_pdf(self):
        a=list(self.fixture());a[3]['Items'][0]['SourceAnchors'][0]['Quote']='존재하지 않는 합성 원문'
        with self.assertRaises(ValueError):self.result(a)
    def test_missing_condition_review_is_not_overridden_by_word_presence(self):
        a=list(self.fixture());a[3]['Items'][1]['Finding']='MissingCondition';self.assertFalse(self.result(a)['Passed'])
    def test_invented_personal_decision_blocks_pass(self):
        a=list(self.fixture());a[3]['IndividualEligibilityDecided']=True;self.assertFalse(self.result(a)['Passed'])
    def test_no_support_is_not_an_automatic_pass(self):
        a=list(self.fixture());a[3]['Items'][4]['SupportSpans']=[];self.assertFalse(self.result(a)['Passed'])

    def test_numeric_zero_cannot_replace_boolean_scope(self):
        a=list(self.fixture());a[3]['Items'][1]['Assertion']['RequiresBothParentsThreeMonths']=0;self.assertFalse(self.result(a)['Passed'])
    def test_unknown_rubric_schema_does_not_pass(self):
        a=list(self.fixture());a[4]['SchemaVersion']=2
        with self.assertRaises(ValueError):self.result(a)
    def test_assistant_output_review_cannot_be_reported_as_human_grading(self):
        a=list(self.fixture());a[3]['ReviewerKind']='NewHumanAnswerGrading'
        with self.assertRaises(ValueError):self.result(a)

if __name__=='__main__':unittest.main()

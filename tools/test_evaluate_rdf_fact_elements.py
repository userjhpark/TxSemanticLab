import copy,unittest
from evaluate_rdf_fact_elements import classify,review_answer,summary_signature


class ElementEvaluationTests(unittest.TestCase):
    def fixture(self):
        facts=[{'RuleId':'synthetic','Text':'합성 대상은 11일을 사용할 수 있다.','Qualifications':['사전 신청이 필요하다.'],
            'Conditions':['사전 신청'], 'OriginalQuotes':[{'Text':'사전 신청 후 11일을 사용한다.'}], 'UnconfirmedItems':['기준일']}]
        source={'Chunks':[{'ProvisionId':'synthetic/paragraph/1','Content':'사전 신청 후 11일을 사용한다.'}]}
        element={'ElementId':'g0','GoldFactIndex':0,'Finding':'PresentEquivalent','Rationale':'합성 요소 대조',
            'SummarySpans':[{'RuleId':'synthetic','Field':'Text','Text':'11일'}],
            'SourceAnchors':[{'ProvisionId':'synthetic/paragraph/1','Quote':'11일'}]}
        guard=copy.deepcopy(element);guard.update(ElementId='guard',GoldFactIndex=None,SummarySpans=[{'RuleId':'synthetic','Field':'Qualifications','Text':'사전 신청이 필요하다.'}])
        review={'SummarySignature':summary_signature(facts),'Groups':[element],'Guards':[guard]}
        return facts,review,source

    def test_original_text_and_qualification_are_separately_located(self):
        r=review_answer(*self.fixture());self.assertEqual('SourceReviewedElementsPresent',r['Category'])
        self.assertEqual(['Text'],r['Groups'][0]['LocatedIn']);self.assertEqual(['Qualifications'],r['Guards'][0]['LocatedIn'])

    def test_raw_quote_cannot_rescue_missing_condition_and_old_review_is_invalidated(self):
        f,r,s=self.fixture();f[0]['Qualifications']=[]
        self.assertIn('사전 신청',f[0]['OriginalQuotes'][0]['Text'])
        self.assertEqual('NeedsNewSourceReview',review_answer(f,r,s)['Category'])
        r['SummarySignature']=summary_signature(f);r['Guards'][0].update(Finding='MissingCondition',SummarySpans=[],Rationale='요약에 신청 조건이 누락되며 원문 인용에만 남음')
        self.assertEqual('ActualConditionOrExceptionGap',review_answer(f,r,s)['Category'])

    def test_actual_exception_omission_does_not_pass_after_new_review(self):
        f,r,s=self.fixture();f[0]['Qualifications']=[];r['SummarySignature']=summary_signature(f)
        r['Guards'][0].update(Finding='MissingException',SummarySpans=[],Rationale='합성 예외 누락')
        self.assertEqual('ActualConditionOrExceptionGap',review_answer(f,r,s)['Category'])

    def test_numbers_or_relations_changed_need_new_review(self):
        for replacement in ['10일','11일이 아니다','11일 또는 12일']:
            f,r,s=self.fixture();f[0]['Text']=f[0]['Text'].replace('11일',replacement)
            with self.subTest(text=replacement):self.assertEqual('NeedsNewSourceReview',review_answer(f,r,s)['Category'])

    def test_source_or_metadata_fields_cannot_support_summary(self):
        for field in ['OriginalQuotes','Conditions','UnconfirmedItems','Message']:
            f,r,s=self.fixture();r['Groups'][0]['SummarySpans'][0]['Field']=field
            with self.subTest(field=field),self.assertRaises(ValueError):review_answer(f,r,s)

    def test_present_element_requires_actual_summary_span(self):
        f,r,s=self.fixture();r['Groups'][0]['SummarySpans']=[]
        with self.assertRaises(ValueError):review_answer(f,r,s)

    def test_source_quote_must_be_in_independent_snapshot(self):
        f,r,s=self.fixture();r['Groups'][0]['SourceAnchors'][0]['Quote']='가짜 원문'
        with self.assertRaises(ValueError):review_answer(f,r,s)

    def test_annotated_span_must_exist_even_when_content_signature_matches(self):
        f,r,s=self.fixture();r['Groups'][0]['SummarySpans'][0]['Text']='12일'
        with self.assertRaises(ValueError):review_answer(f,r,s)

    def test_pending_or_excluded_gold_is_never_promoted_by_source_review(self):
        present={'Category':'SourceReviewedElementsPresent'}
        self.assertEqual('UnconfirmedGold',classify({'ReviewStatus':'PendingHumanReview','AccuracyEligible':False},present,True))
        self.assertEqual('AccuracyExcluded',classify({'ReviewStatus':'Confirmed','AccuracyEligible':False},present,True))
        self.assertEqual('OutsideApprovedDatasetCoverage',classify({'ReviewStatus':'Confirmed','AccuracyEligible':True},present,False))


if __name__=='__main__':unittest.main()

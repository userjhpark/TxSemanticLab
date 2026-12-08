import copy,unittest
from rereview_rdf_subject_elements import assess
from evaluate_rdf_fact_elements import summary_signature

class ReviewBoundaryTests(unittest.TestCase):
    def fixture(self):
        case=dict(Id='Q09',Facts=[dict(Alternatives=['unchanged required phrase'])],ReviewStatus='Confirmed',AccuracyEligible=True)
        facts=[dict(RuleId='synthetic',Text='합성 휴가: 상한은 25일이다.',Qualifications=['조건을 유지한다.'],Conditions=['메타 조건'],OriginalQuotes=[dict(Text='원문만 존재')])]
        snapshot=dict(Chunks=[dict(ProvisionId='synthetic/article/1',Content='합성 휴가: 상한은 25일이다. 조건을 유지한다.')])
        g=dict(GoldFactIndex=0,Finding='PresentEquivalent',Rationale='원문과 본문을 직접 대조한 합성 검토',SummarySpans=[dict(RuleId='synthetic',Field='Text',Text='상한은 25일이다.')],SourceAnchors=[dict(ProvisionId='synthetic/article/1',Quote='상한은 25일이다.')])
        review=dict(OriginalGoldGroups=copy.deepcopy(case['Facts']),SummarySignature=summary_signature(facts),Groups=[g],Guards=[])
        return case,facts,review,snapshot
    def test_only_current_content_bound_review_is_accepted(self):
        self.assertEqual('SourceReviewedElementsPresent',assess(*self.fixture())[0])
    def test_changed_title_needs_fresh_review(self):
        c,f,r,s=self.fixture();f[0]['Text']='새 제목: '+f[0]['Text']
        self.assertEqual('NeedsNewSourceReview',assess(c,f,r,s)[0])
    def test_actual_exception_gap_remains_a_gap(self):
        c,f,r,s=self.fixture();r['Groups'][0].update(Finding='MissingException',SummarySpans=[])
        self.assertEqual('ActualConditionOrExceptionGap',assess(c,f,r,s)[0])
    def test_raw_quote_cannot_rescue_fact(self):
        c,f,r,s=self.fixture();r['Groups'][0]['SummarySpans'][0]['Field']='OriginalQuotes'
        with self.assertRaises(ValueError):assess(c,f,r,s)
    def test_condition_label_cannot_rescue_fact(self):
        c,f,r,s=self.fixture();r['Groups'][0]['SummarySpans'][0]['Field']='Conditions'
        with self.assertRaises(ValueError):assess(c,f,r,s)
    def test_missing_factual_text_cannot_be_assumed_from_source(self):
        c,f,r,s=self.fixture();r['Groups'][0]['SummarySpans'][0]['Text']='원문만 존재'
        with self.assertRaises(ValueError):assess(c,f,r,s)
    def test_original_gold_cannot_be_rewritten(self):
        c,f,r,s=self.fixture();r['OriginalGoldGroups'][0]['Alternatives']=['easier alias']
        with self.assertRaises(ValueError):assess(c,f,r,s)
    def test_pending_gold_remains_pending(self):
        c,f,r,s=self.fixture();c.update(Id='Q14',ReviewStatus='PendingHumanReview',AccuracyEligible=False)
        self.assertEqual('UnconfirmedGold',assess(c,f,r,s)[0])
    def test_pdf_notice_exclusion_is_preserved(self):
        c,f,r,s=self.fixture();c.update(Id='Q01',AccuracyEligible=False)
        self.assertEqual('AccuracyExcluded',assess(c,f,r,s)[0])
    def test_invented_source_anchor_is_rejected(self):
        c,f,r,s=self.fixture();r['Groups'][0]['SourceAnchors'][0]['Quote']='not in pinned PDF'
        with self.assertRaises(ValueError):assess(c,f,r,s)

if __name__=='__main__':unittest.main()

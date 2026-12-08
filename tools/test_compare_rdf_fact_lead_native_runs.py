import unittest
from compare_rdf_fact_lead_native_runs import critical_lead_visible


class CriticalLeadTests(unittest.TestCase):
    def test_qualification_or_raw_quote_never_counts_as_first_sentence(self):
        facts=[dict(RuleId=r,Text='본문',Qualifications=['또는 관계'],OriginalQuotes=[dict(Text='또는 관계')]) for r in ['a58-p1-child-age','a58-p1-child-grade']]
        self.assertFalse(critical_lead_visible('Q11',facts))

    def test_both_age_and_grade_leads_required(self):
        f=dict(RuleId='a58-p1-child-age',Text='학년과는 또는 관계')
        self.assertFalse(critical_lead_visible('Q11',[]));self.assertFalse(critical_lead_visible('Q11',[f]))
        self.assertTrue(critical_lead_visible('Q11',[f,dict(RuleId='a58-p1-child-grade',Text='나이와는 또는 관계')]))

    def test_nonban_must_be_in_tenure_exception_lead(self):
        self.assertFalse(critical_lead_visible('Q12',[dict(RuleId='a58-p1-tenure-exception',Text='의무 예외',Qualifications=['자동 금지로 바꾸지 않는다'])]))
        self.assertTrue(critical_lead_visible('Q12',[dict(RuleId='a58-p1-tenure-exception',Text='의무 예외(자동 금지로 바꾸지 않는다).')]))

    def test_unrelated_fact_cannot_supply_missing_explanation(self):
        self.assertFalse(critical_lead_visible('Q12',[dict(RuleId='other',Text='자동 금지로 바꾸지 않는다')]))

    def test_no_automatic_target_promotion_for_other_questions(self):
        self.assertFalse(critical_lead_visible('Q14',[dict(RuleId='a58-p1-tenure-exception',Text='자동 금지로 바꾸지 않는다')]))


if __name__=='__main__':unittest.main()

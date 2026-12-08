import unittest
from audit_answer_completeness import audit, literal, norm, source_quantities


class SourceCoverageTests(unittest.TestCase):
    def run_audit(self, quote, *, failures=None, page=1, provision='main/article/71'):
        source = '① 80% 이상이면 15일이다. 또는 별도 조건이다.\n② 80% 미만이면 15일이다.'
        end = source.index('\n')
        case = dict(Id='synthetic', IndependentSourceText=source, RelevantArticles=[71], PhysicalPages=[1],
                    Facts=[dict(Alternatives=['80% 이상']), dict(Alternatives=['15일'])])
        report = dict(Suite=dict(Cases=[case]), Configurations=[dict(Id='cpu')], Observations=[dict(
            CaseId='synthetic', ConfigurationId='cpu', Repetition=1, SourceValidationFailures=failures or {},
            Execution=dict(Pdf=dict(Status='Partial', Claims=[dict(EvidenceId='P01', Quote=quote)],
                Evidence=[dict(Id='P01', Content=source, Source=dict(ProvisionId=provision, PageStart=page, PageEnd=page))])))])
        criteria = dict(Cases=[dict(CaseId='synthetic', Start=0, End=end, Interpretation='Synthetic')])
        return audit(report, criteria)['Rows'][0]

    def test_quantity_boundaries_and_comparison_operators_are_not_normalized_away(self):
        self.assertFalse(literal(norm('15일'), '5일'))
        self.assertFalse(literal(norm('11년'), '1년'))
        self.assertFalse(literal(norm('80% 미만'), '80% 이상'))
        self.assertFalse(literal(norm('80퍼센트 이상'), '80% 이상'))

    def test_unit_split_across_physical_lines_is_still_a_quantity_without_glyph_repair(self):
        self.assertEqual(['2개월', '17일', '81퍼섺트'], source_quantities('2개\n월 개근 시 17일, 81퍼섺트 이상'))

    def test_exact_full_span_and_whitespace_only_normalization(self):
        result = self.run_audit('① 80% 이상이면 15일이다. 또는 별도 조건이다.')
        self.assertTrue(result['ApplicableSourceSpanCovered'])
        self.assertIsNone(result['HumanSemanticAccuracy'])
        self.assertFalse(result['HumanConfirmation'])

    def test_matching_quantities_from_another_clause_do_not_cover_the_applicable_rule(self):
        result = self.run_audit('② 80% 미만이면 15일이다.')
        self.assertTrue(result['SourceQuantitiesAllPresent'])
        self.assertFalse(result['ApplicableSourceSpanCovered'])
        self.assertFalse(result['LiteralElements'][0]['LiteralInAnswer'])

    def test_missing_scope_fabricated_quote_or_invalid_source_never_covers_full_rule(self):
        for quote, kwargs in [('15일이다.', {}), ('① 80% 이상이면 15일이다. 그리고 별도 조건이다.', {}),
                              ('① 80% 이상이면 15일이다. 또는 별도 조건이다.', {'failures': {'P01': 'Stale'}}),
                              ('① 80% 이상이면 15일이다. 또는 별도 조건이다.', {'page': 2}),
                              ('① 80% 이상이면 15일이다. 또는 별도 조건이다.', {'provision': 'supplement/article/71'})]:
            with self.subTest(quote=quote, kwargs=kwargs):
                self.assertFalse(self.run_audit(quote, **kwargs)['ApplicableSourceSpanCovered'])


if __name__ == '__main__':
    unittest.main()

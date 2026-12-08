import unittest
from compare_json_selection_runs import extra_metrics


class OutputFormatMetricsTests(unittest.TestCase):
    def test_rejected_format_and_citation_errors_are_separate_from_valid_claims(self):
        answer = dict(Answered=False, Status='Error', RelevantArticleCited=False,
                      CitationIntegrity=dict(Numerator=0, Denominator=0),
                      QuoteIntegrity=dict(Numerator=0, Denominator=0), ExpectedFactMatch=None)
        report = dict(Observations=[dict(ConfigurationId='synthetic', Answers=[dict(Kind='Pdf', **answer)],
            EndToEndMilliseconds=10, ErrorCode=None, ArticleRecallAt5=1,
            Execution=dict(Pdf=dict(Warnings=['InvalidAnswerJson','InvalidPassageId']), Rdf=dict(Claims=[]),
                           GenerationSteps=[dict(Purpose='PdfAnswer', Execution=dict(ExecutionProvider='CPUExecutionProvider', ResponseFormat='JsonSchema'))]))])
        result = extra_metrics(report, 'synthetic')
        self.assertEqual(1, result['OutputFormatErrors'])
        self.assertEqual(1, result['CitationValidationErrors'])
        self.assertEqual(0, result['CitationTotal'])
        self.assertEqual(['JsonSchema'], result['ResponseFormats'])
        self.assertEqual(1, result['PdfError'])


if __name__ == '__main__': unittest.main()

using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Evaluation;

public static class EvaluationScoring
{
    public static void Validate(EvaluationSuite suite)
    {
        if (suite.SchemaVersion != 1 || !Regex.IsMatch(suite.FileSha256, "^[a-fA-F0-9]{64}$") ||
            suite.Cases.Length != 15 || !suite.Cases.Select(c => c.Id).Order().SequenceEqual(Enumerable.Range(1, 15).Select(i => $"Q{i:00}")))
            throw new ArgumentException("Expected Q01–Q15 exactly once and a pinned PDF hash.");
        foreach (var c in suite.Cases)
        {
            if (!Enum.IsDefined(c.ReviewStatus) || string.IsNullOrWhiteSpace(c.Question) || string.IsNullOrWhiteSpace(c.SearchQuery) ||
                c.RelevantArticles.Any(n => n < 1) || c.PhysicalPages.Any(n => n < 1) ||
                c.Facts.Any(f => f.Alternatives.Length == 0 || f.Alternatives.Any(string.IsNullOrWhiteSpace)))
                throw new ArgumentException("Invalid evaluation case.");
            if (c.ReviewStatus == ExpectedReviewStatus.Confirmed && (string.IsNullOrWhiteSpace(c.Reviewer) ||
                string.IsNullOrWhiteSpace(c.ReviewNote) || c.ExpectedAnswerable && (c.Facts.Length == 0 || c.RelevantArticles.Length == 0 || c.PhysicalPages.Length == 0 || string.IsNullOrWhiteSpace(c.IndependentSourceText))))
                throw new ArgumentException("Confirmed expectations require a reviewer, rationale and grounded facts/pages.");
        }
    }

    public static AnswerMeasurement Measure(EvaluationCase expected, QueryAnswer answer, IReadOnlySet<string> validatedIds)
    {
        var valid = 0; var quoted = 0;
        foreach (var claim in answer.Claims)
        {
            var candidates = answer.Evidence.Where(e => e.Id == claim.EvidenceId).ToArray();
            var evidence = candidates.Length == 1 ? candidates[0] : null;
            var hasQuote = evidence is not null && !string.IsNullOrWhiteSpace(claim.Quote) && evidence.Content.Contains(claim.Quote, StringComparison.Ordinal);
            if (hasQuote) quoted++;
            var correctKind = evidence is not null && (answer.Kind == AnswerKind.Integrated ||
                (answer.Kind == AnswerKind.Pdf ? evidence.RdfSource is null && evidence.Id.StartsWith('P') : evidence.RdfSource is not null && evidence.Id.StartsWith('R')));
            if (hasQuote && correctKind && validatedIds.Contains(claim.EvidenceId)) valid++;
        }
        var answered = answer.Claims.Count > 0;
        var successful = answer.Status is EvidenceStatus.Supported or EvidenceStatus.Partial;
        var eligible = expected.ReviewStatus == ExpectedReviewStatus.Confirmed && expected.AccuracyEligible;
        var complete = answered && successful && valid == answer.Claims.Count;
        var text = Normalize(string.Join(" ", answer.Claims.Select(c => c.Quote)));
        var relevant = answer.Claims.Any(c => validatedIds.Contains(c.EvidenceId) && answer.Evidence.Any(e => e.Id == c.EvidenceId &&
            expected.RelevantArticles.Any(n => Regex.IsMatch(e.Source.ProvisionId, $@"(?:^|/)main/article/{n}(?:/|$)")) &&
            expected.PhysicalPages.Any(p => p >= e.Source.PageStart && p <= e.Source.PageEnd)));
        var factMatch = expected.ExpectedAnswerable ? complete && relevant && expected.Facts.All(f => f.Alternatives.Any(a => FactPresent(text, a)))
            : !answered && answer.Status == EvidenceStatus.NotFound;
        return new(answer.Kind, answer.Status, answered, new(valid, answer.Claims.Count), new(quoted, answer.Claims.Count),
            eligible ? factMatch : null, eligible ? (expected.ExpectedAnswerable ? complete : !answered && answer.Status == EvidenceStatus.NotFound) : null,
            relevant, expected.ReviewStatus.ToString());
    }
    private static string Normalize(string s) => Regex.Replace(s.Normalize(), @"\s+", "").ToUpperInvariant();
    private static bool FactPresent(string normalizedText, string alternative)
    {
        var phrase = Normalize(alternative);
        var left = char.IsAsciiDigit(phrase[0]) ? "(?<![0-9])" : "";
        var right = char.IsAsciiDigit(phrase[^1]) ? "(?![0-9])" : "";
        return Regex.IsMatch(normalizedText, left + Regex.Escape(phrase) + right);
    }

    public static EvaluationSummary[] Summarize(IEnumerable<EvaluationObservation> observations) => observations
        .GroupBy(o => o.ConfigurationId).SelectMany(group => Enum.GetValues<AnswerKind>().Select(kind =>
        {
            var all = group.ToArray(); var answers = all.SelectMany(o => o.Answers).Where(a => a.Kind == kind).ToArray();
            var facts = answers.Where(a => a.ExpectedFactMatch.HasValue).ToArray();
            var availability = answers.Where(a => a.ExpectedAnswerabilityMatch.HasValue).ToArray();
            var times = all.Where(o => o.ErrorCode is null).Select(o => o.EndToEndMilliseconds).Order().ToArray();
            var recall = all.Where(o => o.ArticleRecallAt5.HasValue).Select(o => o.ArticleRecallAt5!.Value).ToArray();
            return new EvaluationSummary(group.Key, kind, all.Length, all.Count(o => o.ErrorCode is not null || o.Answers.Any(a => a.Kind == kind && a.Status == EvidenceStatus.Error)),
                new(facts.Count(a => a.ExpectedFactMatch == true), facts.Length),
                new(availability.Count(a => a.ExpectedAnswerabilityMatch == true), availability.Length),
                new(answers.Sum(a => a.CitationIntegrity.Numerator), answers.Sum(a => a.CitationIntegrity.Denominator)),
                new(answers.Sum(a => a.QuoteIntegrity.Numerator), answers.Sum(a => a.QuoteIntegrity.Denominator)),
                new(answers.Count(a => a.Answered), all.Length), new(answers.Count(a => a.RelevantArticleCited), all.Length),
                answers.Count(a => a.Status == EvidenceStatus.Conflict), answers.Count(a => a.Status == EvidenceStatus.NotFound),
                recall.Length == 0 ? null : recall.Average(), times.Length == 0 ? null : times.Average(),
                times.Length == 0 ? null : (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2,
                times.Length == 0 ? null : times[(int)Math.Ceiling(times.Length * .95) - 1]);
        })).ToArray();
}

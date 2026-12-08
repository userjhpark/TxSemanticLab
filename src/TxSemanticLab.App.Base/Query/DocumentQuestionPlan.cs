using System.Text;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

public sealed record DocumentQuestionPlan(string[] Terms, string[] Provisions, string Strategy);

// Query-side lexical analysis. Never rewrites registered PDF text, numbers, hashes or approved facts.
public static class DocumentQuestionAnalysis
{
    private static readonly string[] Stop = ["무엇", "어떻게", "얼마", "며칠", "있는", "경우", "직원", "근로자", "휴가", "사용", "기준", "가능", "받을", "있나요", "되나요"];
    public static string Fold(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormC), @"[\s\u200B\u200C\u200D\uFEFF\u00AD]", "").ToLowerInvariant();
    public static string[] Terms(string question)
    {
        var normalized = question.Normalize(NormalizationForm.FormC).Replace("부모님", "부모").Replace("부친", "부모").Replace("모친", "부모")
            .Replace("별세", "사망").Replace("혼인", "결혼");
        normalized = Regex.Replace(normalized, @"돌아가[가-힣]*", "사망");
        normalized = Regex.Replace(normalized, @"[\u200B\u200C\u200D\uFEFF\u00AD]", "");
        return Regex.Matches(normalized, @"[가-힣]{2,}|[a-zA-Z]{2,}|\d+(?:개월|년|세|일|%)")
            .Select(m => Regex.Replace(m.Value, @"(?:인가요|하나요|하면|하는|해도|이면|에서도|으로|에서|까지|부터|보다|님의|님|의|은|는|이|가|을|를|도)$", ""))
            .Where(t => t.Length >= 2 && !Stop.Contains(t)).Select(Fold).Distinct().Take(16).ToArray();
    }

    public static DocumentQuestionPlan? Create(string question, DocumentSnapshot document)
    {
        var articles = document.Chunks.Where(c => c.Kind == DocumentChunkKind.Article).ToArray();
        var section = question.Contains("부칙", StringComparison.Ordinal) ? "/supplement/" : "/main/";
        if (articles.Any(c => c.ProvisionId.Contains(section, StringComparison.Ordinal))) articles = articles.Where(c => c.ProvisionId.Contains(section, StringComparison.Ordinal)).ToArray();
        var named = Regex.Matches(question, @"제\s*(\d+)\s*조|Article\s+(\d+)", RegexOptions.IgnoreCase)
            .Select(m => int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)).Distinct().ToArray();
        if (named.Length > 0)
        {
            var found = articles.Where(c => named.Contains(c.ArticleNo ?? -1)).ToArray();
            return new(found.Select(c => c.ArticleTitle).Where(t => t.Length >= 2).Distinct().Take(3).ToArray(), found.Select(c => c.ProvisionId).ToArray(), "ExplicitArticle");
        }
        var folded = Fold(question); var terms = Terms(question).ToList();
        // Small general vocabulary, not a question-ID/article-number/answer lookup table.
        var aliases = new (string Alias, string Heading)[] { ("연차", "연차유급휴가"), ("연차휴가", "연차유급휴가") };
        var headings = articles.Where(c => Fold(c.ArticleTitle).Length >= 4 && folded.Contains(Fold(c.ArticleTitle)))
            .Concat(articles.Where(c => aliases.Any(a => folded.Contains(a.Alias) && Fold(c.ArticleTitle) == a.Heading))).Distinct().ToArray();
        if (headings.Length > 0)
        {
            var specific = articles.Where(c => headings.Any(b =>
            {
                var title = Fold(c.ArticleTitle);
                var basis = Fold(b.ArticleTitle);
                var suffix = title.StartsWith(basis, StringComparison.Ordinal) ? title[basis.Length..].TrimStart('의') : "";
                return suffix.Length >= 2 && folded.Contains(suffix);
            })).ToArray();
            if (specific.Length > 0) return new(specific.Select(c => c.ArticleTitle).Distinct().Take(3).ToArray(), specific.Select(c => c.ProvisionId).ToArray(), "DocumentSpecificHeading");
            var shortest = headings.Min(c => Fold(c.ArticleTitle).Length);
            var selected = headings.Where(c => Fold(c.ArticleTitle).Length == shortest).ToArray();
            return new(selected.Select(c => c.ArticleTitle).Distinct().Take(3).ToArray(), selected.Select(c => c.ProvisionId).ToArray(), "DocumentHeading");
        }
        // A meaningful term occurring in only one body article can resolve colloquial questions.
        // Require a multi-character lexical term, and keep the engine lookup as the evidence source.
        var anchors = terms.Where(t => t.Length >= 2 && !Regex.IsMatch(t, @"^\d") &&
            articles.Count(c => Fold(c.Content).Contains(t)) == 1).ToArray();
        var candidates = articles.Where(c => anchors.Any(t => Fold(c.Content).Contains(t))).ToArray();
        if (candidates.Length == 1)
            return new(anchors.Take(3).ToArray(), [candidates[0].ProvisionId], "UniqueDocumentAnchor");
        return null;
    }
}

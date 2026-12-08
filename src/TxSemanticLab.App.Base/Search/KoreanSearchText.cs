using System.Text;
using System.Text.RegularExpressions;

namespace TxSemanticLab.App.Base.Search;

/// <summary>One lexical profile shared by both engines; not a Korean morphological analyzer.</summary>
public static class KoreanSearchText
{
    public const string Profile = "ko-bigram-nfc-spacefold-v1;AND;article-context;top5";

    public static string IndexTokens(string content)
    {
        // Fold Korean spacing only for matching. Original stored text is never rewritten.
        var folded = Regex.Replace(content.Normalize(NormalizationForm.FormC).ToLowerInvariant(),
            @"(?<=[가-힣])\s+(?=[가-힣])", "");
        return string.Join(" ", Tokens(folded));
    }

    public static IReadOnlyList<string> QueryTokens(string question)
    {
        if (question.Length > 256) throw new SearchIndexException("QueryTooLong", "검색어는 256자 이내로 입력하세요.");
        // Query whitespace separates AND clauses; it does not require cross-word adjacency.
        var tokens = Tokens(question.Normalize(NormalizationForm.FormC).ToLowerInvariant()).Distinct().ToArray();
        if (tokens.Length == 0) throw new SearchIndexException("NoQueryTokens", "두 글자 이상의 한글 또는 영문·숫자 검색어가 필요합니다.");
        if (tokens.Length > 128) throw new SearchIndexException("TooManyTerms", "검색어의 토큰 수가 너무 많습니다.");
        return tokens;
    }

    private static IEnumerable<string> Tokens(string text)
    {
        foreach (Match match in Regex.Matches(text, @"[가-힣]+|[a-z0-9]+"))
        {
            var word = match.Value;
            if (word[0] is >= '가' and <= '힣')
            {
                for (var i = 0; i + 1 < word.Length; i++) yield return Encode("k", word.Substring(i, 2));
            }
            else yield return Encode("w", word);
        }
    }

    private static string Encode(string prefix, string value) => prefix + Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
}

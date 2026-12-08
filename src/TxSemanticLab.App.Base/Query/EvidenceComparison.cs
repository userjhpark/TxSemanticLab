using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

public static class EvidenceComparison
{
    public static EvidenceAgreement Compare(QueryAnswer pdf, QueryAnswer rdf)
    {
        if (pdf.Claims.Count == 0 || rdf.Claims.Count == 0) return EvidenceAgreement.NotCompared;
        bool SameSource(Evidence a, Evidence b) => a.Source.DocumentId == b.Source.DocumentId &&
            a.Source.Revision == b.Source.Revision && a.Source.ProvisionId == b.Source.ProvisionId;
        foreach (var r in rdf.Evidence)
        foreach (var p in pdf.Evidence.Where(p => SameSource(p, r)))
        foreach (var sentence in Sentences(p.Content))
        foreach (var summary in Sentences(r.Content))
        {
            if (Normalize(sentence) != Normalize(summary) && Skeleton(sentence) == Skeleton(summary))
                return EvidenceAgreement.Conflict;
        }
        // This means full selected evidence text equality, not logical entailment or legal agreement.
        bool Equal(Evidence a, Evidence b) => SameSource(a, b) && Normalize(a.Content) == Normalize(b.Content);
        return rdf.Evidence.All(r => pdf.Evidence.Any(p => Equal(p, r))) && pdf.Evidence.All(p => rdf.Evidence.Any(r => Equal(p, r)))
            ? EvidenceAgreement.ExactTextMatch : EvidenceAgreement.Unverified;
    }

    private static string Normalize(string text) => Regex.Replace(text.Normalize(), @"\s+", "").Trim('.', '。');
    private static string Skeleton(string text) => Regex.Replace(Regex.Replace(
        Regex.Replace(Normalize(text), @"\d+(?:\.\d+)?", "#NUMBER#"), "유급|무급", "#PAY#"), "불가능|가능", "#POSSIBILITY#");
    private static IEnumerable<string> Sentences(string text) => Regex.Split(text, @"[\r\n]+|(?<=[다요])\.\s*")
        .Select(s => Regex.Replace(s, @"^\s*(?:[①-㊿]|\d+[.)])\s*", "").Trim()).Where(s => s.Length > 0);
}

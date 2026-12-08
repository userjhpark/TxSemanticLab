using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace TxSemanticLab.Core.Models
{
    public sealed class ReferenceDateContext
    {
        private ReferenceDateContext(string date, string source, string status)
        { Date = date; Source = source; Status = status; }
        public string Date { get; }
        public string Source { get; }
        public string Status { get; }
        public bool IsValid => Status == "Valid";

        public static ReferenceDateContext Resolve(string question, DateTimeOffset capturedAt, DateTime? specifiedDate = null)
        {
            if (specifiedDate.HasValue)
            {
                var textDate = Resolve(question, capturedAt);
                var typedDate = specifiedDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!textDate.IsValid || textDate.Source == "Explicit" && textDate.Date != typedDate)
                    return new ReferenceDateContext(null, "Explicit", "Ambiguous");
                return new ReferenceDateContext(typedDate, "Explicit", "Valid");
            }
            const string date = @"(?<!\d)(?<date>\d{4}(?:[-./]\d{1,2}[-./]\d{1,2}|\s*년\s*\d{1,2}\s*월\s*\d{1,2}\s*일))";
            var pattern = date + @"\s*(?:을|를|로)?\s*기준(?:일)?|기준일\s*(?:은|는|을|를|이|가|:|=)?\s*" + date;
            if (Regex.IsMatch(question, date + @"\s*(?:과|와|또는|혹은|~)\s*" + date + @"\s*(?:을|를|로)?\s*기준"))
                return new ReferenceDateContext(null, "Explicit", "Ambiguous");
            var matches = Regex.Matches(question, pattern);
            var remainder = Regex.Replace(question, pattern, " ");
            if (Regex.IsMatch(remainder, @"(?:\d+\s*(?:월|일|[-./])\s*\d*|어제|내일|작년|다음\s*달)\s*(?:을|를)?\s*기준|기준일\s*(?:[:=]|(?:은|는|을|를|이|가)?\s*(?:\d|어제|내일|작년|다음\s*달))"))
                return new ReferenceDateContext(null, "Explicit", "Invalid");
            if (matches.Count > 0 && Regex.IsMatch(remainder, @"오늘\s*기준"))
                return new ReferenceDateContext(null, "Explicit", "Ambiguous");
            if (matches.Count == 0)
            {
                if (Regex.IsMatch(question, @"(?:\d+\s*(?:월|일|[-./])\s*\d*|어제|내일|작년|다음\s*달)\s*(?:을|를)?\s*기준|기준일\s*(?:[:=]|(?:은|는|을|를|이|가)?\s*(?:\d|어제|내일|작년|다음\s*달))"))
                    return new ReferenceDateContext(null, "Explicit", "Invalid");
                return new ReferenceDateContext(capturedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "SystemDate", "Valid");
            }
            var dates = matches.Cast<Match>().Select(m =>
            {
                var parts = Regex.Matches(m.Groups["date"].Value, @"\d+").Cast<Match>().Select(x => int.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
                try { return new DateTime(parts[0], parts[1], parts[2]).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
                catch (ArgumentOutOfRangeException) { return null; }
            }).ToArray();
            if (dates.Any(d => d == null)) return new ReferenceDateContext(null, "Explicit", "Invalid");
            if (dates.Distinct().Count() != 1) return new ReferenceDateContext(null, "Explicit", "Ambiguous");
            return new ReferenceDateContext(dates[0], "Explicit", "Valid");
        }
    }
}



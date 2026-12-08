using System;
using System.Collections.Generic;
using System.Linq;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Core.Models
{
    public enum QueryMode { Documents, GeneralKnowledge }
    public sealed class ConversationTurn
    {
        public ConversationTurn(string question, string answer)
        {
            if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer) || question.Length > 400 || answer.Length > 600)
                throw new ArgumentException("Bounded conversation text is required.");
            Question = question; Answer = answer;
        }
        public string Question { get; }
        public string Answer { get; }
    }
    public sealed class QueryRequest
    {
        public QueryRequest(string question, AppSettings options, QueryMode mode = QueryMode.Documents, IReadOnlyList<ConversationTurn> conversation = null, DateTimeOffset? capturedAt = null, string timeZoneId = null, AnnualLeaveInput annualLeave = null)
        {
            if (string.IsNullOrWhiteSpace(question)) throw new ArgumentException("질문이 필요합니다.", nameof(question));
            if (!Enum.IsDefined(typeof(QueryMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            CapturedAt = capturedAt ?? DateTimeOffset.Now;
            TimeZoneId = timeZoneId ?? TimeZoneInfo.Local.Id;
            AnnualLeave = annualLeave;
            ReferenceDate = ReferenceDateContext.Resolve(question, CapturedAt, annualLeave?.ReferenceDate);
            Question = question;
            Options = options ?? throw new ArgumentNullException(nameof(options));
            Mode = mode;
            if (conversation?.Count > 2 || conversation?.Any(t => t == null) == true) throw new ArgumentException("At most two conversation turns are allowed.", nameof(conversation));
            Conversation = (conversation ?? Array.Empty<ConversationTurn>()).ToList().AsReadOnly();
        }
        public string Question { get; }
        public DateTimeOffset CapturedAt { get; }
        public string TimeZoneId { get; }
        public ReferenceDateContext ReferenceDate { get; }
        public AnnualLeaveInput AnnualLeave { get; }
        public AppSettings Options { get; }
        public QueryMode Mode { get; }
        public IReadOnlyList<ConversationTurn> Conversation { get; }
    }
}

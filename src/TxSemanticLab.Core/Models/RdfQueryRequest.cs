using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace TxSemanticLab.Core.Models
{
    // Template identifier and slots, never an arbitrary SPARQL command.
    public sealed class RdfQueryRequest
    {
        public RdfQueryRequest(string templateId, IDictionary<string, string> slots)
        {
            TemplateId = SourceReference.Required(templateId, nameof(templateId));
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var slot in slots)
                copy.Add(SourceReference.Required(slot.Key, nameof(slots)),
                    SourceReference.Required(slot.Value, nameof(slots)));
            Slots = new ReadOnlyDictionary<string, string>(copy);
        }

        public string TemplateId { get; }
        public IReadOnlyDictionary<string, string> Slots { get; }
    }
}

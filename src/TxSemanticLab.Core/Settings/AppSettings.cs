using System;

namespace TxSemanticLab.Core.Settings
{
    public enum LlmModel { Qwen3 = 0, Phi4Mini = 1 }
    public enum DevicePolicy { Cpu = 0, GpuPreferred = 1 }
    public enum SearchEngine { SQLite = 0, Lucene = 1 }

    // Immutable so a question can retain its own options even after settings change.
    public sealed class AppSettings
    {
        public AppSettings(LlmModel model = LlmModel.Qwen3,
            DevicePolicy device = DevicePolicy.Cpu, SearchEngine search = SearchEngine.SQLite)
        {
            if (!Enum.IsDefined(typeof(LlmModel), model)) throw new ArgumentOutOfRangeException(nameof(model));
            if (!Enum.IsDefined(typeof(DevicePolicy), device)) throw new ArgumentOutOfRangeException(nameof(device));
            if (!Enum.IsDefined(typeof(SearchEngine), search)) throw new ArgumentOutOfRangeException(nameof(search));
            Model = model;
            Device = device;
            Search = search;
        }

        public LlmModel Model { get; }
        public DevicePolicy Device { get; }
        public SearchEngine Search { get; }
    }
}

using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base;

public sealed class StartupService
{
    private readonly ISettingsStore settingsStore;

    public StartupService(ISettingsStore settingsStore)
    {
        this.settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
    }

    public Task<AppSettings> LoadOptionsAsync(CancellationToken cancellationToken = default) =>
        settingsStore.LoadAsync(cancellationToken);
}

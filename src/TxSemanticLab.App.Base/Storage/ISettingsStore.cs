using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Storage;

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

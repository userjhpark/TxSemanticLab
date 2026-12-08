namespace TxSemanticLab.App.Base.Storage;

public sealed class SettingsStorageException : Exception
{
    public SettingsStorageException(string message, Exception innerException) : base(message, innerException) { }
}

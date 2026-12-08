using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TxSemanticLab.App.Base.Documents;

public static class DocumentHash
{
    public const string NormalizationVersion = "NFC-whitespace-v1";
    public static string Normalize(string content) => Regex.Replace(content.Normalize(NormalizationForm.FormC), @"\s+", " ").Trim();
    public static string Text(string content) => Bytes(Encoding.UTF8.GetBytes(Normalize(content)));
    public static string Bytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static async Task<string> FileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
    }
}

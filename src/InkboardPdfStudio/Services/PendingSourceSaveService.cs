using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace InkboardPdfStudio.Services;

public sealed class PendingSourceSaveService
{
    private static readonly string PendingDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InkboardPdfStudio",
        "PendingSourceSaves");

    public void Stage(string documentPath, string renderedPdfPath)
    {
        Directory.CreateDirectory(PendingDirectory);
        File.Copy(renderedPdfPath, GetPendingPdfPath(documentPath), overwrite: true);
    }

    public bool HasPendingSave(string documentPath)
    {
        return File.Exists(GetPendingPdfPath(documentPath));
    }

    public bool TryApply(string documentPath, Action<string, string> writeToSource, out string? errorMessage)
    {
        errorMessage = null;
        var pendingPath = GetPendingPdfPath(documentPath);
        if (!File.Exists(pendingPath))
        {
            return true;
        }

        try
        {
            writeToSource(pendingPath, documentPath);
            File.Delete(pendingPath);
            return true;
        }
        catch (Exception exception)
        {
            errorMessage = exception.Message;
            return false;
        }
    }

    private static string GetPendingPdfPath(string documentPath)
    {
        using var sha256 = SHA256.Create();
        var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(documentPath.ToLowerInvariant()));
        var hash = Convert.ToHexString(hashBytes);
        return Path.Combine(PendingDirectory, $"{hash}.pending.pdf");
    }
}

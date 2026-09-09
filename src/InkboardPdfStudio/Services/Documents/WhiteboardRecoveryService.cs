using System.IO;
using System.Security.Cryptography;
using System.Text;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public sealed class WhiteboardRecoveryService : IWhiteboardRecoveryService
{
    private readonly string _recoveryDirectory;
    private readonly IWhiteboardDocumentService _documentService;

    public WhiteboardRecoveryService(string? recoveryDirectory = null, IWhiteboardDocumentService? documentService = null)
    {
        _recoveryDirectory = recoveryDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InkboardPdfStudio",
            "Recovery");
        _documentService = documentService ?? new WhiteboardDocumentService();
    }

    public void Save(string sourcePath, WhiteboardDocument document)
    {
        Directory.CreateDirectory(_recoveryDirectory);
        _documentService.Save(GetRecoveryPath(sourcePath), document);
    }

    public WhiteboardDocument? LoadNewerThanSource(string sourcePath)
    {
        var recoveryPath = GetRecoveryPath(sourcePath);
        if (!File.Exists(recoveryPath))
        {
            return null;
        }

        var sourceWriteTime = File.Exists(sourcePath)
            ? File.GetLastWriteTimeUtc(sourcePath)
            : DateTime.MinValue;
        if (File.GetLastWriteTimeUtc(recoveryPath) <= sourceWriteTime)
        {
            Delete(sourcePath);
            return null;
        }

        try
        {
            return _documentService.Load(recoveryPath);
        }
        catch
        {
            Delete(sourcePath);
            return null;
        }
    }

    public void Delete(string sourcePath)
    {
        var recoveryPath = GetRecoveryPath(sourcePath);
        if (File.Exists(recoveryPath))
        {
            File.Delete(recoveryPath);
        }
    }

    public string GetRecoveryPath(string sourcePath)
    {
        var normalizedPath = Path.GetFullPath(sourcePath).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
        return Path.Combine(_recoveryDirectory, $"{hash}.inkboard");
    }
}

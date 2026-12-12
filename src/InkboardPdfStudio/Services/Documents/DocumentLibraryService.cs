using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>
/// Owns the folder-backed document library shown on the home page.
/// Documents remain ordinary files, while presentation metadata such as folder color
/// is persisted separately and follows a folder when it is renamed or moved.
/// </summary>
public sealed class DocumentLibraryService
{
    public const string DefaultFolderColor = "#E9EEF5";
    public const string DefaultDocumentCardColor = "#FFFFFF";

    private static readonly string[] SupportedExtensions = [".pdf", WhiteboardDocumentService.FileExtension];
    private static readonly Regex ColorPattern = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly Dictionary<string, string> _folderColors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _folderTextColors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _documentCardColors = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _metadataLock = new();
    private readonly string _metadataPath;
    private readonly IWhiteboardDocumentService _whiteboardDocumentService;

    public DocumentLibraryService(string? rootPath = null, string? metadataPath = null, IWhiteboardDocumentService? whiteboardDocumentService = null)
    {
        RootPath = Path.GetFullPath(rootPath ?? GetDefaultRootPath());
        Directory.CreateDirectory(RootPath);
        _metadataPath = metadataPath ?? GetDefaultMetadataPath();
        _whiteboardDocumentService = whiteboardDocumentService ?? new WhiteboardDocumentService();
        LoadMetadata();
    }

    public string RootPath { get; }

    public IReadOnlyList<FolderCardItem> GetFolders(string? folderPath = null)
    {
        var directory = ResolveExistingFolderOrRoot(folderPath);
        return EnumerateSafeDirectories(directory)
            .Select(path => new FolderCardItem(
                Path.GetFileName(path),
                CountItems(path),
                path,
                GetFolderColor(path),
                GetFolderTextColor(path)))
            .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<DocumentCardItem> GetDocuments(string? folderPath = null)
    {
        var directory = ResolveExistingFolderOrRoot(folderPath);
        return Directory.EnumerateFiles(directory)
            .Where(path => IsSupportedDocument(path) && !IsReparsePoint(path))
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(file => new DocumentCardItem(
                Path.GetFileNameWithoutExtension(file.Name),
                FormatModifiedLabel(file.LastWriteTime),
                file.Extension.TrimStart('.').ToUpperInvariant(),
                file.FullName,
                GetDocumentCardColor(file.FullName)))
            .ToArray();
    }

    public IReadOnlyList<FolderMoveTargetItem> GetMoveTargets(string folderPath)
    {
        var source = ResolveExistingFolder(folderPath, allowRoot: false);
        var rootItemCount = CountItems(RootPath);
        var targets = new List<FolderMoveTargetItem>
        {
            new("我的文件库", RootPath, "根目录", rootItemCount, 0, true),
        };

        AddMoveTargets(RootPath, source, targets, depth: 1);
        return targets;
    }

    public IReadOnlyList<FolderMoveTargetItem> GetDocumentMoveTargets(string documentPath)
    {
        ResolveExistingDocument(documentPath);
        var rootItemCount = CountItems(RootPath);
        var targets = new List<FolderMoveTargetItem>
        {
            new("我的文件库", RootPath, "根目录", rootItemCount, 0, true),
        };

        AddDocumentMoveTargets(RootPath, targets, depth: 1);
        return targets;
    }

    public string CreateFolder(string? parentPath, string name)
    {
        ValidateFolderName(name);
        var parent = ResolveExistingFolderOrRoot(parentPath);
        var target = Path.Combine(parent, name.Trim());
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException("A file or folder with this name already exists.");
        }

        Directory.CreateDirectory(target);
        return target;
    }

    public string RenameFolder(string folderPath, string newName)
    {
        ValidateFolderName(newName);
        var source = ResolveExistingFolder(folderPath, allowRoot: false);
        var parent = Directory.GetParent(source)?.FullName
            ?? throw new InvalidOperationException("The folder has no parent.");
        var target = Path.Combine(parent, newName.Trim());
        if (PathsEqual(source, target))
        {
            return source;
        }

        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException("A file or folder with this name already exists.");
        }

        Directory.Move(source, target);
        RemapMetadata(source, target);
        return target;
    }

    public string MoveFolder(string folderPath, string targetParentPath)
    {
        var source = ResolveExistingFolder(folderPath, allowRoot: false);
        var targetParent = ResolveExistingFolderOrRoot(targetParentPath);
        if (PathsEqual(source, targetParent) || IsDescendantOf(source, targetParent))
        {
            throw new InvalidOperationException("A folder cannot be moved into itself or one of its descendants.");
        }

        var target = Path.Combine(targetParent, Path.GetFileName(source));
        if (PathsEqual(source, target))
        {
            return source;
        }

        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException("The destination already contains a file or folder with this name.");
        }

        Directory.Move(source, target);
        RemapMetadata(source, target);
        return target;
    }

    public void DeleteEmptyFolder(string folderPath)
    {
        var source = ResolveExistingFolder(folderPath, allowRoot: false);
        if (Directory.EnumerateFileSystemEntries(source).Any())
        {
            throw new InvalidOperationException("Only empty folders can be deleted.");
        }

        Directory.Delete(source, recursive: false);
        RemoveMetadata(source);
    }

    public string RenameDocument(string documentPath, string newTitle)
    {
        var source = ResolveExistingDocument(documentPath);
        var title = NormalizeDocumentTitle(newTitle);
        var destination = Path.Combine(
            Path.GetDirectoryName(source) ?? RootPath,
            title + Path.GetExtension(source));
        if (PathsEqual(source, destination))
        {
            return source;
        }

        EnsureDocumentDestinationIsAvailable(destination);
        File.Move(source, destination);
        if (IsWhiteboardDocument(destination))
        {
            try
            {
                var whiteboard = _whiteboardDocumentService.Load(destination);
                _whiteboardDocumentService.Save(destination, whiteboard with { Title = title });
            }
            catch (Exception exception)
            {
                try
                {
                    File.Move(destination, source);
                }
                catch
                {
                    // The original exception below remains the useful failure signal.
                }

                throw new IOException("Unable to update the renamed whiteboard document.", exception);
            }
        }

        RemapDocumentMetadata(source, destination);

        return destination;
    }

    public string MoveDocument(string documentPath, string targetFolderPath)
    {
        var source = ResolveExistingDocument(documentPath);
        var targetFolder = ResolveExistingFolderOrRoot(targetFolderPath);
        var destination = Path.Combine(targetFolder, Path.GetFileName(source));
        if (PathsEqual(source, destination))
        {
            return source;
        }

        EnsureDocumentDestinationIsAvailable(destination);
        File.Move(source, destination);
        RemapDocumentMetadata(source, destination);
        return destination;
    }

    public void DeleteDocument(string documentPath)
    {
        var source = ResolveExistingDocument(documentPath);
        File.Delete(source);
        RemoveDocumentMetadata(source);
    }

    public void SetFolderColor(string folderPath, string colorHex)
    {
        var folder = ResolveExistingFolderOrRoot(folderPath);
        if (!ColorPattern.IsMatch(colorHex))
        {
            throw new ArgumentException("Folder color must be a #RRGGBB value.", nameof(colorHex));
        }

        lock (_metadataLock)
        {
            if (string.Equals(colorHex, DefaultFolderColor, StringComparison.OrdinalIgnoreCase))
            {
                _folderColors.Remove(folder);
            }
            else
            {
                _folderColors[folder] = colorHex.ToUpperInvariant();
            }

            SaveMetadata();
        }
    }

    public string GetFolderColor(string folderPath)
    {
        var fullPath = Path.GetFullPath(folderPath);
        lock (_metadataLock)
        {
            return _folderColors.TryGetValue(fullPath, out var color) && ColorPattern.IsMatch(color)
                ? color
                : DefaultFolderColor;
        }
    }

    /// <summary>设置文件夹卡片文字色；null/空 = 清除，回到按背景亮度自动适配。</summary>
    public void SetFolderTextColor(string folderPath, string? colorHex)
    {
        var folder = ResolveExistingFolderOrRoot(folderPath);
        if (!string.IsNullOrWhiteSpace(colorHex) && !ColorPattern.IsMatch(colorHex))
        {
            throw new ArgumentException("Text color must be a #RRGGBB value.", nameof(colorHex));
        }

        lock (_metadataLock)
        {
            if (string.IsNullOrWhiteSpace(colorHex))
            {
                _folderTextColors.Remove(folder);
            }
            else
            {
                _folderTextColors[folder] = colorHex.ToUpperInvariant();
            }

            SaveMetadata();
        }
    }

    /// <summary>返回文件夹卡片文字色；空字符串表示自动适配。</summary>
    public string GetFolderTextColor(string folderPath)
    {
        var fullPath = Path.GetFullPath(folderPath);
        lock (_metadataLock)
        {
            return _folderTextColors.TryGetValue(fullPath, out var color) && ColorPattern.IsMatch(color)
                ? color
                : string.Empty;
        }
    }

    public void SetDocumentCardColor(string documentPath, string colorHex)
    {
        var document = ResolveExistingDocument(documentPath);
        if (!ColorPattern.IsMatch(colorHex))
        {
            throw new ArgumentException("Document card color must be a #RRGGBB value.", nameof(colorHex));
        }

        lock (_metadataLock)
        {
            if (string.Equals(colorHex, DefaultDocumentCardColor, StringComparison.OrdinalIgnoreCase))
            {
                _documentCardColors.Remove(document);
            }
            else
            {
                _documentCardColors[document] = colorHex.ToUpperInvariant();
            }

            SaveMetadata();
        }
    }

    public string GetDocumentCardColor(string documentPath)
    {
        var fullPath = Path.GetFullPath(documentPath);
        lock (_metadataLock)
        {
            return _documentCardColors.TryGetValue(fullPath, out var color) && ColorPattern.IsMatch(color)
                ? color
                : DefaultDocumentCardColor;
        }
    }

    public bool IsInLibrary(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        return IsWithinRoot(fullPath);
    }

    /// <summary>
    /// Copies a supported document into a library folder without replacing an existing file.
    /// A document already in the requested folder is returned unchanged.
    /// </summary>
    public string ImportDocument(string sourcePath, string? targetFolderPath = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            throw new ArgumentException("A document path is required.", nameof(sourcePath));
        }

        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("The selected document no longer exists.", source);
        }

        if (IsReparsePoint(source))
        {
            throw new InvalidOperationException("Linked documents are not supported in the document library.");
        }

        if (!IsSupportedDocument(source))
        {
            throw new NotSupportedException("Only PDF and Inkboard documents can be imported.");
        }

        // A document that is already managed by this library must retain its
        // original folder path. Re-importing it into the currently displayed
        // folder creates a second file path, which bypasses the shell's
        // existing-tab lookup and opens a duplicate workspace tab.
        if (IsWithinRoot(source))
        {
            return source;
        }

        var targetFolder = ResolveExistingFolderOrRoot(targetFolderPath);
        if (PathsEqual(Path.GetDirectoryName(source) ?? string.Empty, targetFolder))
        {
            return source;
        }

        var originalName = Path.GetFileNameWithoutExtension(source);
        var extension = Path.GetExtension(source);
        var temporaryPath = Path.Combine(targetFolder, $".inkboard-import-{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(source, temporaryPath, overwrite: false);

            for (var attempt = 0; attempt < 1000; attempt++)
            {
                var destination = GetAvailableDocumentPath(targetFolder, originalName, extension);
                try
                {
                    File.Move(temporaryPath, destination);
                    SyncImportedWhiteboardTitle(destination);
                    return destination;
                }
                catch (IOException) when (File.Exists(destination))
                {
                    // A concurrent import may have claimed this name while the copy was in progress.
                }
            }

            throw new IOException("Unable to find an available name for the imported document.");
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private void SyncImportedWhiteboardTitle(string destination)
    {
        if (!IsWhiteboardDocument(destination))
        {
            return;
        }

        WhiteboardDocument document;
        try
        {
            document = _whiteboardDocumentService.Load(destination);
        }
        catch
        {
            // Some legacy/test .inkboard files may only be placeholders. Import
            // should still succeed; only valid whiteboard payloads need title
            // normalization for tab display.
            return;
        }

        var title = Path.GetFileNameWithoutExtension(destination);
        if (string.Equals(document.Title, title, StringComparison.Ordinal))
        {
            return;
        }

        _whiteboardDocumentService.Save(destination, document with { Title = title });
    }

    private void AddMoveTargets(string parentPath, string sourcePath, ICollection<FolderMoveTargetItem> targets, int depth)
    {
        foreach (var child in EnumerateSafeDirectories(parentPath))
        {
            if (PathsEqual(child, sourcePath) || IsDescendantOf(sourcePath, child))
            {
                continue;
            }

            var folderName = Path.GetFileName(child);
            var relative = Path.GetRelativePath(RootPath, child);
            var breadcrumb = relative.Replace(Path.DirectorySeparatorChar, '/');
            var itemCount = CountItems(child);
            targets.Add(new FolderMoveTargetItem(folderName, child, breadcrumb, itemCount, depth, false));
            AddMoveTargets(child, sourcePath, targets, depth + 1);
        }
    }

    private void AddDocumentMoveTargets(string parentPath, ICollection<FolderMoveTargetItem> targets, int depth)
    {
        foreach (var child in EnumerateSafeDirectories(parentPath))
        {
            var folderName = Path.GetFileName(child);
            var relative = Path.GetRelativePath(RootPath, child);
            var breadcrumb = relative.Replace(Path.DirectorySeparatorChar, '/');
            var itemCount = CountItems(child);
            targets.Add(new FolderMoveTargetItem(folderName, child, breadcrumb, itemCount, depth, false));
            AddDocumentMoveTargets(child, targets, depth + 1);
        }
    }

    private string ResolveExistingFolderOrRoot(string? folderPath)
        => string.IsNullOrWhiteSpace(folderPath)
            ? RootPath
            : ResolveExistingFolder(folderPath, allowRoot: true);

    private string ResolveExistingFolder(string folderPath, bool allowRoot)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            throw new ArgumentException("Folder path is required.", nameof(folderPath));
        }

        var candidate = Path.GetFullPath(folderPath);
        if (!IsWithinRoot(candidate))
        {
            throw new InvalidOperationException("The selected folder is outside the document library.");
        }

        if (!allowRoot && PathsEqual(candidate, RootPath))
        {
            throw new InvalidOperationException("The document library root cannot be changed or deleted.");
        }

        if (!Directory.Exists(candidate))
        {
            throw new DirectoryNotFoundException("The selected folder no longer exists.");
        }

        if (!PathsEqual(candidate, RootPath) && IsReparsePoint(candidate))
        {
            throw new InvalidOperationException("Linked folders are not supported in the document library.");
        }

        return candidate;
    }

    private string ResolveExistingDocument(string documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
        {
            throw new ArgumentException("Document path is required.", nameof(documentPath));
        }

        var candidate = Path.GetFullPath(documentPath);
        if (!IsWithinRoot(candidate))
        {
            throw new InvalidOperationException("The selected document is outside the document library.");
        }

        if (!File.Exists(candidate))
        {
            throw new FileNotFoundException("The selected document no longer exists.", candidate);
        }

        if (IsReparsePoint(candidate))
        {
            throw new InvalidOperationException("Linked documents are not supported in the document library.");
        }

        if (!IsSupportedDocument(candidate))
        {
            throw new NotSupportedException("Only PDF and Inkboard documents can be managed here.");
        }

        return candidate;
    }

    private IEnumerable<string> EnumerateSafeDirectories(string parentPath)
    {
        foreach (var path in Directory.EnumerateDirectories(parentPath))
        {
            if (!IsReparsePoint(path))
            {
                yield return path;
            }
        }
    }

    private void RemapMetadata(string oldPath, string newPath)
    {
        lock (_metadataLock)
        {
            var affected = _folderColors
                .Where(entry => PathsEqual(entry.Key, oldPath) || IsDescendantOf(oldPath, entry.Key))
                .ToArray();
            foreach (var (path, color) in affected)
            {
                _folderColors.Remove(path);
                var relative = Path.GetRelativePath(oldPath, path);
                var remapped = relative == "." ? newPath : Path.Combine(newPath, relative);
                _folderColors[remapped] = color;
            }

            var affectedText = _folderTextColors
                .Where(entry => PathsEqual(entry.Key, oldPath) || IsDescendantOf(oldPath, entry.Key))
                .ToArray();
            foreach (var (path, color) in affectedText)
            {
                _folderTextColors.Remove(path);
                var relative = Path.GetRelativePath(oldPath, path);
                var remapped = relative == "." ? newPath : Path.Combine(newPath, relative);
                _folderTextColors[remapped] = color;
            }

            var affectedDocuments = _documentCardColors
                .Where(entry => IsDescendantOf(oldPath, entry.Key))
                .ToArray();
            foreach (var (path, color) in affectedDocuments)
            {
                _documentCardColors.Remove(path);
                var relative = Path.GetRelativePath(oldPath, path);
                var remapped = Path.Combine(newPath, relative);
                _documentCardColors[remapped] = color;
            }

            SaveMetadata();
        }
    }

    private void RemoveMetadata(string folderPath)
    {
        lock (_metadataLock)
        {
            foreach (var path in _folderColors.Keys
                         .Where(path => PathsEqual(path, folderPath) || IsDescendantOf(folderPath, path))
                         .ToArray())
            {
                _folderColors.Remove(path);
            }

            foreach (var path in _folderTextColors.Keys
                         .Where(path => PathsEqual(path, folderPath) || IsDescendantOf(folderPath, path))
                         .ToArray())
            {
                _folderTextColors.Remove(path);
            }

            foreach (var path in _documentCardColors.Keys
                         .Where(path => IsDescendantOf(folderPath, path))
                         .ToArray())
            {
                _documentCardColors.Remove(path);
            }

            SaveMetadata();
        }
    }

    private void LoadMetadata()
    {
        try
        {
            if (!File.Exists(_metadataPath))
            {
                return;
            }

            var persisted = JsonSerializer.Deserialize<FolderLibraryMetadata>(File.ReadAllText(_metadataPath));
            foreach (var entry in persisted?.Folders ?? [])
            {
                if (string.IsNullOrWhiteSpace(entry.Path))
                {
                    continue;
                }

                var hasColor = !string.IsNullOrWhiteSpace(entry.ColorHex) && ColorPattern.IsMatch(entry.ColorHex);
                var hasTextColor = !string.IsNullOrWhiteSpace(entry.TextColorHex) && ColorPattern.IsMatch(entry.TextColorHex!);
                if (!hasColor && !hasTextColor)
                {
                    continue;
                }

                var fullPath = Path.GetFullPath(entry.Path);
                if (IsWithinRoot(fullPath))
                {
                    if (hasColor)
                    {
                        _folderColors[fullPath] = entry.ColorHex.ToUpperInvariant();
                    }

                    if (hasTextColor)
                    {
                        _folderTextColors[fullPath] = entry.TextColorHex!.ToUpperInvariant();
                    }
                }
            }

            foreach (var entry in persisted?.Documents ?? [])
            {
                if (string.IsNullOrWhiteSpace(entry.Path) || !ColorPattern.IsMatch(entry.ColorHex))
                {
                    continue;
                }

                var fullPath = Path.GetFullPath(entry.Path);
                if (IsWithinRoot(fullPath))
                {
                    _documentCardColors[fullPath] = entry.ColorHex.ToUpperInvariant();
                }
            }
        }
        catch
        {
            // Metadata is decorative; a corrupt file must not block access to the library.
            _folderColors.Clear();
            _documentCardColors.Clear();
        }
    }

    private void SaveMetadata()
    {
        try
        {
            var directory = Path.GetDirectoryName(_metadataPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var data = new FolderLibraryMetadata
            {
                Folders = _folderColors.Keys
                    .Union(_folderTextColors.Keys, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .Select(path => new FolderColorMetadata
                    {
                        Path = path,
                        ColorHex = _folderColors.TryGetValue(path, out var background) ? background : string.Empty,
                        TextColorHex = _folderTextColors.TryGetValue(path, out var text) ? text : null,
                    })
                    .ToList(),
                Documents = _documentCardColors
                    .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(entry => new DocumentColorMetadata { Path = entry.Key, ColorHex = entry.Value })
                    .ToList(),
            };
            AtomicFileWriter.WriteAllText(
                _metadataPath,
                JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Folder operations already completed successfully; leave metadata best-effort.
        }
    }

    private bool IsWithinRoot(string path)
    {
        var rootPrefix = RootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return PathsEqual(path, RootPath) || path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDescendantOf(string ancestorPath, string candidatePath)
    {
        var ancestorPrefix = Path.GetFullPath(ancestorPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(candidatePath).StartsWith(ancestorPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException)
        {
            // A broken link or inaccessible entry is unsafe to manage. Treat it
            // as a reparse point so scans fail closed instead of clearing the UI.
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool IsSupportedDocument(string path)
        => SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static bool IsWhiteboardDocument(string path)
        => string.Equals(Path.GetExtension(path), WhiteboardDocumentService.FileExtension, StringComparison.OrdinalIgnoreCase);

    private static string GetAvailableDocumentPath(string targetFolder, string originalName, string extension)
    {
        var baseName = string.IsNullOrWhiteSpace(originalName) ? "Document" : originalName;
        var candidate = Path.Combine(targetFolder, baseName + extension);
        var suffix = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(targetFolder, $"{baseName} ({suffix++}){extension}");
        }

        return candidate;
    }

    private static void EnsureDocumentDestinationIsAvailable(string destination)
    {
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new IOException("The destination already contains a file or folder with this name.");
        }
    }

    private static int CountItems(string directory)
    {
        try
        {
            return Directory.EnumerateDirectories(directory).Count(path => !IsReparsePoint(path))
                   + Directory.EnumerateFiles(directory).Count(path => IsSupportedDocument(path) && !IsReparsePoint(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 目录在生成移动目标列表等遍历路径上被占用/无权限时不能中断整个流程。
            DebugLog.WriteException($"CountItems failed for {directory}", exception);
            return 0;
        }
    }

    private static void ValidateFolderName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Folder name is required.", nameof(name));
        }

        var trimmed = name.Trim();
        if (trimmed is "." or ".." || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Folder name contains invalid characters.", nameof(name));
        }
    }

    private static string NormalizeDocumentTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Document name is required.", nameof(title));
        }

        var trimmed = title.Trim();
        var extension = Path.GetExtension(trimmed);
        if (SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            trimmed = Path.GetFileNameWithoutExtension(trimmed);
        }

        if (string.IsNullOrWhiteSpace(trimmed) || trimmed is "." or ".." || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Document name contains invalid characters.", nameof(title));
        }

        return trimmed;
    }

    private static string FormatModifiedLabel(DateTime modified)
        => modified.Date == DateTime.Today
            ? FormattableString.Invariant($"今天 {modified:HH:mm}")
            : modified.Date == DateTime.Today.AddDays(-1)
                ? FormattableString.Invariant($"昨天 {modified:HH:mm}")
                : modified.ToString("yyyy/M/d HH:mm");

    private static string GetDefaultRootPath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(documents, "Inkboard PDF Studio");
    }

    private static string GetDefaultMetadataPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "InkboardPdfStudio", "folder-library-metadata.json");
    }

    private sealed class FolderLibraryMetadata
    {
        public List<FolderColorMetadata> Folders { get; set; } = [];
        public List<DocumentColorMetadata> Documents { get; set; } = [];
    }

    private sealed class FolderColorMetadata
    {
        public string Path { get; set; } = string.Empty;
        public string ColorHex { get; set; } = string.Empty;
        public string? TextColorHex { get; set; }
    }

    private sealed class DocumentColorMetadata
    {
        public string Path { get; set; } = string.Empty;
        public string ColorHex { get; set; } = string.Empty;
    }

    private void RemapDocumentMetadata(string oldPath, string newPath)
    {
        lock (_metadataLock)
        {
            if (_documentCardColors.Remove(oldPath, out var color))
            {
                _documentCardColors[newPath] = color;
                SaveMetadata();
            }
        }
    }

    private void RemoveDocumentMetadata(string documentPath)
    {
        lock (_metadataLock)
        {
            if (_documentCardColors.Remove(documentPath))
            {
                SaveMetadata();
            }
        }
    }
}

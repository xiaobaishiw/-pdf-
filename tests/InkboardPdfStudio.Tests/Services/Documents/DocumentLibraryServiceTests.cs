using System.IO;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class DocumentLibraryServiceTests
{
    public static void Run()
    {
        NestedFoldersAndSupportedDocuments_ShouldBeListed();
        CreateFolder_ShouldRejectPathTraversal();
        FolderManagement_ShouldPersistColorAndProtectTheHierarchy();
        DocumentCardColor_ShouldPersistAndFollowDocumentOperations();
        ImportDocument_ShouldCopyIntoTheRequestedFolderWithoutOverwriting();
        ImportDocument_ShouldSyncCopiedWhiteboardTitleToUniqueDestinationName();
        DocumentManagement_ShouldRenameMoveAndDeleteWithinTheLibrary();
    }

    private static void NestedFoldersAndSupportedDocuments_ShouldBeListed()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var nested = Path.Combine(root, "课程", "数学");
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(root, "notes.pdf"), "pdf");
            File.WriteAllText(Path.Combine(root, "board.inkboard"), "board");
            File.WriteAllText(Path.Combine(root, "ignore.txt"), "ignore");

            var service = new DocumentLibraryService(root);
            TestAssert.Equal(1, service.GetFolders().Count);
            TestAssert.Equal(2, service.GetDocuments().Count);
            TestAssert.Equal(1, service.GetFolders(Path.Combine(root, "课程")).Count);
            TestAssert.Equal(0, service.GetDocuments(Path.Combine(root, "课程")).Count);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void CreateFolder_ShouldRejectPathTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        var service = new DocumentLibraryService(root);
        try
        {
            var threw = false;
            try
            {
                service.GetFolders(Path.Combine(root, ".."));
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }

            TestAssert.True(threw, "A library folder outside the root must be rejected.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void FolderManagement_ShouldPersistColorAndProtectTheHierarchy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        var metadataPath = Path.Combine(root, "folder-metadata.json");
        Directory.CreateDirectory(root);
        try
        {
            var service = new DocumentLibraryService(root, metadataPath);
            var work = service.CreateFolder(null, "Work");
            var notes = service.CreateFolder(work, "Notes");
            var archive = service.CreateFolder(null, "Archive");
            service.SetFolderColor(work, "#DCEBFF");
            service.SetFolderColor(notes, "#DDF4E5");

            var targets = service.GetMoveTargets(work);
            TestAssert.True(targets.Any(target => target.FolderPath == root), "The library root should be a valid move target.");
            TestAssert.True(targets.Any(target => target.FolderPath == archive), "Sibling folders should be valid move targets.");
            TestAssert.True(!targets.Any(target => target.FolderPath == work || target.FolderPath == notes), "A folder and its descendants must not be offered as move targets.");

            var blocked = false;
            try
            {
                service.MoveFolder(work, notes);
            }
            catch (InvalidOperationException)
            {
                blocked = true;
            }

            TestAssert.True(blocked, "Moving a folder into its descendant must be rejected.");

            var renamed = service.RenameFolder(work, "Projects");
            var renamedNotes = Path.Combine(renamed, "Notes");
            TestAssert.Equal("#DCEBFF", service.GetFolderColor(renamed));
            TestAssert.Equal("#DDF4E5", service.GetFolderColor(renamedNotes));

            var moved = service.MoveFolder(renamed, archive);
            var movedNotes = Path.Combine(moved, "Notes");
            var restored = new DocumentLibraryService(root, metadataPath);
            TestAssert.Equal("#DCEBFF", restored.GetFolderColor(moved));
            TestAssert.Equal("#DDF4E5", restored.GetFolderColor(movedNotes));

            var nonEmptyDeleteBlocked = false;
            try
            {
                restored.DeleteEmptyFolder(moved);
            }
            catch (InvalidOperationException)
            {
                nonEmptyDeleteBlocked = true;
            }

            TestAssert.True(nonEmptyDeleteBlocked, "Deleting a non-empty folder must be rejected.");
            restored.DeleteEmptyFolder(movedNotes);
            restored.DeleteEmptyFolder(moved);
            var recreated = restored.CreateFolder(archive, "Projects");
            TestAssert.Equal(DocumentLibraryService.DefaultFolderColor, restored.GetFolderColor(recreated));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void ImportDocument_ShouldCopyIntoTheRequestedFolderWithoutOverwriting()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        var externalRoot = Path.Combine(Path.GetTempPath(), $"external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(externalRoot);
        try
        {
            var service = new DocumentLibraryService(root);
            var section = service.CreateFolder(null, "Section");
            var source = Path.Combine(externalRoot, "Meeting notes.pdf");
            File.WriteAllText(source, "original document");

            var firstImport = service.ImportDocument(source, section);
            var secondImport = service.ImportDocument(source, section);

            TestAssert.Equal(Path.Combine(section, "Meeting notes.pdf"), firstImport);
            TestAssert.Equal(Path.Combine(section, "Meeting notes (2).pdf"), secondImport);
            TestAssert.Equal("original document", File.ReadAllText(firstImport));
            TestAssert.Equal("original document", File.ReadAllText(secondImport));
            TestAssert.Equal("original document", File.ReadAllText(source));
            TestAssert.Equal(2, service.GetDocuments(section).Count);

            var existingInFolder = service.ImportDocument(firstImport, section);
            TestAssert.Equal(firstImport, existingInFolder);
            TestAssert.True(!Directory.EnumerateFiles(section, ".inkboard-import-*.tmp").Any(), "Imports must not leave temporary files in the library.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(externalRoot)) Directory.Delete(externalRoot, recursive: true);
        }
    }

    private static void ImportDocument_ShouldSyncCopiedWhiteboardTitleToUniqueDestinationName()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        var externalRoot = Path.Combine(Path.GetTempPath(), $"external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(externalRoot);
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var service = new DocumentLibraryService(root, whiteboardDocumentService: whiteboardService);
            var source = Path.Combine(externalRoot, "未命名白板.inkboard");
            whiteboardService.Create(source);

            var firstImport = service.ImportDocument(source, root);
            var secondImport = service.ImportDocument(source, root);

            TestAssert.True(!string.Equals(firstImport, secondImport, StringComparison.OrdinalIgnoreCase));
            TestAssert.Equal(Path.GetFileNameWithoutExtension(firstImport), whiteboardService.Load(firstImport).Title);
            TestAssert.Equal(Path.GetFileNameWithoutExtension(secondImport), whiteboardService.Load(secondImport).Title);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(externalRoot)) Directory.Delete(externalRoot, recursive: true);
        }
    }

    private static void DocumentManagement_ShouldRenameMoveAndDeleteWithinTheLibrary()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var service = new DocumentLibraryService(root);
            var archive = service.CreateFolder(null, "Archive");
            var source = Path.Combine(root, "draft.pdf");
            File.WriteAllText(source, "draft");

            var targets = service.GetDocumentMoveTargets(source);
            TestAssert.True(targets.Any(target => target.FolderPath == root), "The library root should be a document move target.");
            TestAssert.True(targets.Any(target => target.FolderPath == archive), "Nested folders should be available as document move targets.");

            var renamed = service.RenameDocument(source, "proposal.pdf");
            TestAssert.Equal(Path.Combine(root, "proposal.pdf"), renamed);
            TestAssert.True(File.Exists(renamed));

            var moved = service.MoveDocument(renamed, archive);
            TestAssert.Equal(Path.Combine(archive, "proposal.pdf"), moved);
            TestAssert.True(File.Exists(moved));
            TestAssert.Equal(0, service.GetDocuments(root).Count);
            TestAssert.Equal(1, service.GetDocuments(archive).Count);

            service.DeleteDocument(moved);
            TestAssert.True(!File.Exists(moved));
            TestAssert.Equal(0, service.GetDocuments(archive).Count);

            var boardPath = Path.Combine(root, "board.inkboard");
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(boardPath);
            var renamedBoard = service.RenameDocument(boardPath, "class notes");
            TestAssert.Equal("class notes", whiteboardService.Load(renamedBoard).Title);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void DocumentCardColor_ShouldPersistAndFollowDocumentOperations()
    {
        var root = Path.Combine(Path.GetTempPath(), $"library-{Guid.NewGuid():N}");
        var metadataPath = Path.Combine(root, "folder-metadata.json");
        Directory.CreateDirectory(root);
        try
        {
            var service = new DocumentLibraryService(root, metadataPath);
            var archive = service.CreateFolder(null, "Archive");
            var source = Path.Combine(root, "draft.pdf");
            File.WriteAllText(source, "draft");

            TestAssert.Equal(DocumentLibraryService.DefaultDocumentCardColor, service.GetDocumentCardColor(source));
            service.SetDocumentCardColor(source, "#DCEBFF");
            TestAssert.Equal("#DCEBFF", service.GetDocuments().Single().CardColorHex);

            var renamed = service.RenameDocument(source, "proposal");
            TestAssert.Equal("#DCEBFF", service.GetDocumentCardColor(renamed));
            var moved = service.MoveDocument(renamed, archive);
            TestAssert.Equal("#DCEBFF", service.GetDocumentCardColor(moved));

            var restored = new DocumentLibraryService(root, metadataPath);
            TestAssert.Equal("#DCEBFF", restored.GetDocuments(archive).Single().CardColorHex);
            restored.DeleteDocument(moved);
            TestAssert.Equal(DocumentLibraryService.DefaultDocumentCardColor, restored.GetDocumentCardColor(moved));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

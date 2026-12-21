param([Parameter(Mandatory)][string]$Destination, [Parameter(Mandatory)][version]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Package the Windows build inputs from the current working tree, including local changes.
# Avoid personal documents, unrelated projects, build outputs and repository metadata.
$paths = @(
    'LICENSE', 'README.md', 'CHANGELOG.md', 'NuGet.Config', 'InkboardPdfStudio.sln', '.gitattributes', '.gitignore',
    'docs\inkboard-editor.png', 'docs\inkboard-editor-dark.png'
)
foreach ($part in 'src\InkboardPdfStudio','src\assets','tests\InkboardPdfStudio.Tests','tools\WinTabSidecar','tools\ocr','tools\PenChannelProbe','tools\PenReplay','installer') {
    $paths += Get-ChildItem -LiteralPath (Join-Path $root $part) -Recurse -File |
        Where-Object {
            # A clean staging tree may itself be inside an artifacts directory.
            $_.FullName.Substring($root.Length + 1) -notmatch '(^|\\)(bin|obj|artifacts|\.vs|__pycache__)\\' -and
            $_.Name -notmatch '_wpftmp[.]csproj$' -and
            $_.Extension -in '.cs','.csproj','.xaml','.wxs','.wixproj','.png','.ps1','.md','.py','.keys','.onnx','.ttf'
        } | ForEach-Object { $_.FullName.Substring($root.Length + 1) }
}
foreach ($required in 'src\InkboardPdfStudio\InkboardPdfStudio.csproj',
                       'tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj',
                       'tools\WinTabSidecar\WinTabSidecar.csproj',
                       'installer\InkboardPdfStudio.wixproj') {
    if ($required -notin $paths) { throw "Missing source input: $required" }
}
$archive = [IO.Compression.ZipFile]::Open($Destination, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($relative in $paths | Sort-Object -Unique) {
        $entry = "InkboardPdfStudio-$Version/" + $relative.Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, (Join-Path $root $relative), $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally {
    $archive.Dispose()
}

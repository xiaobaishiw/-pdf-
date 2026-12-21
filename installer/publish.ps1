param([string]$Configuration = 'Release', [version]$Version, [string]$VcRuntimePath = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Version) {
    $project = [xml](Get-Content -LiteralPath "$root\src\InkboardPdfStudio\InkboardPdfStudio.csproj" -Raw -Encoding UTF8)
    $Version = [version]$project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
}
$release = Join-Path $root "artifacts\release-$Version"
$work = Join-Path "$root\artifacts\package-work" ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $release -Force | Out-Null
# Use the Visual Studio redistributable for ONNX Runtime. Never harvest from System32.
if (!$VcRuntimePath) {
    $locations = @()
    if ($env:VCToolsRedistDir) { $locations += "$env:VCToolsRedistDir\x64\Microsoft.VC*.CRT" }
    foreach ($folder in $env:ProgramFiles, [Environment]::GetFolderPath('ProgramFilesX86')) {
        $locations += "$folder\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT"
    }
    $VcRuntimePath = Get-Item -Path $locations -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath "$($_.FullName)\vcruntime140_1.dll" } |
        Sort-Object { [version]([Diagnostics.FileVersionInfo]::GetVersionInfo("$($_.FullName)\vcruntime140.dll").FileVersion) } -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (!$VcRuntimePath -or $VcRuntimePath -match 'debug_nonredist') {
    throw 'Supply -VcRuntimePath pointing to the Visual Studio x64 redistributable Microsoft.VC143.CRT folder.'
}
$app = Join-Path $work 'app'
$side = Join-Path $work 'sidecar'
$common = @('-c',$Configuration,'-r','win-x64','--self-contained','true',"-p:Version=$Version",'-p:DebugType=None')
dotnet publish "$root\src\InkboardPdfStudio\InkboardPdfStudio.csproj" @common -o $app
if ($LASTEXITCODE) { throw 'Application publish failed' }
dotnet publish "$root\tools\WinTabSidecar\WinTabSidecar.csproj" @common -o $side
if ($LASTEXITCODE) { throw 'WinTab publish failed' }
Copy-Item "$side\InkboardWinTabSidecar.*" $app
foreach ($binary in 'msvcp140.dll','msvcp140_1.dll','vcruntime140.dll','vcruntime140_1.dll') {
    Copy-Item -LiteralPath (Join-Path $VcRuntimePath $binary) -Destination $app
}
foreach ($item in 'pdfium.dll','libSkiaSharp.dll','onnxruntime.dll','Microsoft.ML.OnnxRuntime.dll','Models\Ocr\detect.onnx','Models\Ocr\recognize.onnx','Models\Ocr\characters.keys','InkboardWinTabSidecar.exe','coreclr.dll','PresentationFramework.dll') {
    if (!(Test-Path -LiteralPath "$app\$item")) { throw "Missing file: $item" }
}
New-Item -ItemType Directory -Path "$PSScriptRoot\obj" -Force | Out-Null
Copy-Item "$root\LICENSE" "$app\LICENSE.txt"
Copy-Item "$PSScriptRoot\licenses" "$app\licenses" -Recurse
$packages = (Get-Content "$root\src\InkboardPdfStudio\obj\project.assets.json" -Raw -Encoding UTF8 | ConvertFrom-Json).packageFolders.PSObject.Properties.Name | Select-Object -First 1
$deps = (Get-Content "$app\InkboardPdfStudio.deps.json" -Raw -Encoding UTF8 | ConvertFrom-Json).libraries.PSObject.Properties.Name
foreach ($dep in $deps) {
    $path = Join-Path $packages ($dep -replace '^runtimepack[.]','')
    if (Test-Path -LiteralPath $path) {
        foreach ($f in (Get-ChildItem -LiteralPath $path -File | Where-Object Name -Match '^(LICENSE|NOTICE|THIRD-?PARTY-?NOTICES)')) {
            Copy-Item $f.FullName (Join-Path "$app\licenses" (($dep -replace '/','-') + '-' + $f.Name))
        }
    }
}
$source = "InkboardPdfStudio-$Version-source.zip"
@"
Inkboard PDF Studio $Version for Windows x64
Copyright (c) 2026 xiaobaishiw. GNU AGPL version 3. No warranty.
Corresponding source and build instructions are in the accompanying $source.
See LICENSE.txt and licenses/ for terms and third-party notices.
PaddleOCR PP-OCRv6 tiny detection and compact small recognition (Apache-2.0, see licenses/PaddleOCR.md).
Microsoft ONNX Runtime (MIT).
Microsoft Visual C++ x64 Runtime (c) Microsoft Corporation. See licenses/VisualCpp.md.
PDFium binaries (c) 2017-2025 Benoit Blanchon (Apache-2.0).
Included dependencies:
$($deps -join [Environment]::NewLine)
"@ | Set-Content "$app\NOTICE.txt" -Encoding UTF8
$license = (Get-Content "$root\LICENSE" -Raw -Encoding UTF8).Replace('\','\\').Replace('{','\{').Replace('}','\}') -replace '\r?\n','\par '
'{\rtf1\ansi\fs18 Inkboard PDF Studio - GNU AGPL v3\par Source: ' + $source + '\par ' + $license + '}' | Set-Content "$PSScriptRoot\obj\License.rtf" -Encoding ASCII
$payloadFiles = @(& "$PSScriptRoot\generate-harvest.ps1" -PublishDir $app)
dotnet build "$PSScriptRoot\InkboardPdfStudio.wixproj" -c $Configuration "-p:AppVersion=$Version" "-p:Payload=$app" -o "$work\msi"
if ($LASTEXITCODE) { throw 'MSI build failed' }
$msi = @(Get-ChildItem "$work\msi" -Filter '*.msi' -Recurse)
if ($msi.Count -ne 1) { throw 'Expected exactly one MSI' }
# Reuse the actual MSI payload list so both editions have identical files.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$portable = "InkboardPdfStudio-$Version-win-x64"
$zipPath = Join-Path $work "$portable-portable.zip"
$archive = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($relative in $payloadFiles) {
        $entry = "$portable/" + $relative.Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, (Join-Path $app $relative), $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
    if (!$payloadFiles.Count) { throw 'Empty portable package' }
} finally {
    $archive.Dispose()
}
$sourcePath = Join-Path $work $source
& "$PSScriptRoot\pack-source.ps1" -Destination $sourcePath -Version $Version
foreach ($packagePath in $msi[0].FullName, $zipPath, $sourcePath) {
    $file = Copy-Item -LiteralPath $packagePath -Destination $release -PassThru
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)" | Set-Content -LiteralPath "$($file.FullName).sha256" -Encoding ASCII
    Write-Output $file.FullName
}

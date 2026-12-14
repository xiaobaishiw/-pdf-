param([string]$Configuration = 'Release', [version]$Version = '0.2.2')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$release = Join-Path $root "artifacts\release-$Version"
$work = Join-Path $release ([guid]::NewGuid().ToString('N'))
$app = Join-Path $work 'app'
$side = Join-Path $work 'sidecar'
$common = @('-c',$Configuration,'-r','win-x64','--self-contained','true',"-p:Version=$Version",'-p:DebugType=None')
dotnet publish "$root\src\InkboardPdfStudio\InkboardPdfStudio.csproj" @common -o $app
if ($LASTEXITCODE) { throw 'Application publish failed' }
dotnet publish "$root\tools\WinTabSidecar\WinTabSidecar.csproj" @common -o $side
if ($LASTEXITCODE) { throw 'WinTab publish failed' }
Copy-Item "$side\InkboardWinTabSidecar.*" $app
foreach ($item in 'pdfium.dll','libSkiaSharp.dll','x64\tesseract50.dll','x64\leptonica-1.82.0.dll','tessdata\eng.traineddata','tessdata\chi_sim.traineddata','InkboardWinTabSidecar.exe','coreclr.dll','PresentationFramework.dll') {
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
        foreach ($f in (Get-ChildItem -LiteralPath $path -File | Where-Object Name -Match '^(LICENSE|NOTICE|THIRD-PARTY-NOTICES)')) {
            Copy-Item $f.FullName (Join-Path "$app\licenses" (($dep -replace '/','-') + '-' + $f.Name))
        }
    }
}
$source = "https://github.com/xiaobaishiw/-pdf-/tree/v$Version"
@"
Inkboard PDF Studio $Version for Windows x64
Copyright (c) 2026 xiaobaishiw. GNU AGPL version 3. No warranty.
Corresponding source and build instructions: $source
See LICENSE.txt and licenses/ for terms and third-party notices.
Tesseract .NET (c) 2012-2020 Charles Weld, Tesseract OCR and language data (Apache-2.0).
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
foreach ($packagePath in $msi[0].FullName, $zipPath) {
    $file = Copy-Item -LiteralPath $packagePath -Destination $release -PassThru
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)" | Set-Content -LiteralPath "$($file.FullName).sha256" -Encoding ASCII
    Write-Output $file.FullName
}

param(
    [string]$PublishDir = "..\artifacts\publish",
    [string]$OutputFile = ".\HarvestedFiles.wxs"
)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$publishPath = [System.IO.Path]::GetFullPath((Join-Path $scriptDir $PublishDir))
$outputPath = [System.IO.Path]::GetFullPath((Join-Path $scriptDir $OutputFile))

$files = Get-ChildItem -Path $publishPath -Recurse -File |
    Where-Object {
        $relative = $_.FullName.Substring($publishPath.Length).TrimStart('\')
            $relative -notlike 'runtimes\linux-*' -and
            $relative -notlike 'runtimes\osx*' -and
            $relative -notlike 'runtimes\win-arm64\*' -and
            $relative -notlike 'runtimes\win-x86\*' -and
            $relative -notlike 'x86\*' -and
            $_.Name -notlike '*.old' -and
            $_.Name -notlike 'inkboard-*.log' -and
            $_.Name -notlike '*.inkboard'

    } |
    Sort-Object FullName

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('<?xml version="1.0" encoding="UTF-8"?>')
$lines.Add('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
$lines.Add('  <Fragment>')
$lines.Add('    <ComponentGroup Id="HarvestedPublishFiles" Directory="INSTALLFOLDER">')

function New-StableGuid([string]$text) {
    $md5 = [System.Security.Cryptography.MD5]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
        $hash = $md5.ComputeHash($bytes)
    }
    finally {
        $md5.Dispose()
    }

    $hash[6] = ($hash[6] -band 0x0F) -bor 0x30
    $hash[8] = ($hash[8] -band 0x3F) -bor 0x80
    return [System.Guid]::new($hash).ToString().ToUpperInvariant()
}

$index = 1
foreach ($file in $files) {
    $relative = $file.FullName.Substring($publishPath.Length).TrimStart('\')
    $source = $file.FullName.Replace('&', '&amp;')
    $componentId = "Cmp$index"
    $fileId = "Fil$index"
    $guid = New-StableGuid($relative)
    $lines.Add("      <Component Id=`"$componentId`" Guid=`"{$guid}`">")
    $lines.Add("        <File Id=`"$fileId`" Source=`"$source`" KeyPath=`"yes`" />")
    $lines.Add('      </Component>')
    $index++
}

$lines.Add('    </ComponentGroup>')
$lines.Add('  </Fragment>')
$lines.Add('</Wix>')

Set-Content -Path $outputPath -Value $lines -Encoding UTF8

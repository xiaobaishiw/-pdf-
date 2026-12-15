param([Parameter(Mandatory)][string]$PublishDir)
$ErrorActionPreference = 'Stop'
$publishPath = (Resolve-Path -LiteralPath $PublishDir).Path
$lines = [Collections.Generic.List[string]]::new()
$lines.Add('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment>')
$lines.Add('  <ComponentGroup Id="HarvestedPublishFiles" Directory="INSTALLFOLDER">')
foreach ($file in (Get-ChildItem -LiteralPath $publishPath -Recurse -File | Sort-Object FullName)) {
    $relative = $file.FullName.Substring($publishPath.Length + 1)
    if ($relative -match '^x86\\|[.](pdb|lib|old|log|inkboard)$') { continue }
    Write-Output $relative
    $subdir = Split-Path -Parent $relative
    $attribute = if ($subdir) { ' Subdirectory="' + [Security.SecurityElement]::Escape($subdir) + '"' } else { '' }
    $source = [Security.SecurityElement]::Escape($relative)
    $lines.Add(('    <Component Guid="*"{0}><File Source="$(var.Payload)\{1}" KeyPath="yes" /></Component>' -f $attribute,$source))
}
$lines.Add('  </ComponentGroup></Fragment></Wix>')
Set-Content -LiteralPath "$PSScriptRoot\obj\HarvestedFiles.wxs" -Value $lines -Encoding UTF8

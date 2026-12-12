param(
    [string]$Configuration = "Release"
)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $scriptDir "..\src\InkboardPdfStudio\InkboardPdfStudio.csproj"
$sidecarPath = Join-Path $scriptDir "..\tools\WinTabSidecar\WinTabSidecar.csproj"
$publishPath = Join-Path $scriptDir "..\artifacts\publish"

dotnet publish $projectPath -c $Configuration -o $publishPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet publish $sidecarPath -c $Configuration -o $publishPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$harvestScript = Join-Path $scriptDir "generate-harvest.ps1"
& $harvestScript -PublishDir "..\artifacts\publish" -OutputFile ".\HarvestedFiles.wxs"
exit $LASTEXITCODE

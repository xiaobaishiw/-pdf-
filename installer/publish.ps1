param(
    [string]$Configuration = "Release"
)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $scriptDir "..\src\InkboardPdfStudio\InkboardPdfStudio.csproj"
$publishPath = Join-Path $scriptDir "..\src\InkboardPdfStudio\bin\Release\net10.0-windows10.0.19041.0\publish"

dotnet publish $projectPath -c $Configuration -o $publishPath

param(
  [int]$Port = 4173
)

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Write-Host "Inkboard iPadOS debug server: http://localhost:$Port" -ForegroundColor Cyan
Set-Location $projectRoot
python -m http.server $Port

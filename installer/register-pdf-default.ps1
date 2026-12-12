param(
    [string]$ExecutablePath = (Join-Path (Split-Path -Parent $PSScriptRoot) "artifacts\publish\InkboardPdfStudio.exe")
)

$ErrorActionPreference = "Stop"
$exe = [System.IO.Path]::GetFullPath($ExecutablePath)
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw "InkboardPdfStudio.exe was not found: $exe"
}

$progId = "InkboardPdfStudio.Document"
$classes = "HKCU:\Software\Classes"
New-Item -Path "$classes\$progId\DefaultIcon" -Force | Out-Null
New-Item -Path "$classes\$progId\shell\open\command" -Force | Out-Null
Set-Item -Path "$classes\$progId" -Value "Inkboard PDF Studio Document"
Set-Item -Path "$classes\$progId\DefaultIcon" -Value "`"$exe`",0"
Set-Item -Path "$classes\$progId\shell\open\command" -Value "`"$exe`" `"%1`""
New-Item -Path "$classes\.pdf\OpenWithProgids" -Force | Out-Null
New-ItemProperty -Path "$classes\.pdf\OpenWithProgids" -Name $progId -Value "" -PropertyType String -Force | Out-Null

Start-Process "ms-settings:defaultapps"

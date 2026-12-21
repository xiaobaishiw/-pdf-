# Run locally in PowerShell 7 after building PenReplay against both source trees.
# The harness does not send input to the desktop. No network or driver is needed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Before,
    [Parameter(Mandatory)][string] $After,
    [Parameter(Mandatory)][string] $Results,
    [ValidateRange(1,10)][int] $Pairs = 4,
    [switch] $QueueOnly,
    [string] $CadenceFile,
    [string] $SamplePdf
)
$ErrorActionPreference = 'Stop'
$baseline = (Resolve-Path -LiteralPath $Before).Path
$candidate = (Resolve-Path -LiteralPath $After).Path
if ($CadenceFile) { $CadenceFile = (Resolve-Path -LiteralPath $CadenceFile).Path }
if ($SamplePdf) {
    if ($CadenceFile -or $QueueOnly) { throw 'Use SamplePdf by itself with two remote-pen builds.' }
    $SamplePdf = (Resolve-Path -LiteralPath $SamplePdf).Path
}
if ($baseline -eq $candidate) { throw 'Use independent binaries.' }
$files = foreach ($exe in @($baseline, $candidate)) {
    $file = Join-Path (Split-Path -Parent $exe) 'InkboardPdfStudio.dll'
    Get-FileHash -LiteralPath $file -Algorithm SHA256
}
if ($files[0].Hash -eq $files[1].Hash) { throw 'Both processes would use the same Inkboard DLL.' }
if (Test-Path -LiteralPath $Results) { throw 'Use a new result directory for each comparison.' }
$root = (New-Item -ItemType Directory -Path $Results).FullName
$files | Export-Csv -LiteralPath (Join-Path $root 'assemblies.csv') -Encoding utf8
$scratch = (New-Item -ItemType Directory -Path (Join-Path $root 'scratch')).FullName
$rows = [Collections.Generic.List[object]]::new()
function Add-SessionStatistics([string]$build, [string]$pair, [array]$samples) {
    foreach ($series in ($samples | Group-Object name)) {
        [double[]]$values = foreach ($item in $series.Group) {
            [double]::Parse($item.ms,[Globalization.CultureInfo]::InvariantCulture)
        }
        [Array]::Sort($values)
        $n = $values.Length
        $rows.Add([pscustomobject]@{
            build=$build
            pair=$pair
            name=$series.Name
            n=$n
            p50_ms=$values[[int][math]::Ceiling($n*0.50)-1]
            p95_ms=$values[[int][math]::Ceiling($n*0.95)-1]
            p99_ms=$values[[int][math]::Ceiling($n*0.99)-1]
            max_ms=$values[-1]
            over_8_33_ms=@($values.Where({$_ -gt (1000.0/120)})).Count
        })
    }
}
for ($pair=1; $pair -le $Pairs; $pair++) {
    $order = if ($pair % 2) { @('before','after') } else { @('after','before') }
    foreach ($build in $order) {
        $basePath = Join-Path $root "$build-$pair"
        $exe = if ($build -eq 'before') { $baseline } else { $candidate }
        $options = @("$basePath.csv")
        if ($SamplePdf -or $build -eq 'after') { $options += '--remote-pen' }
        if ($SamplePdf) { $options += @('--ink-samples', $SamplePdf) }
        if ($QueueOnly) { $options += '--queue-only' }
        if ($CadenceFile) { $options += @('--cadence-ms', $CadenceFile) }
        Write-Output "$(Get-Date -Format o) Running $build $pair/$Pairs"
        $tmpWas, $tempWas = $env:TMP, $env:TEMP
        try {
            $env:TMP = $env:TEMP = $scratch
            & $exe @options *> "$basePath.log"
        } finally {
            $env:TMP = $tmpWas
            $env:TEMP = $tempWas
        }
        if ($LASTEXITCODE -ne 0) { throw "Replay failed, see $basePath.log" }
        $log = Get-Content -LiteralPath "$basePath.log" -Raw
        $canvas = if ($SamplePdf -or $build -eq 'after') { 'PenInkCanvas' } else { 'InkCanvas' }
        if ($log -notmatch "canvas=$canvas" -or ($SamplePdf -and $log -notmatch 'Mode=remote')) {
            throw "Unexpected production assembly in $basePath.log"
        }
        Get-Content -LiteralPath "$basePath.log" | Select-String 'Timer |^UI idle-timer |^UI cadence ' | ForEach-Object Line
        Add-SessionStatistics $build "$pair" @(Import-Csv -LiteralPath "$basePath.csv")
    }
}
foreach ($build in @('before','after')) {
    $samples = foreach ($pair in 1..$Pairs) { Import-Csv -LiteralPath (Join-Path $root "$build-$pair.csv") }
    Add-SessionStatistics $build 'pooled' $samples
}
$rows | Export-Csv -LiteralPath (Join-Path $root 'summary.csv') -Encoding utf8
$rows | Where-Object { $_.pair -eq 'pooled' -and
    $_.name -match '^(idle-snapshot-|idle-timer-post-|tip-post-|no-hit|erase-early|small-timer-post-|cadence-|sample-ink-)' } |
    Sort-Object name,build | Format-Table build,name,n,p50_ms,p95_ms,p99_ms,over_8_33_ms -AutoSize

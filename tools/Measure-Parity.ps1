# Reconcile the manually reviewed inventory against the pinned local Java tree.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$repo = Join-Path $root 'original_neuro_pet_repo'
$rev = '72de5b6151cb768704873d6d011ded3c355173cb'
function Read-JavaReference([string]$name) {
    $java = git -C $repo show "${rev}:source/src/com/group_finity/mascot/neuro/$name.java"
    if ($LASTEXITCODE) { throw "Cannot read $name.java at $rev" }
    return $java -join [Environment]::NewLine
}
function Get-DirectKeys([string]$java, [string]$pattern) {
    foreach ($m in [regex]::Matches($java, $pattern)) { $m.Groups[1].Value }
}
$config = Read-JavaReference 'NeuroCfg'
$settings = @(Get-DirectKeys $config 'DEFAULTS\.put\("([^"]+)"')
foreach ($loop in [regex]::Matches($config, 'for\s*\(String k : new String\[\]\{([^}]+)\}\)\s*DEFAULTS\.put\(k,')) {
    $settings += @(Get-DirectKeys $loop.Groups[1].Value '"([^"]+)"')
}
$commands = @(Get-DirectKeys (Read-JavaReference 'Brain') '\bt.equals\("([^"]+)"' |
    Where-Object { $_ -cne 'unknown' } | Sort-Object -CaseSensitive -Unique)
function Compare-Inventory($expected, $actual, $label) {
    $diff = Compare-Object -ReferenceObject @($expected) -DifferenceObject @($actual) -CaseSensitive
    if ($diff) { throw "$label mismatch $($diff | Out-String)" }
}
$test = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'tests/NeuroPet.ParitySmoke/JavaRequestTests.cs')
Compare-Inventory $commands @(Get-DirectKeys $test '(?m)^\s*\("([a-z]+)", "') 'English command tests'
$doc = Get-Content -Encoding UTF8 -LiteralPath (Join-Path $root 'PARITY_AUDIT.md')
$items = foreach ($line in $doc) {
    if ($line -notmatch '^\| (Settings|Commands) \| [A-Za-z]') { continue }
    $parts = ($line -split '\|').Trim()
    if ($parts.Count -ne 7 -or $parts[2] -cnotin 'Matched','Partial','Missing','Excluded') { throw "Invalid row $line" }
    if ($parts[2] -in 'Matched','Partial') {
        if ($parts[4] -notmatch '\]\((src/[^)]+\.cs)\)' -or !(Test-Path -LiteralPath (Join-Path $root $Matches[1]))) {
            throw "Missing evidence $line"
        }
    }
    foreach ($key in $parts[3].Split(' ')) {
        [pscustomobject]@{ Scope = $parts[1]; Status = $parts[2]; Key = $key }
    }
}
Compare-Inventory $settings ($items | Where-Object Scope -eq Settings).Key 'Settings'
Compare-Inventory $commands ($items | Where-Object Scope -eq Commands).Key 'Commands'
foreach ($scope in 'Settings','Commands','Combined') {
    $group = @($items | Where-Object { $scope -eq 'Combined' -or $_.Scope -eq $scope })
    $matched = @($group | Where-Object Status -eq Matched).Count
    $partial = @($group | Where-Object Status -eq Partial).Count
    $missing = @($group | Where-Object Status -eq Missing).Count
    $excluded = @($group | Where-Object Status -eq Excluded).Count
    $total = $group.Count - $excluded
    $rate = (100.0 * $matched / $total).ToString('F1', [Globalization.CultureInfo]::InvariantCulture)
    $summary = "| $scope | $matched | $partial | $missing | $excluded | $total | $rate% |"
    $summary
    if ($doc -cnotcontains $summary) { throw "Update the $scope summary in PARITY_AUDIT.md." }
}

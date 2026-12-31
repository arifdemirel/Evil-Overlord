[CmdletBinding()]
param(
    [ValidateRange(1, 20)] [int]$Repeat = 1,
    [switch]$Ui
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $logs = New-Item -ItemType Directory -Force -Path 'artifacts/native-tests'
    function Invoke-LoggedChecks([string]$Name, [string[]]$Arguments) {
        $log = Join-Path $logs.FullName "$Name.log"
        # Windows PowerShell wraps a native program's stderr as ErrorRecord.
        # Capture the failure in the log before reporting its exit code.
        $ErrorActionPreference = 'Continue'
        & dotnet @Arguments *> $log
        $ErrorActionPreference = 'Stop'
        if ($LASTEXITCODE) {
            Get-Content -LiteralPath $log -Tail 15 | Write-Host
            throw "$Name failed. See $log"
        }
        $count = @(Select-String -Pattern '^PASS ' -LiteralPath $log).Count
        if (!$count) { throw "No passing checks recorded in $log" }
        Write-Host "$Name passed $count automated checks. See $log"
    }

    dotnet build tests/NeuroPet.ParitySmoke -c Release -m:1 --nologo -p:NativeOnly=true
    if ($LASTEXITCODE) { throw 'Native build failed' }
    $suite = @('tests/NeuroPet.ParitySmoke/bin/Release/net10.0-windows/NeuroPet.ParitySmoke.dll', '--native')
    if ($Ui) { $suite += '--ui' }
    foreach ($i in 1..$Repeat) {
        Invoke-LoggedChecks "native-$i" $suite
    }
    Invoke-LoggedChecks 'release' @('run','--project','tools/Release','-c','Release','--','test')
    if (Test-Path -LiteralPath 'original_neuro_pet_repo/.git') {
        & ./tools/Measure-Parity.ps1
    } else {
        Write-Warning 'Skipped the inventory comparison. The Java reference checkout is absent.'
    }
} finally {
    Pop-Location
}

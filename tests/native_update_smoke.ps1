$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$fixture=Join-Path $PSScriptRoot ('update-fixture-'+[guid]::NewGuid().ToString('N'))
$files=@('NeuroPet.App.exe','NeuroPet.App.dll','NeuroPet.Core.dll','NeuroPet.App.pdb','NeuroPet.Core.pdb','NeuroPet.App.deps.json','NeuroPet.App.runtimeconfig.json')
$live=Join-Path $fixture 'native'
$pending=Join-Path $fixture '.native-update'
$helper=Join-Path $fixture 'tools/native_update.ps1'
function Check($ok,$message){if(!$ok){throw $message}; Write-Host "PASS $message"}
function Run($action,[bool]$success=$true) {
    $batch=Join-Path $fixture 'quick_start.bat'
    switch($action) {
        'Seal' { & powershell.exe -NoProfile -File $helper -Action Seal }
        'Status' { & $batch --status }
        'Apply' { & $batch --apply-only }
        'Rollback' { & $batch --rollback }
    }
    if (($LASTEXITCODE -eq 0) -ne $success) {throw "Unexpected result for $action"}
}
function HasVersion($version) {
    foreach($file in $files){if((Get-Content -LiteralPath (Join-Path $live $file) -Raw) -ne "$version-$file"){return $false}}
    return $true
}
try {
    New-Item -ItemType Directory -Path $live,$pending,(Split-Path -Parent $helper) | Out-Null
    Copy-Item -LiteralPath (Join-Path $root 'tools/native_update.ps1') -Destination $helper
    $candidate=Join-Path $root 'quick_start.bat'

    Copy-Item -LiteralPath $candidate -Destination (Join-Path $fixture 'quick_start.bat')
    foreach($file in $files){
        [IO.File]::WriteAllText((Join-Path $live $file),"old-$file")
        [IO.File]::WriteAllText((Join-Path $pending $file),"new-$file")
    }
    [IO.File]::WriteAllText((Join-Path $live 'settings.json'),'private fixture')
    [IO.File]::WriteAllText((Join-Path $pending 'ready.txt'),'fixture')
    Run Seal
    Run Status
    [IO.File]::WriteAllText((Join-Path $pending 'NeuroPet.Core.dll'),'damaged')
    Run Apply $false
    Check (HasVersion old) 'corrupt stage is rejected without changing installation'
    [IO.File]::WriteAllText((Join-Path $pending 'NeuroPet.Core.dll'),'new-NeuroPet.Core.dll')
    Run Apply
    Check ((HasVersion new) -and !(Test-Path -LiteralPath (Join-Path $pending 'ready.txt'))) 'verified update applies all seven binaries'
    Check ((Get-Content -LiteralPath (Join-Path $live 'settings.json') -Raw) -eq 'private fixture') 'update preserves profile'
    Run Status
    Check (Test-Path -LiteralPath (Join-Path $pending 'startup.txt')) 'first launch is monitored after applying an update'
    # Both fixture executables are deliberately invalid text files. The first
    # must restore the prior bytes, and the second must report failure once.
    & powershell.exe -NoProfile -File $helper -Action Launch
    Check ($LASTEXITCODE -ne 0 -and (HasVersion old) -and !(Test-Path -LiteralPath (Join-Path $pending 'startup.txt'))) 'failed launch rolls back once without a retry loop'
    [IO.File]::WriteAllText((Join-Path $pending 'ready.txt'),'fixture')
    Run Apply
    Run Rollback
    Check (HasVersion old) 'rollback restores the complete prior build'
    Run Rollback
    Check (HasVersion new) 'rollback can restore the newer snapshot again'
    $previous=(Get-Content -LiteralPath (Join-Path $pending 'previous.txt') -Raw).Trim()
    [IO.File]::WriteAllText((Join-Path $pending 'transaction.txt'),$previous)
    [IO.File]::WriteAllText((Join-Path $live 'NeuroPet.Core.dll'),'partial')
    Run Apply
    Check ((HasVersion old) -and !(Test-Path -LiteralPath (Join-Path $pending 'transaction.txt'))) 'interrupted update recovers the complete backup'
    Check ((Get-Content -LiteralPath (Join-Path $live 'settings.json') -Raw) -eq 'private fixture') 'rollback and recovery preserve profile'
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $exe=Join-Path $pending 'NeuroPet.App.exe'
    & $compiler /nologo /target:winexe "/out:$exe" (Join-Path $PSScriptRoot 'StartupProbe.cs')
    if($LASTEXITCODE -ne 0) {throw 'Cannot compile the startup probe'}
    [IO.File]::WriteAllText((Join-Path $pending 'ready.txt'),'fixture')
    Run Seal
    Run Apply
    $stall=Join-Path $live 'stall.txt'
    $check=Join-Path $pending 'startup.txt'
    [IO.File]::WriteAllText($stall,'only the first tick')
    foreach ($stalled in @($true,$false)) {
        if (!$stalled) { Remove-Item -LiteralPath $stall }
        & powershell.exe -NoProfile -File $helper -Action Launch
        $result=$LASTEXITCODE
        # Let the isolated probe finish on its own before the next launch or cleanup.
        Get-Process -Name NeuroPet.App -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq (Join-Path $live 'NeuroPet.App.exe') } | Wait-Process -Timeout 20
        if ($stalled) {
            Check ($result -ne 0 -and (Test-Path -LiteralPath $check)) 'stale startup heartbeat leaves verification pending'
        } else {
            Check ($result -eq 0 -and !(Test-Path -LiteralPath $check)) 'fresh UI heartbeat confirms the update'
        }
    }
} finally {
    if(Test-Path -LiteralPath $fixture){
        $resolved=(Resolve-Path -LiteralPath $fixture).Path
        if($resolved.StartsWith((Resolve-Path -LiteralPath $PSScriptRoot).Path+'\update-fixture-',[StringComparison]::OrdinalIgnoreCase)){
            Remove-Item -LiteralPath $resolved -Recurse -Force
        } else { throw 'Unexpected fixture path; cleanup refused.' }
    }
}
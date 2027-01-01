# Exercise the installed helper without running the real pet or accessing GitHub.
$ErrorActionPreference='Stop'
$fixture=Join-Path $PSScriptRoot ('standalone-fixture-'+[guid]::NewGuid().ToString('N'))
$live=Join-Path $fixture 'installed'
$pending=Join-Path $live '.native-update'
$helper=Join-Path $live 'tools\standalone_update.ps1'
function Invoke-TestUpdate([string]$Action, [bool]$ExpectSuccess=$true) {
    & powershell.exe -NoProfile -File $helper -Action $Action
    if (($LASTEXITCODE -eq 0) -ne $ExpectSuccess){throw "Unexpected result for $Action"}
}
function Assert-TestState([bool]$ok,[string]$message) {
    if (!$ok){throw $message}
    Write-Host "PASS $message"
}
function Test-Version([int]$version) {
    foreach ($file in 'NeuroPet.App.dll','NeuroPet.Core.dll'){
        if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $live $file)).Version.Major -ne $version){return $false}
    }
    return $true
}
try {
    New-Item -ItemType Directory -Path $pending,(Split-Path -Parent $helper) | Out-Null
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) 'tools\native_update.ps1') -Destination $helper
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /target:winexe "/out:$live\NeuroPet.App.exe" (Join-Path $PSScriptRoot 'StartupProbe.cs')
    if($LASTEXITCODE){throw 'Startup probe build failed.'}
    foreach($file in 'settings.json','companion.json','coreclr.dll','NeuroPet.App.deps.json','NeuroPet.App.runtimeconfig.json'){
        [IO.File]::WriteAllText((Join-Path $live $file),'original')
    }
    foreach ($v in 1,2) {
        $folder=if($v -eq 1){$live}else{$pending}
        $source=Join-Path $fixture 'probe.cs'
        [IO.File]::WriteAllText($source,('[assembly:System.Reflection.AssemblyVersion("'+$v+'.0.0.0")] public class Fixture {}'))
        & $compiler /nologo /target:library "/out:$folder\NeuroPet.App.dll" $source
        if($LASTEXITCODE){throw 'Library probe build failed.'}
        Copy-Item -LiteralPath "$folder\NeuroPet.App.dll" -Destination "$folder\NeuroPet.Core.dll"
    }
    $ready=Join-Path $pending 'ready.txt'
    $startup=Join-Path $pending 'startup.txt'
    [IO.File]::WriteAllText($ready,'1.0.0')
    Invoke-TestUpdate Seal
    Invoke-TestUpdate Apply
    Assert-TestState ((Test-Version 1) -and !(Test-Path $ready)) 'same version cannot replace an installed build'
    [IO.File]::WriteAllText($ready,'2.0.0')
    [IO.File]::AppendAllText("$pending\NeuroPet.Core.dll",'damage')
    Invoke-TestUpdate Apply $false
    Assert-TestState ((Test-Version 1) -and !(Test-Path $ready)) 'bad hashes leave the desktop shortcut usable'
    Copy-Item -LiteralPath "$pending\NeuroPet.App.dll" -Destination "$pending\NeuroPet.Core.dll" -Force
    [IO.File]::WriteAllText($ready,'2.0.0')
    Invoke-TestUpdate Apply
    Assert-TestState ((Test-Version 2) -and (Test-Path $startup)) 'both standalone libraries update without portable files'
    [IO.File]::WriteAllText("$live\fail.txt",'fail first launch')
    Invoke-TestUpdate Launch
    Assert-TestState ((Test-Version 1) -and !(Test-Path $startup)) 'failed startup automatically restores both standalone libraries'
    [IO.File]::WriteAllText($ready,'2.0.0')
    Invoke-TestUpdate Apply
    Invoke-TestUpdate Rollback
    Assert-TestState (Test-Version 1) 'standalone manual rollback restores the prior version'
    foreach($file in 'settings.json','companion.json','coreclr.dll','NeuroPet.App.deps.json','NeuroPet.App.runtimeconfig.json'){
        Assert-TestState ([IO.File]::ReadAllText((Join-Path $live $file)) -eq 'original') "preserved $file"
    }
} finally {
    if(Test-Path -LiteralPath $fixture){
        $resolved=(Resolve-Path -LiteralPath $fixture).Path
        if($resolved -ne $fixture -or (Split-Path -Parent $resolved) -ne $PSScriptRoot -or
           (Split-Path -Leaf $resolved) -notmatch '^standalone-fixture-[a-f0-9]{32}$' -or
           ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Invalid fixture folder'}
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

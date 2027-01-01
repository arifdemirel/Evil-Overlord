param([ValidateSet('Seal','Status','Apply','Rollback','Launch','Restart')][string]$Action='Status',[int]$WaitForId=0)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$standalone=(Split-Path -Leaf $PSCommandPath) -eq 'standalone_update.ps1'
$live=if($standalone){$root}else{Join-Path $root 'native'}
$pending=Join-Path $root '.native-update'
$ready=Join-Path $pending 'ready.txt'
$previous=Join-Path $pending 'previous.txt'
$journal=Join-Path $pending 'transaction.txt'
$startup=Join-Path $pending 'startup.txt'
$files=@('NeuroPet.App.exe','NeuroPet.App.dll','NeuroPet.Core.dll','NeuroPet.App.pdb','NeuroPet.Core.pdb','NeuroPet.App.deps.json','NeuroPet.App.runtimeconfig.json')
if($standalone){
    $files=@('NeuroPet.App.dll','NeuroPet.Core.dll')
    if(!(Test-Path -LiteralPath (Join-Path $live 'coreclr.dll') -PathType Leaf)){throw 'Standalone runtime missing.'}
}
if((Test-Path -LiteralPath $pending) -and ((Get-Item -LiteralPath $pending -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){
    throw 'Unexpected update folder link.'
}
$utf8=[Text.UTF8Encoding]::new($false)
function WriteAtomic([string]$path,[string]$value) {
    $temp=$path+'.tmp'
    [IO.File]::WriteAllText($temp,$value,$utf8)
    if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp,$path,($path+'.replace-old')); Remove-Item -LiteralPath ($path+'.replace-old') -ErrorAction SilentlyContinue }
    else { [IO.File]::Move($temp,$path) }
}
function Sha256([string]$path) {
    $algorithm=[Security.Cryptography.SHA256]::Create()
    $stream=[IO.File]::OpenRead($path)
    try { return ([BitConverter]::ToString($algorithm.ComputeHash($stream))).Replace('-','') }
    finally { $stream.Dispose(); $algorithm.Dispose() }
}
function ReadHashes([string]$directory) {
    $manifest=Join-Path $directory 'sha256.json'
    if(!(Test-Path -LiteralPath $manifest -PathType Leaf)){throw 'Update checksum manifest missing.'}
    $hashes=Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    foreach($file in $files){
        $property=$hashes.PSObject.Properties[$file]
        $path=Join-Path $directory $file
        if (!$property -or $property.Value -notmatch '^[A-Fa-f0-9]{64}$' -or
            !(Test-Path -LiteralPath $path -PathType Leaf) -or
            (Sha256 $path) -ne $property.Value) { throw "Checksum mismatch or missing file: $file" }
    }
    return $hashes
}
function Seal([string]$directory) {
    $hashes=[ordered]@{}
    foreach($file in $files){
        $path=Join-Path $directory $file
        $hashes[$file]=(Sha256 $path)
    }
    WriteAtomic (Join-Path $directory 'sha256.json') ($hashes | ConvertTo-Json)
}
function RequireClosed {
    if(Get-Process -Name NeuroPet.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $live 'NeuroPet.App.exe') }) {
        throw 'Exit the other copy of this installation and reopen Evil Pet.'
    }
}
function Snapshot {
    $id=[Guid]::NewGuid().ToString('N')
    $directory=Join-Path $pending ('backups\'+$id)
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    foreach($file in $files){Copy-Item -LiteralPath (Join-Path $live $file) -Destination (Join-Path $directory $file)}
    Seal $directory
    $hashes=ReadHashes $directory
    foreach($file in $files){
        if ((Sha256 (Join-Path $live $file)) -ne $hashes.PSObject.Properties[$file].Value) {
            throw "Installed binary changed while making backup: $file"
        }
    }
    return $id
}
function BackupPath([string]$id) {
    if ($id -notmatch '^[a-f0-9]{32}$') { throw 'Invalid recovery snapshot identifier.' }
    return (Join-Path $pending ('backups\'+$id))
}
function Install([string]$directory) {
    $hashes=ReadHashes $directory
    RequireClosed
    foreach($file in $files){
        $destination=Join-Path $live $file
        $temp=$destination+'.update-tmp'
        Copy-Item -LiteralPath (Join-Path $directory $file) -Destination $temp -Force
        if ((Sha256 $temp) -ne $hashes.PSObject.Properties[$file].Value) {
            throw "Temporary copy failed verification: $file"
        }
        if ([IO.File]::Exists($destination)) { [IO.File]::Replace($temp,$destination,($destination+'.replace-old')); Remove-Item -LiteralPath ($destination+'.replace-old') -ErrorAction SilentlyContinue }
        else { [IO.File]::Move($temp,$destination) }
    }
    foreach($file in $files) {
        if ((Sha256 (Join-Path $live $file)) -ne $hashes.PSObject.Properties[$file].Value) {
            throw "Installed checksum mismatch: $file"
        }
    }
}
function StartNative([string]$token="") {
    $info=[Diagnostics.ProcessStartInfo]::new()
    $info.FileName=Join-Path $live 'NeuroPet.App.exe'
    $info.WorkingDirectory=$live
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    if ($token) { $info.EnvironmentVariables['EVILPET_STARTUP_CHECK']=$token }
    return [Diagnostics.Process]::Start($info)
}
function Recover {
    if (!(Test-Path -LiteralPath $journal)) { return }
    $id=(Get-Content -LiteralPath $journal -Raw).Trim()
    Install (BackupPath $id)
    Remove-Item -LiteralPath $journal
    if(Test-Path -LiteralPath $startup){Remove-Item -LiteralPath $startup}
    Write-Host 'Recovered the last complete native build.'
}
if ($Action -eq 'Restart') {
    if ($WaitForId -le 0) { throw 'Expected the ID of the closing pet.' }
    $old=Get-Process -Id $WaitForId -ErrorAction SilentlyContinue
    if ($old -and !$old.WaitForExit(30000)) {throw 'Close Evil Pet and reopen it to retry.'}
    # Launch the same verified installation path as the desktop shortcut.
    try {
        if ((Test-Path -LiteralPath $ready) -or (Test-Path -LiteralPath $journal)) {
            & "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -Action Apply
            if ($LASTEXITCODE -ne 0) { throw 'Update could not be applied. Close other copies and reopen Evil Pet.' }
        }
        if (Test-Path -LiteralPath $startup) {
            & "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -Action Launch
            if ($LASTEXITCODE -ne 0) { throw 'Startup could not be confirmed. Reopen Evil Pet to retry.' }
        } else { $new=StartNative; $new.Dispose() }
    } catch {
        Add-Type -AssemblyName PresentationFramework
        $null=[Windows.MessageBox]::Show($_.Exception.Message,'Evil Pet')
        exit 1
    }
    exit 0
}
$lock=$null
try {
    if (!(Test-Path -LiteralPath $pending -PathType Container)) {
        if ($Action -in @('Status','Apply')) { Write-Host 'No staged update.'; exit 0 }
        throw 'No local update directory.'
    }
    $lock=[IO.File]::Open((Join-Path $pending 'update.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    switch($Action) {
        'Seal' {
            if(!(Test-Path -LiteralPath $ready)){throw 'No staged update to seal.'}
            if(Test-Path -LiteralPath $journal){throw 'Recover the interrupted update first.'}
            Seal $pending
            $null=ReadHashes $pending
            Write-Host 'Local SHA-256 manifest saved.'
        }
        'Status' {
            if(Test-Path -LiteralPath $journal){Write-Host 'Interrupted update will be recovered on next launch.'}
            if(Test-Path -LiteralPath $startup){Write-Host 'First-launch UI verification is pending.'}
            if(Test-Path -LiteralPath $ready){$null=ReadHashes $pending; Write-Host 'Verified update is ready for the next launch.'}
            else {Write-Host 'No staged update.'}
            if(Test-Path -LiteralPath $previous){
                $null=ReadHashes (BackupPath ((Get-Content -LiteralPath $previous -Raw).Trim()))
                Write-Host 'Previous native build is available for rollback.'
            }
        }
        'Launch' {
            RequireClosed
            if(Test-Path -LiteralPath $journal){throw 'Finish the interrupted update first.'}
            $id=(Get-Content -LiteralPath $startup -Raw).Trim()
            $source=BackupPath $id
            if($id -ne (Get-Content -LiteralPath $previous -Raw).Trim()){throw 'Unexpected startup snapshot.'}
            $null=ReadHashes $source
            $failed=$false
            $token=[Guid]::NewGuid().ToString('N')
            $pulse=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,('Local\EvilPet.Startup.'+$token))
            $process=$null
            try {
                try { $process=StartNative $token } catch { $failed=$true }
                if (!$failed) {
                    # Require a fresh UI tick near the end, not just an early signal from a window that later hung.
                    $exited=$process.WaitForExit(9500)
                    if (!$exited) {
                        $null=$pulse.Reset()
                        $exited=$process.WaitForExit(2500)
                    }
                    if ($exited) { $failed=$process.ExitCode -ne 0 }
                    elseif (!$pulse.WaitOne(0)) {
                        throw 'The updated pet has not confirmed UI input yet. Close it normally and reopen it to retry or run the updater with -Action Rollback.'
                    }
                }
            } finally {
                if ($process) { $process.Dispose() }
                $pulse.Dispose()
            }
            if($failed){
                RequireClosed
                WriteAtomic $journal $id
                Recover
                Write-Host 'Startup failed. Restored the previous build.'
                $restored=StartNative
                $restored.Dispose()
            } else { Remove-Item -LiteralPath $startup }
        }
        default {
            RequireClosed
            Recover
            if ($Action -eq 'Apply') {
                if(!(Test-Path -LiteralPath $ready)){Write-Host 'No staged update.'; break}
                if($standalone){
                    $installed=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $live 'NeuroPet.App.dll')).Version
                    $offered=[version]((Get-Content -LiteralPath $ready -Raw).Trim())
                    if($offered -le $installed){
                        Remove-Item -LiteralPath $ready
                        Write-Host 'The installer already supplied this version or a newer one.'
                        break
                    }
                }
                $source=$pending
            } else {
                if(!(Test-Path -LiteralPath $previous)){throw 'No previous native build to restore.'}
                $source=BackupPath ((Get-Content -LiteralPath $previous -Raw).Trim())
            }
            try { $null=ReadHashes $source }
            catch {
                if ($standalone -and $Action -eq 'Apply') {
                    # Never trap the desktop shortcut in a restart loop on a damaged download.
                    Remove-Item -LiteralPath $ready
                }
                throw
            }
            $id=Snapshot
            WriteAtomic $journal $id
            try {
                Install $source
                WriteAtomic $previous $id
                if ($Action -eq 'Apply') {WriteAtomic $startup $id}
                elseif(Test-Path -LiteralPath $startup){Remove-Item -LiteralPath $startup}
                if(Test-Path -LiteralPath $ready){Remove-Item -LiteralPath $ready}
                Remove-Item -LiteralPath $journal
            } catch {
                $failure=$_
                Recover
                throw $failure
            }
            if($Action -eq 'Apply'){Write-Host 'Verified Evil Pet update applied.'}
            else {Write-Host 'Previous native build restored.'}
            Write-Host 'Settings, memories and assets were left intact.'
        }
    }
} catch {
    Write-Host ("Native update stopped: "+$_.Exception.Message)
    exit 1
} finally { if($lock){$lock.Dispose()} }

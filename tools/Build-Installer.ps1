# Build a self-contained Evil Pet installer (Inno Setup 6).
#
#   powershell -ExecutionPolicy Bypass -File tools\Build-Installer.ps1
#   powershell -ExecutionPolicy Bypass -File tools\Build-Installer.ps1 -Version 2027.1.13
#   powershell -ExecutionPolicy Bypass -File tools\Build-Installer.ps1 -Sign
#
# -Sign signs the installer and uninstaller via Inno Setup's SignTool using a
# code-signing certificate named "Evil Pet Dev" in Cert:\CurrentUser\My (create
# one with New-SelfSignedCertificate -Type CodeSigningCert). A self-signed dev
# cert proves authorship but does not remove SmartScreen warnings for other
# people; swap in an OV/EV or Azure Trusted Signing cert for distribution.
#
# Steps: publish win-x64 self-contained (bundles the .NET 10 runtime and the
# curated assets\NeuroPet tree) -> verify asset sentinels -> compile
# installer/EvilPet.iss with ISCC (installing Inno Setup via winget if needed).
# The target machine needs no .NET SDK/runtime, Java or Python for the core pet.
# Live Voice is offered separately at first launch. Its download supplies
# the Python runtime. Whisper dictation is an independent optional component.

param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = "2027.1.13",
    [ValidatePattern('^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$')][string]$UpdateRepository = 'arifdemirel/Evil-Overlord',
    [string]$UpdatePublicKeyFile = (Join-Path $PSScriptRoot '..\installer\update-public-key.txt'),
    [string]$ContentDirectory = (Join-Path $PSScriptRoot '..\artifacts\reviewed-content'),
    [switch]$Sign
)
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$updateKey = (Get-Content -LiteralPath $UpdatePublicKeyFile -Raw).Trim()
if ([Convert]::FromBase64String($updateKey).Length -lt 256) { throw 'Expected the release verification public key.' }
$Stage = Join-Path $Root "installer_output\stage-$Version"
$Iss = Join-Path $Root "installer\EvilPet.iss"
$OutExe = Join-Path $Root "installer_output\EvilPet-Setup-$Version-win-x64.exe"

& {
    Write-Host "Publishing self-contained win-x64 build..." -ForegroundColor Cyan
    foreach ($line in Get-Content -LiteralPath (Join-Path $Root 'installer\content-sha256.txt')) {
        $digest, $name = $line -split '  '
        if ((Get-FileHash -LiteralPath (Join-Path $ContentDirectory $name) -Algorithm SHA256).Hash -ne $digest) {
            throw "Expected reviewed release content for $name."
        }
    }
    if (Test-Path -LiteralPath $Stage) {
        $output = Get-Item -LiteralPath (Join-Path $Root 'installer_output')
        $previous = Get-Item -LiteralPath $Stage
        if ($previous.FullName -ne $Stage -or $previous.Parent.FullName -ne $output.FullName -or
            (($previous.Attributes -bor $output.Attributes) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Unexpected standalone build path.'
        }
        Remove-Item -LiteralPath $previous.FullName -Recurse -Force
    }
    dotnet publish "$Root\src\NeuroPet.App\NeuroPet.App.csproj" `
        -c Release -r win-x64 --self-contained true `
        -p:NativeOnly=true -p:AppOnly=true -p:Version=$Version `
        "-p:UpdateRepository=$UpdateRepository" "-p:UpdatePublicKey=$updateKey" `
        -p:PublishSingleFile=false -p:SatelliteResourceLanguages=en -o $Stage
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }
    # Use the same reviewed pack as portable setup. Development art and songs stay local.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $ContentDirectory 'EvilPet-Assets.zip'), $Stage)
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $ContentDirectory 'EvilPet-Generated-Voices.zip'), (Join-Path $Stage 'assets\NeuroPet'))
    foreach ($file in 'LICENSE','DISTRIBUTION.md','src\NeuroPet.App\LICENSE.txt','notices\NeuroPet-Credits.md','notices\HQX-LGPL-3.0.txt','tools\Install-VoiceGpu.ps1') {
        $target = Join-Path $Stage $file
        $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target)
        Copy-Item -LiteralPath (Join-Path $Root $file) -Destination $target
    }
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget\packages' }
    $deps = Get-Content -Raw -LiteralPath (Join-Path $Stage 'NeuroPet.App.deps.json') | ConvertFrom-Json
    foreach ($runtime in 'Microsoft.NETCore.App','Microsoft.WindowsDesktop.App') {
        $pack = "$runtime.Runtime.win-x64"
        $versionEntry = @($deps.libraries.PSObject.Properties.Name | Where-Object { $_ -like "runtimepack.$pack/*" })
        if ($versionEntry.Count -ne 1) { throw "Expected one $pack runtime." }
        $package = Join-Path $packages ($versionEntry[0].Substring(12))
        $license = if ($runtime -eq 'Microsoft.NETCore.App') { 'LICENSE.TXT' } else { 'LICENSE' }
        Copy-Item -LiteralPath (Join-Path $package $license) -Destination (Join-Path $Stage "notices\$runtime-LICENSE.txt")
        $third = Join-Path $package 'THIRD-PARTY-NOTICES.TXT'
        if ($runtime -eq 'Microsoft.NETCore.App' -or (Test-Path -LiteralPath $third)) {
            Copy-Item -LiteralPath $third -Destination (Join-Path $Stage "notices\$runtime-THIRD-PARTY-NOTICES.txt")
        }
    }
}

# AssetPack.Ready() sentinels: the app skips its first-run setup dialog only
# when these exist under <install>\assets\NeuroPet.
dotnet run --project "$Root\tools\Release" -c Release -- verify-installer "$Stage\NeuroPet.App.dll" $Version $UpdateRepository $UpdatePublicKeyFile
if ($LASTEXITCODE) { throw 'Could not verify the standalone update channel.' }
$tools = New-Item -ItemType Directory -Force -Path (Join-Path $Stage 'tools')
Copy-Item -LiteralPath (Join-Path $Root 'tools\native_update.ps1') -Destination (Join-Path $tools.FullName 'standalone_update.ps1') -Force
$sentinels = @(
    "assets\NeuroPet\conf\neuro_lines.txt",
    "assets\NeuroPet\img\Eviling\shime1.png",
    "assets\NeuroPet\img\Neuron\shime1.png",
    "assets\NeuroPet\img\Tuteling\shime1.png",
    "assets\NeuroPet\img\Weuron\shime1.png"
)
foreach ($s in $sentinels) {
    if (-not (Test-Path (Join-Path $Stage $s))) { throw "Missing asset sentinel: $s" }
}
if (-not (Test-Path (Join-Path $Stage "NeuroPet.App.exe"))) { throw "NeuroPet.App.exe missing from stage." }
$unreviewed = Get-ChildItem -LiteralPath (Join-Path $Stage 'assets\NeuroPet\img') -Directory -Force |
    Where-Object { $_.Name -notin @('Eviling', 'Neuron', 'Tuteling', 'Weuron') }
if ($unreviewed) { throw "The installer stage includes unreviewed character folders. Rebuild from a clean stage." }
if (Test-Path -LiteralPath (Join-Path $Stage 'assets\NeuroPet\songs')) { throw 'Music is not part of the installer.' }
# The bundled base pack bypasses the portable app's first-run ZIP picker.
Set-Content -LiteralPath (Join-Path $Stage '.first-run-characters') -Value '1' -Encoding Ascii
# Voice lines: PetResources resolves every manifest.tsv entry under
# voice\en\<Character>\<stem>.m4a/.wav at runtime, so verify full coverage
# instead of trusting the publish glob.
$voiceDir = Join-Path $Stage "assets\NeuroPet\voice\en"
$manifest = Join-Path $voiceDir "manifest.tsv"
if (-not (Test-Path $manifest)) { throw "Missing voice manifest: $manifest" }
$missingVoice = 0; $voiceCount = 0
foreach ($line in Get-Content $manifest) {
    $p = $line -split "`t"
    if ($p.Count -ne 3 -or $p[0] -notin @("Neuron", "Eviling")) { continue }
    $stem = [System.IO.Path]::GetFileNameWithoutExtension($p[2])
    if (-not $stem) { continue }
    $voiceCount++
    $base = Join-Path (Join-Path $voiceDir $p[0]) $stem
    if (-not (Test-Path "$base.m4a") -and -not (Test-Path "$base.wav")) { $missingVoice++ }
}
if ($voiceCount -eq 0) { throw "Voice manifest has no Neuron/Eviling entries: $manifest" }
if ($missingVoice -gt 0) { throw "$missingVoice of $voiceCount voice clips missing from stage." }
Write-Host "Voice verified: $voiceCount clips present" -ForegroundColor Green
Write-Host "Stage verified: $((Get-ChildItem $Stage -Recurse | Measure-Object Length -Sum).Sum / 1MB) MB" -ForegroundColor Green

function Find-Iscc {
    $candidates = @(
        "$Root\..\appdata\local\Programs\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\appdata\local\Programs\Inno Setup 6\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    # Last resort: winget per-user installs can nest under a local appdata tree.
    $found = Get-ChildItem "$env:LOCALAPPDATA" -Recurse -Filter ISCC.exe -Depth 5 -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($found) { return $found.FullName }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    Write-Host "Inno Setup not found; installing via winget..." -ForegroundColor Yellow
    winget install --id JRSoftware.InnoSetup -e --accept-source-agreements --accept-package-agreements
    $iscc = Find-Iscc
}
if (-not $iscc) { throw "ISCC.exe still not found. Install Inno Setup 6 manually, then rebuild." }

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $kits = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending
    foreach ($k in $kits) {
        $candidate = Join-Path $k.FullName "x64\signtool.exe"
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

$isccArgs = @("/DMyAppVersion=$Version", "/DStageDir=$Stage", "/Q")
if ($Sign) {
    $signtool = Find-SignTool
    if (-not $signtool) { throw "signtool.exe not found (install the Windows SDK). Signing aborted." }
    $cert = Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
        Where-Object { $_.FriendlyName -eq "Evil Pet Dev" -and $_.HasPrivateKey -and
                       $_.EnhancedKeyUsageList.ObjectId -contains "1.3.6.1.5.5.7.3.3" } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) { throw "No 'Evil Pet Dev' code-signing certificate with a private key in Cert:\CurrentUser\My. Create one first (see signing notes at the top of this script)." }
    Write-Host "Signing with cert $($cert.Subject) ($($cert.Thumbprint))" -ForegroundColor Cyan
    # Inno Setup 6 takes sign tools by name: register "evilpet" via ISCC's -s
    # option (one argument, $f placeholder) and enable it with /DMySign.
    $isccArgs += "/DMySign", ("-sevilpet=" + $signtool + " sign /fd sha256 /td sha256 /tr http://timestamp.digicert.com /sha1 $($cert.Thumbprint) `$f")
}

Write-Host "Compiling installer with $iscc ..." -ForegroundColor Cyan
& $iscc @isccArgs $Iss
if ($LASTEXITCODE -ne 0) { throw "ISCC failed." }
Write-Host "Installer ready: $OutExe ($([math]::Round((Get-Item $OutExe).Length / 1MB, 1)) MB)" -ForegroundColor Green

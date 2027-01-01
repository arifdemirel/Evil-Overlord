param([Parameter(Mandatory=$true)][string]$Archive)
$ErrorActionPreference='Stop'
$archivePath=(Resolve-Path -LiteralPath $Archive).Path
$bin=Join-Path $PSScriptRoot 'NeuroPet.ParitySmoke/bin/Release/net10.0-windows'
$test=Join-Path $PSScriptRoot ('setup-fixture-'+[guid]::NewGuid().ToString('N'))
try {
    $null=New-Item -ItemType Directory -Path $test
    Get-ChildItem -LiteralPath $bin -File -Filter 'NeuroPet.*' | Copy-Item -Destination $test
    $null=New-Item -ItemType File -Path (Join-Path $test 'setup-test-only')
    & dotnet (Join-Path $test 'NeuroPet.ParitySmoke.dll') --setup-test $archivePath
    if ($LASTEXITCODE -ne 0) {throw 'Setup test failed.'}
} finally {
    if(Test-Path -LiteralPath $test) {
        $path=(Resolve-Path -LiteralPath $test).Path
        if(!$path.StartsWith((Resolve-Path $PSScriptRoot).Path+'\setup-fixture-',[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected test folder.'}
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app = if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'standalone_update.ps1') -PathType Leaf) {
    $root
} else {
    Join-Path $root 'native'
}
$engine = Join-Path $app 'addons\voice_engine'
$python = Join-Path $engine 'python\python.exe'
$target = Join-Path $engine 'gpu_runtime'
if (!(Test-Path -LiteralPath $python -PathType Leaf)) { throw 'Install the existing Live Voice add-on first.' }
if (Test-Path -LiteralPath $target) {
    if ((Test-Path -LiteralPath (Join-Path $target 'onnxruntime\capi\onnxruntime_providers_cuda.dll')) -and
        (Test-Path -LiteralPath (Join-Path $target 'nvidia\cudnn\bin\cudnn_engines_tensor_ir64_9.dll')) -and
        (Test-Path -LiteralPath (Join-Path $target 'onnx\__init__.py'))) {
        Write-Host 'GPU voice runtime already present. Select GPU waveform in Voice settings.'
        exit 0
    }
    throw 'A partial GPU runtime exists. Back it up and move it aside before reinstalling.'
}
$uv = Get-Command uv -ErrorAction SilentlyContinue
if (!$uv) { throw 'Install uv from its official distribution first. CPU voice remains available.' }
$stage = Join-Path $engine ('gpu_runtime.pending-' + [guid]::NewGuid().ToString('N'))
# Keep the CPU bundle unchanged. Install only official binary packages from PyPI.
$packages = @('onnxruntime-gpu[cuda,cudnn]==1.24.4','onnx==1.24.0','nvidia-cublas-cu12==12.9.2.10',
    'nvidia-cudnn-cu12==9.29.0.40','nvidia-cuda-nvrtc-cu12==12.9.86','nvidia-cuda-runtime-cu12==12.9.79',
    'nvidia-cufft-cu12==11.4.1.4','nvidia-curand-cu12==10.3.10.19','nvidia-nvjitlink-cu12==12.9.86')
& $uv.Source pip install --python $python --target $stage --index-url https://pypi.org/simple --only-binary :all: --no-cache @packages
if ($LASTEXITCODE) { throw "GPU setup failed; CPU voice is unchanged. Staging remains at $stage." }
foreach ($relative in @('onnxruntime\capi\onnxruntime_providers_cuda.dll','nvidia\cudnn\bin\cudnn_engines_tensor_ir64_9.dll','onnx\__init__.py')) {
    if (!(Test-Path -LiteralPath (Join-Path $stage $relative) -PathType Leaf)) { throw "Expected GPU component missing: $relative" }
}
$resolved = (Resolve-Path -LiteralPath $stage).Path
$parent = (Resolve-Path -LiteralPath $engine).Path + [IO.Path]::DirectorySeparatorChar
if (!$resolved.StartsWith($parent, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected installation path.' }
Move-Item -LiteralPath $resolved -Destination $target
Write-Host 'Optional GPU voice runtime installed. Select Live Voice - GPU waveform (CPU fallback) in Evil Pet Voice settings.'

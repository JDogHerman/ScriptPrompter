# Downloads the speech models used for development and evaluation into .\models (Windows).
# The app itself never downloads anything: release builds ship these files in the installer.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
New-Item -ItemType Directory -Force models | Out-Null
$base = 'https://github.com/k2-fsa/sherpa-onnx/releases/download'

function Fetch($kind, $name, $link) {
    if (-not (Test-Path "models\$name")) {
        Write-Host "Downloading $name"
        $archive = "models\$name.tar.bz2"
        Invoke-WebRequest "$base/$kind/$name.tar.bz2" -OutFile $archive
        tar -xjf $archive -C models
        Remove-Item $archive
    }
    if (Test-Path "models\$link") { Remove-Item "models\$link" -Recurse -Force }
    Copy-Item "models\$name" "models\$link" -Recurse
}

Fetch 'asr-models' 'sherpa-onnx-nemo-streaming-fast-conformer-transducer-en-80ms' 'asr'
Fetch 'tts-models' 'vits-ljs' 'voice'
Write-Host 'Models ready in .\models (asr, voice)'

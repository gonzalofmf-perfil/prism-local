[CmdletBinding()]
param([string]$ModeloLocal)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:TECTONIC_CACHE_DIR = Join-Path $PSScriptRoot 'LaTeX/cache'
$temporal = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $temporal | Out-Null

function Obtener($url, $destino, $hash) {
    if (!(Test-Path -LiteralPath $destino)) {
        & curl.exe -fL --retry 3 -o $destino $url
        if ($LASTEXITCODE -ne 0) { throw "Error al descargar $url" }
    }
    if ((Get-FileHash -LiteralPath $destino).Hash -ne $hash) {
        throw "El archivo $destino no coincide con la versión esperada."
    }
}

function InstalarMotor($url, $hash, $carpeta, $exe) {
    if (Test-Path (Join-Path $carpeta $exe)) { return }
    $zip = Join-Path $temporal "$exe.zip"
    Obtener $url $zip $hash
    Expand-Archive -LiteralPath $zip -DestinationPath $carpeta
    if (!(Test-Path (Join-Path $carpeta $exe))) { throw "Falta $exe" }
}

try {
    dotnet build apps/desktop -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Error al compilar Prism Local.' }
    InstalarMotor 'https://github.com/ggml-org/llama.cpp/releases/download/b12977/llama-b12977-bin-win-cpu-x64.zip' '1c61e1b217253870cd32b1f8b066c8d9873776b30a3f26720f33468361dd78f8' 'AI/runtime/llama.cpp' 'llama-server.exe'
    InstalarMotor 'https://github.com/tectonic-typesetting/tectonic/releases/download/tectonic%400.17.0/tectonic-0.17.0-x86_64-pc-windows-msvc.zip' 'f61ce51f0b0ade1015b7de7ef368541c5424e9756ecbd0d7af97d6d48030845f' 'LaTeX/tectonic' 'tectonic.exe'
    $carpeta = 'AI/models/Nemotron-3.5-Bolt-E4B'
    New-Item -ItemType Directory -Path $carpeta -Force | Out-Null
    $peso = Join-Path $carpeta 'Nemotron-3.5-Bolt-E4B-Q4_K_M.gguf'
    $hash = '6e72b1d7519b541cdc8a15929e95875f78810c636bd984be9cd20539f985d0a9'
    $versionLocal = 'c8af2b8aea10a690a1d9491db744a9446660173cb38fc489612b556615a69612'
    if (!(Test-Path $peso)) {
        $archivo = Join-Path $temporal 'model.gguf'
        if ($ModeloLocal) {
            Copy-Item -LiteralPath $ModeloLocal -Destination $archivo
        } else {
            Obtener 'https://huggingface.co/lmstudio-community/NVIDIA-Nemotron-3.5-Bolt-E4B-GGUF/resolve/2a290ed561305425397d144f79b29fb13ea17090/NVIDIA-Nemotron-3.5-Bolt-E4B-Q4_K_M.gguf' $archivo $hash
        }
        if ((Get-FileHash $archivo).Hash -notin @($hash, $versionLocal)) { throw 'El modelo local no coincide con las versiones admitidas.' }
        Move-Item -LiteralPath $archivo -Destination $peso
    }
    $prueba = Join-Path $temporal 'prueba.tex'
    Set-Content -LiteralPath $prueba -Value '\documentclass{article}\begin{document}Prism Local\end{document}' -Encoding ascii
    & ./LaTeX/tectonic/tectonic.exe --untrusted --outdir $temporal $prueba
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo preparar la caché de Tectonic.' }
    Write-Host 'Instalación completada. Ejecuta dotnet run --project apps/desktop -c Release'
} finally {
    Remove-Item -LiteralPath $temporal -Recurse -Force
}

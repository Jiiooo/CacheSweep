# Builds the llama.cpp runtime archive that CacheSweep downloads next to its AI model:
#   llama-runtime-<version>-win-x64.zip
# from the exact contents of the LLamaSharp.Backend.Cpu and LLamaSharp.Backend.Vulkan.Windows NuGet packages.
# mtmd.dll (the multimodal library, never used) is left out. The archive is built the same way every time
# (sorted entries, fixed time stamps), so the SHA-256 is stable. Run it in Windows PowerShell 5.1
# (powershell.exe), as the release workflow does: another PowerShell edition compresses differently.
param(
    [string]$Version = '0.30.0',
    [string]$OutputDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'publish-runtime'),
    [string]$PackagesDir = $(if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' })
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Must match AiRuntime.ExpectedFiles in CacheSweep.Core.
$cpuFiles = 'ggml-base.dll', 'ggml-cpu.dll', 'ggml.dll', 'llama.dll'
$vulkanFiles = 'ggml-base.dll', 'ggml-vulkan.dll', 'ggml.dll', 'llama.dll'
$cpuRoot = Join-Path $PackagesDir "llamasharp.backend.cpu\$Version\LLamaSharpRuntimes\win-x64\native"
$vulkanRoot = Join-Path $PackagesDir "llamasharp.backend.vulkan.windows\$Version\LLamaSharpRuntimes\win-x64\native"

$entries = [ordered]@{}
foreach ($variant in 'noavx', 'avx', 'avx2', 'avx512') {
    foreach ($file in $cpuFiles) { $entries["$variant/$file"] = Join-Path $cpuRoot "$variant\$file" }
}
foreach ($file in $vulkanFiles) { $entries["vulkan/$file"] = Join-Path $vulkanRoot "vulkan\$file" }

foreach ($path in $entries.Values) {
    if (-not (Test-Path $path)) { throw "Missing NuGet package file: $path (run dotnet restore first)." }
}

New-Item -ItemType Directory -Force $OutputDir | Out-Null
$zipPath = Join-Path $OutputDir "llama-runtime-$Version-win-x64.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath }

$stamp = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
$zipStream = [System.IO.File]::Create($zipPath)
try {
    $zip = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in ($entries.Keys | Sort-Object { $_ } -CaseSensitive)) {
            $entry = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $stamp
            $target = $entry.Open()
            try {
                $source = [System.IO.File]::OpenRead($entries[$name])
                try { $source.CopyTo($target) } finally { $source.Dispose() }
            } finally { $target.Dispose() }
        }
    } finally { $zip.Dispose() }
} finally { $zipStream.Dispose() }

$item = Get-Item $zipPath
$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output ('{0}' -f $item.FullName)
Write-Output ('size   {0}' -f $item.Length)
Write-Output ('sha256 {0}' -f $hash)

# Fail when the archive differs from what AiRuntime.cs pins, so a wrong asset is never attached to a release.
$source = Get-Content (Join-Path (Split-Path $PSScriptRoot -Parent) 'src\CacheSweep.Core\Ai\AiRuntime.cs') -Raw
$pinnedHash = [regex]::Match($source, '"([0-9a-f]{64})"').Groups[1].Value
$pinnedSize = [regex]::Match($source, '\s(\d[\d_]*),\s*\r?\n\s*"[0-9a-f]{64}"').Groups[1].Value -replace '_', ''
if ($pinnedHash -ne $hash -or [long]$pinnedSize -ne $item.Length) {
    throw "The archive does not match AiRuntime.cs (pinned size $pinnedSize, sha256 $pinnedHash). Update the pin if the runtime really changed."
}
Write-Output 'Matches the pin in AiRuntime.cs.'

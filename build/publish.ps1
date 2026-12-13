# Publishes the single-file, self-contained CacheSweep.exe into <repository>/publish.
# -Version stamps the assembly (release.yml passes the v* tag without its 'v'); without it the build is 0.0.0-dev.
param([string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'publish'

if (Test-Path $output) {
    # Only this script's own output is removed; a rules.user.json placed there is kept.
    Get-ChildItem $output -File | Where-Object Name -ne 'rules.user.json' | Remove-Item
}

Push-Location $root   # global.json selects the SDK
try {
    # Assigned in two steps: an 'if' expression unrolls a one-item array into a string, and
    # splatting a string passes its characters one by one.
    $versionArgs = @()
    if ($Version) { $versionArgs += "-p:Version=$Version" }
    dotnet publish 'src/CacheSweep.App/CacheSweep.App.csproj' -p:PublishProfile=win-x64 -c Release --nologo @versionArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}

$exe = Get-Item (Join-Path $output 'CacheSweep.exe')
Write-Output ('{0}  ({1:N1} MB)' -f $exe.FullName, ($exe.Length / 1MB))

# The llama.cpp libraries are not in the exe: the app downloads them as a runtime archive. This builds that
# archive from the NuGet packages (and checks it against the pin in AiRuntime.cs), unpacks it like the app
# does, and checks that the exe can load the libraries from it. Without vulkan-1.dll (a CI runner has no GPU
# driver) the app uses the CPU libraries only, so only those are checked.
$work = Join-Path ([IO.Path]::GetTempPath()) ('cachesweep-runtime-' + [guid]::NewGuid().ToString('N'))
try {
    # Windows PowerShell, because the archive bytes (and so its SHA-256) depend on the edition.
    powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'make-runtime.ps1') -OutputDir $work
    if ($LASTEXITCODE -ne 0) { throw 'The runtime archive could not be built.' }
    $folder = Join-Path $work 'unpacked'
    Expand-Archive (Join-Path $work 'llama-runtime-*-win-x64.zip') $folder

    $vulkan = [bool](Get-Command vulkan-1.dll -ErrorAction SilentlyContinue)
    Write-Output ('Vulkan driver present: {0}' -f $vulkan)
    $check = Start-Process $exe.FullName -ArgumentList '--check-ai-runtime', ('"{0}"' -f $folder) -Wait -PassThru
    if ($check.ExitCode -ne 0) { throw 'The AI runtime does not load.' }
    Write-Output 'AI runtime loads from the runtime archive.'
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}

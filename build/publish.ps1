# Publishes the single-file, self-contained CacheSweep.exe into <repository>/publish.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'publish'

if (Test-Path $output) {
    # Only this script's own output is removed; a rules.user.json placed there is kept.
    Get-ChildItem $output -File | Where-Object Name -ne 'rules.user.json' | Remove-Item
}

Push-Location $root   # global.json selects the SDK
try {
    dotnet publish 'src/CacheSweep.App/CacheSweep.App.csproj' -p:PublishProfile=win-x64 -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}

$exe = Get-Item (Join-Path $output 'CacheSweep.exe')
Write-Output ('{0}  ({1:N1} MB)' -f $exe.FullName, ($exe.Length / 1MB))

# The native llama.cpp libraries must also load from inside the single file. Without vulkan-1.dll (a CI
# runner has no GPU driver) the app uses the CPU libraries only, so only those are checked.
$vulkan = [bool](Get-Command vulkan-1.dll -ErrorAction SilentlyContinue)
Write-Output ('Vulkan driver present: {0}' -f $vulkan)
$check = Start-Process $exe.FullName -ArgumentList '--check-ai-runtime' -Wait -PassThru
if ($check.ExitCode -ne 0) { throw 'The AI runtime does not load from the published exe.' }
Write-Output 'AI runtime loads.'

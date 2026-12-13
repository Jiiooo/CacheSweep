# Takes the README screenshots from the published exe (build/publish.ps1) with UI Automation.
#
# Everything personal is kept out of the pictures: the app is started with USERPROFILE, LOCALAPPDATA, APPDATA
# and TEMP pointing into a throwaway profile (C:\DemoProfile), so caches, settings, logs, the AI runtime and the
# AI answer cache are all demo data and the real ones are never read or written. Old projects are searched in
# D:\DemoProjects. The Report tab still looks at the real user profile, so that part is blurred.
# Nothing is ever cleaned or moved. Both demo folders are removed at the end.
#
# The GIF is built by make-gif.py (Python with Pillow) from the frames in -Raw.
# The AI shots need the model already downloaded on this PC (it is hard-linked, not copied) and the runtime zip
# (build/make-runtime.ps1); without them they are skipped.
param(
    [string]$Exe,
    [string]$Out,
    [string]$RuntimeZip,
    [string]$DebugExe,          # a debug build, only used to show the update banner
    [string]$Raw                # where to put the full-size frames used for the GIF
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Exe) { $Exe = Join-Path $root 'publish\CacheSweep.exe' }
if (-not $Out) { $Out = Join-Path $root 'docs\screenshots' }
if (-not $Raw) { $Raw = Join-Path ([IO.Path]::GetTempPath()) 'cachesweep-frames' }
New-Item -ItemType Directory -Force $Out, $Raw | Out-Null

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Native {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool paint);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] public static extern IntPtr SetText(IntPtr h, uint message, IntPtr w, string text);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);
}
"@
[Native]::SetProcessDPIAware() | Out-Null

$demo = 'C:\DemoProfile'
$projects = 'D:\DemoProjects'
foreach ($folder in $demo, $projects) {
    if (Test-Path $folder) { throw "$folder already exists. This script only removes folders it made itself." }
}
$realProfile = $env:USERPROFILE
$realModel = Join-Path $env:LOCALAPPDATA 'CacheSweep\models\Qwen3-4B-Q4_K_M.gguf'
$userName = $env:USERNAME

function New-Blob([string]$path, [double]$megabytes, [int]$ageDays = 0) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [IO.File]::Create($path).Close()
    # Sparse, so a "4 GB" demo cache takes no real space.
    fsutil sparse setflag $path | Out-Null
    $stream = [IO.File]::OpenWrite($path)
    $stream.SetLength([long]($megabytes * 1000000))
    $stream.Close()
    if ($ageDays) { (Get-Item $path).LastWriteTime = (Get-Date).AddDays(-$ageDays) }
}

function New-DemoData {
    $local = "$demo\AppData\Local"
    New-Blob "$local\Google\Chrome\User Data\Default\Cache\data_1" 1640
    New-Blob "$local\Microsoft\Edge\User Data\Default\Cache\data_1" 520
    New-Blob "$demo\AppData\Roaming\Code\CachedData\a\cache.bin" 310
    New-Blob "$demo\AppData\Roaming\discord\Cache\data_1" 240
    New-Blob "$local\npm-cache\_cacache\content\pkg.bin" 1210
    New-Blob "$local\pip\Cache\http\wheel.bin" 640
    New-Blob "$local\CrashDumps\app.dmp" 180
    New-Blob "$local\Temp\install\old.tmp" 830 9
    New-Blob "$demo\.gradle\caches\modules-2\jars.bin" 4180
    New-Blob "$demo\.gradle\wrapper\dists\gradle-8.5-bin\x\gradle.zip" 190
    New-Blob "$demo\.gradle\wrapper\dists\gradle-8.10-bin\x\gradle.zip" 200
    New-Blob "$demo\.nuget\packages\sample\1.0.0\sample.dll" 2150
    New-Blob "$demo\.android\avd\Pixel_7.avd\userdata.img" 7900
    New-Blob "$demo\Downloads\linux-installer.iso" 3100
    New-Blob "$demo\Downloads\meeting-recording.mp4" 900
    New-Blob "$demo\RenderFarm\frames\shot.exr" 2600
    New-Blob "$demo\RenderFarm\preview\clip.mov" 700
    New-Blob "$demo\.ollama\models\blobs\weights.bin" 5200

    $app = "$local\CacheSweep"
    New-Item -ItemType Directory -Force "$app\logs", "$app\models", "$demo\Desktop", "$demo\Documents" | Out-Null
    Set-Content "$app\settings.json" '{"language":"en"}' -Encoding ascii
    $script:aiReady = (Test-Path $realModel) -and $RuntimeZip -and (Test-Path $RuntimeZip)
    if ($script:aiReady) {
        New-Item -ItemType HardLink -Path "$app\models\Qwen3-4B-Q4_K_M.gguf" -Target $realModel | Out-Null
        Expand-Archive $RuntimeZip "$app\runtime\0.30.0"
    }

    function Write-Log([datetime]$when, [string[]]$lines) {
        $stamp = $when.ToString('yyyy-MM-dd HH:mm:ss zzz')
        $text = $lines | ForEach-Object { $_.Replace('{t}', $stamp) }
        Add-Content "$app\logs\cachesweep-$($when.ToString('yyyy-MM-dd')).log" $text -Encoding utf8
    }
    $now = Get-Date
    Write-Log $now.AddDays(-40) '{t} cleanup finished: 8121 files, 5120000000 bytes removed, 3 skipped',
        '  gradle-cache (Delete): 6100 files, 4100000000 bytes, 0 skipped',
        '  npm-cache (Delete): 2021 files, 1020000000 bytes, 3 skipped'
    Write-Log $now.AddDays(-9) "{t} report folder moved to Recycle Bin: $demo\RenderFarm\old-renders (412 files, 3400000000 bytes)"
    Write-Log $now.AddDays(-6) '{t} cleanup finished: 5300 files, 910000000 bytes removed, 0 skipped',
        "  old-project $projects\sample-web-app\node_modules (RecycleBin): 5300 files, 910000000 bytes, 0 skipped"
    Write-Log $now.AddDays(-2) '{t} cleanup finished: 4210 files, 2730000000 bytes removed, 23 skipped',
        '  chrome-cache (Delete): 3100 files, 1600000000 bytes, 20 skipped',
        '  user-temp (Delete): 900 files, 640000000 bytes, 3 skipped',
        '  edge-cache (Delete): 210 files, 490000000 bytes, 0 skipped'

    New-Blob "$projects\sample-web-app\node_modules\lib\bundle.js" 910 90
    New-Blob "$projects\sample-web-app\dist\main.js" 45 90
    New-Blob "$projects\sample-web-app\package.json" 0.001 90
    New-Blob "$projects\inventory-api\bin\Release\Inventory.dll" 130 120
    New-Blob "$projects\inventory-api\obj\project.assets.json" 35 120
    New-Blob "$projects\inventory-api\Inventory.csproj" 0.001 120
    New-Blob "$projects\habit-tracker\build\app.apk" 640 200
    New-Blob "$projects\habit-tracker\.dart_tool\cache.bin" 260 200
    New-Blob "$projects\habit-tracker\pubspec.yaml" 0.001 200
}

# ---- UI Automation -------------------------------------------------------------------------------------------

$AE = [System.Windows.Automation.AutomationElement]
function New-Condition($property, $value) { New-Object System.Windows.Automation.PropertyCondition($property, $value) }

function Start-App([string]$path, [hashtable]$extra = @{}) {
    $vars = @{ USERPROFILE = $demo; LOCALAPPDATA = "$demo\AppData\Local"; APPDATA = "$demo\AppData\Roaming"
               TEMP = "$demo\AppData\Local\Temp"; TMP = "$demo\AppData\Local\Temp" } + $extra
    $saved = @{}
    foreach ($name in $vars.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $vars[$name])
    }
    try { $script:process = Start-Process $path -PassThru }
    finally { foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) } }

    $deadline = (Get-Date).AddSeconds(60)
    do {
        Start-Sleep -Milliseconds 500
        $script:process.Refresh()
    } until ($script:process.MainWindowHandle -ne 0 -or (Get-Date) -gt $deadline)
    $script:hwnd = $script:process.MainWindowHandle
    $script:window = $AE::FromHandle($script:hwnd)
    [Native]::MoveWindow($script:hwnd, 100, 20, 1040, 990, $true) | Out-Null
    [Native]::SetForegroundWindow($script:hwnd) | Out-Null
    Start-Sleep 2
}

function Stop-App {
    if ($script:process -and -not $script:process.HasExited) {
        $script:process.CloseMainWindow() | Out-Null
        if (-not $script:process.WaitForExit(5000)) { Stop-Process -Id $script:process.Id -Force; Start-Sleep 1 }
    }
}

# The tree can change while it is being read (a scan adds rows), so a failed read is tried again.
function Find-All($scope, $type) {
    for ($try = 1; ; $try++) {
        try { return $scope.FindAll('Descendants', (New-Condition $AE::ControlTypeProperty $type)) }
        catch { if ($try -ge 20) { throw }; Start-Sleep -Milliseconds 500 }
    }
}

function Find-Named([string]$name, $type, $scope = $script:window, [int]$seconds = 15) {
    $deadline = (Get-Date).AddSeconds($seconds)
    do {
        foreach ($element in (Find-All $scope $type)) {
            if ($element.Current.Name -eq $name -and -not $element.Current.IsOffscreen) { return $element }
        }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    throw "Not found: $name"
}

$Button = [System.Windows.Automation.ControlType]::Button
$TabItem = [System.Windows.Automation.ControlType]::TabItem
$TextType = [System.Windows.Automation.ControlType]::Text
$Edit = [System.Windows.Automation.ControlType]::Edit
$ListItem = [System.Windows.Automation.ControlType]::ListItem
$CheckBox = [System.Windows.Automation.ControlType]::CheckBox

function Invoke-Element($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Press([string]$name) { Invoke-Element (Find-Named $name $Button); Start-Sleep -Milliseconds 700 }
function Select-Tab([string]$name) {
    (Find-Named $name $TabItem).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep 1
}

function Wait-Text([string]$pattern, [int]$seconds = 180) {
    $deadline = (Get-Date).AddSeconds($seconds)
    do {
        foreach ($element in (Find-All $script:window $TextType)) {
            if ($element.Current.Name -like $pattern) { return }
        }
        Start-Sleep -Milliseconds 800
    } while ((Get-Date) -lt $deadline)
    throw "Text never appeared: $pattern"
}

# Types a path into the Windows folder picker that just opened, and accepts it.
function Pick-Folder([string]$path) {
    Start-Sleep 2
    $dialog = $script:window.FindFirst('Children', (New-Condition $AE::ClassNameProperty '#32770'))
    if (-not $dialog) { throw 'The folder picker did not open.' }
    # WM_SETTEXT on the "Folder:" box, so the path does not depend on which window has the keyboard.
    # The visible edit control of the dialog; "Folder:" itself is only its label.
    $box = $dialog.FindAll('Descendants', (New-Condition $AE::ClassNameProperty 'Edit')) |
        Where-Object { $_.Current.NativeWindowHandle -ne 0 -and -not $_.Current.IsOffscreen -and $_.Current.Name -ne 'Search Box' } |
        Select-Object -Last 1
    if (-not $box) { throw 'No path box in the folder picker.' }
    [Native]::SetText([IntPtr]$box.Current.NativeWindowHandle, 0x0C, [IntPtr]::Zero, $path) | Out-Null
    Start-Sleep 1
    # The old dialog shows its buttons to this API as panes, so the button is clicked through its window handle.
    $select = $dialog.FindFirst('Descendants', (New-Condition $AE::NameProperty 'Select Folder'))
    if (-not $select) { throw "No 'Select Folder' button." }
    [Native]::SendMessage([IntPtr]$select.Current.NativeWindowHandle, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    Start-Sleep 2
}

# ---- Pictures ------------------------------------------------------------------------------------------------

function Get-Frame {
    [Native]::SetForegroundWindow($script:hwnd) | Out-Null
    Start-Sleep -Milliseconds 800
    $outer = New-Object Native+RECT
    $inner = New-Object Native+RECT
    [Native]::GetWindowRect($script:hwnd, [ref]$outer) | Out-Null
    [Native]::DwmGetWindowAttribute($script:hwnd, 9, [ref]$inner, 16) | Out-Null
    $full = New-Object System.Drawing.Bitmap(($outer.Right - $outer.Left), ($outer.Bottom - $outer.Top))
    $g = [System.Drawing.Graphics]::FromImage($full)
    $dc = $g.GetHdc()
    [Native]::PrintWindow($script:hwnd, $dc, 2) | Out-Null
    $g.ReleaseHdc($dc)
    $g.Dispose()
    $area = New-Object System.Drawing.Rectangle(($inner.Left - $outer.Left), ($inner.Top - $outer.Top),
        ($inner.Right - $inner.Left), ($inner.Bottom - $inner.Top))
    $cut = $full.Clone($area, $full.PixelFormat)
    $full.Dispose()
    $script:origin = $inner
    return $cut
}

# Unreadable blocks over a rectangle given in screen pixels.
function Hide-Area($bitmap, $x, $y, $width, $height) {
    $area = New-Object System.Drawing.Rectangle([int]($x - $script:origin.Left), [int]($y - $script:origin.Top), [int]$width, [int]$height)
    $area.Intersect((New-Object System.Drawing.Rectangle(0, 0, $bitmap.Width, $bitmap.Height)))
    if ($area.Width -lt 2 -or $area.Height -lt 2) { return }
    $small = New-Object System.Drawing.Bitmap([Math]::Max(1, [int]($area.Width / 14)), [Math]::Max(1, [int]($area.Height / 14)))
    $g = [System.Drawing.Graphics]::FromImage($small)
    $g.DrawImage($bitmap, (New-Object System.Drawing.Rectangle(0, 0, $small.Width, $small.Height)), $area, 'Pixel')
    $g.Dispose()
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.InterpolationMode = 'NearestNeighbor'
    $g.PixelOffsetMode = 'Half'
    $g.DrawImage($small, $area)
    $g.Dispose()
    $small.Dispose()
}

# Any visible text that names the signed-in user is blurred, wherever it is.
function Hide-Personal($bitmap) {
    $personal = "(?i)\\Users\\|(?<![a-z])$([regex]::Escape($userName))(?![a-z])"
    foreach ($element in $script:window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
        if ($element.Current.Name -match $personal -and -not $element.Current.IsOffscreen) {
            $r = $element.Current.BoundingRectangle
            if (-not $r.IsEmpty -and $r.Height -lt 120) { Hide-Area $bitmap $r.X $r.Y $r.Width $r.Height }
        }
    }
}

function Save-Shot([string]$name, [scriptblock]$extra, [string]$folder = $Out) {
    $bitmap = Get-Frame
    Hide-Personal $bitmap
    if ($extra) { & $extra $bitmap }
    $bitmap.Save((Join-Path $folder "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Output "saved $name"
}

function Test-Dark {
    $bitmap = Get-Frame
    $pixel = $bitmap.GetPixel(12, $bitmap.Height - 60)
    $bitmap.Dispose()
    return ($pixel.GetBrightness() -lt 0.5)
}
function Set-Theme([bool]$dark) {
    if ((Test-Dark) -ne $dark) {
        Invoke-Element ($script:window.FindFirst('Descendants', (New-Condition $AE::AutomationIdProperty 'ThemeButton')))
        Start-Sleep 1
    }
}

# ---- The shots -----------------------------------------------------------------------------------------------

try {
    New-DemoData
    Start-App $Exe
    Set-Theme $true
    Save-Shot 'frame1' $null $Raw
    Press 'Scan'
    Start-Sleep 3
    Wait-Text 'Scan finished*'
    Save-Shot 'frame2' $null $Raw
    $row = (Find-All $script:window $ListItem | Where-Object {
        $_.FindFirst('Descendants', (New-Condition $AE::NameProperty 'npm cache')) })| Select-Object -First 1
    if ($row) { $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1 }
    Save-Shot 'dark'
    Save-Shot 'frame3' $null $Raw
    Set-Theme $false
    Save-Shot 'light'
    Set-Theme $true

    Select-Tab 'Old projects'
    Press "Add folder$([char]0x2026)"
    Pick-Folder $projects
    Press 'Search'
    Wait-Text 'Build folders found: 6,*' 60
    Save-Shot 'projects'
    Save-Shot 'frame4' $null $Raw

    Select-Tab 'Largest folders'
    Press 'Choose folder...'
    Pick-Folder $demo
    Start-Sleep 4
    Save-Shot 'frame5' $null $Raw
    if ($script:aiReady) {
        # The first unknown folder with a button: RenderFarm.
        function Explain-Folder([string]$folder) {
            foreach ($item in (Find-All $script:window $ListItem)) {
                if ($item.FindFirst('Descendants', (New-Condition $AE::NameProperty $folder))) {
                    Invoke-Element ($item.FindFirst('Descendants', (New-Condition $AE::NameProperty 'Explain with AI')))
                    return
                }
            }
            throw "No row for $folder"
        }
        Explain-Folder 'RenderFarm'
        Wait-Text 'AI guess*'
        Start-Sleep 2
        Save-Shot 'frame6' $null $Raw
        # A second run of the app answers the same question from the cache.
        Stop-App
        Start-App $Exe
        Set-Theme $true
        Select-Tab 'Largest folders'
        Press 'Choose folder...'
        Pick-Folder $demo
        Start-Sleep 4
        Explain-Folder 'RenderFarm'
        Wait-Text 'cached' 30
        Save-Shot 'explorer'
    }
    else {
        Save-Shot 'explorer'
    }

    Select-Tab 'Report'
    Press 'Create report'
    Start-Sleep 5
    Wait-Text 'The report is ready*' 900
    # The unknown folders are the real user profile's: everything from their heading down is blurred.
    Save-Shot 'report' {
        param($bitmap)
        $heading = Find-All $script:window $TextType | Where-Object { $_.Current.Name -eq 'Large unknown folders' } | Select-Object -First 1
        if ($heading -and -not $heading.Current.IsOffscreen) {
            $r = $heading.Current.BoundingRectangle
            Hide-Area $bitmap $script:origin.Left ($r.Bottom + 30) $bitmap.Width $bitmap.Height
        }
    }

    Save-Shot 'frame7' $null $Raw

    Select-Tab 'History'
    Save-Shot 'history'
    Save-Shot 'frame8' $null $Raw
    Stop-App

    python -I (Join-Path $PSScriptRoot 'make-gif.py') $Raw (Join-Path $Out 'demo.gif')
    if ($LASTEXITCODE -ne 0) { Write-Warning 'The GIF was not built (it needs Python with Pillow).' }

    if ($DebugExe) {
        Start-App $DebugExe @{ CACHESWEEP_FAKE_RELEASE = 'v9.9.9' }
        Set-Theme $true
        Wait-Text '*9.9.9 is available*' 30
        Save-Shot 'update-banner' $null $Raw
    }
}
finally {
    Stop-App
    # Only the folders this run made. The model in the demo profile is a hard link, so the real file stays.
    Start-Sleep 2
    foreach ($folder in $demo, $projects) {
        if (Test-Path $folder) { Remove-Item $folder -Recurse -Force -ErrorAction Continue }
    }
}

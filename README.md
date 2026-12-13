<img src="docs/icon.png" alt="CacheSweep icon" width="96">

# CacheSweep

A Windows desktop app that finds and cleans caches and junk files, including the developer caches that Windows Disk Cleanup leaves alone. Every item is explained in plain language: what it holds and what happens if you delete it.

The user interface is available in **English and Indonesian**. Built with C#, .NET 8 and WPF.

![A tour of CacheSweep: scanning caches, old projects, largest folders with an AI guess, the report and the history](docs/screenshots/demo.gif)

| Light | Dark |
|---|---|
| ![Light theme](docs/screenshots/light.png) | ![Dark theme](docs/screenshots/dark.png) |

| Old projects | Largest folders |
|---|---|
| ![Old projects tab](docs/screenshots/projects.png) | ![Largest folders tab with knowledge base explanations and a cached AI guess](docs/screenshots/explorer.png) |

| Report | History |
|---|---|
| ![Report tab](docs/screenshots/report.png) | ![History tab](docs/screenshots/history.png) |

The pictures show made-up demo data.

## Download

Get `CacheSweep.exe` from the [Releases](https://github.com/Jiiooo/CacheSweep/releases) page. It is a single self-contained file for 64-bit Windows 10 and 11, with nothing to install. The executable is not code-signed, so Windows SmartScreen may warn you the first time you run it.

### "Windows protected your PC"

The first time you run `CacheSweep.exe`, Windows may show a blue SmartScreen screen titled **Windows protected your PC**. This happens because the executable has no paid code-signing certificate and has not been downloaded many times yet. It does not mean a virus was found.

1. Click **More info**.
2. Check that the app name is `CacheSweep.exe`, then click **Run anyway**.

Windows remembers the choice, so the warning does not come back for the same file. If you would rather not trust a prebuilt binary, build it yourself from source (see [Build, test, publish](#build-test-publish)).

## Features

- **Scan** is read-only and cancellable, and shows the size and file count of every location it finds.
- Results are grouped by category, sorted by size, and rated by safety level.
- **Clean** removes only what you ticked, after a confirmation that states the total size. A summary then shows what was freed, what was skipped, and the free space before and after.
- **Old projects** tab: finds regenerable build folders in projects you have not touched for a while and moves them to the Recycle Bin.
- **Largest folders** tab: pick a drive or folder and see its subfolders sorted by size, with drill-down (double-click or Enter, Backspace goes up). Well-known folders show which program owns them, what they are and whether deleting them is a good idea. This tab only reads; its single action is **Open folder**.
- **History** tab: a read-only table of everything CacheSweep has cleaned or moved (date, action, target, files, freed, result), with totals for this month and for all time, and an **Open log folder** button. See [History](#history).
- Optional **local AI** for folders the knowledge base does not cover, see [Local AI](#local-ai-optional).
- **Report** tab: one button checks every rule and your user profile, then lists what is safe to clean, what to think about first, and the large unknown folders (optionally described by the AI, with **Move to Recycle Bin** for those folders only). See [Report](#report).
- **Update notice** (on by default, can be turned off): a small dismissible banner appears when a newer release exists, with a button that opens the release page in your browser. See [Update check](#update-check).
- Items that need Administrator rights are marked with a shield, with a button to restart the app elevated.
- Light and dark theme that follows Windows, with a toggle.
- English and Indonesian. It starts in Indonesian when the Windows display language is Indonesian and in English otherwise. The **EN / ID** button next to the theme button switches instantly and is remembered in `%LOCALAPPDATA%\CacheSweep\settings.json`. Numbers and sizes follow the language (`12.4 GB` or `12,4 GB`). The Yes/No buttons of the Windows confirmation dialog stay in the Windows language.
- Rules are plain JSON, and you can add your own.

## What it detects

Locations that do not exist on your machine are simply not listed.

### Safe (ticked by default)

| Item | Location |
|---|---|
| User temporary files (older than 1 day) | `%TEMP%` |
| Google Chrome cache | `Cache`, `Code Cache`, `GPUCache` of each profile |
| Microsoft Edge cache | `Cache`, `Code Cache`, `GPUCache` of each profile |
| Mozilla Firefox cache | `cache2` of each profile |
| Discord cache | `%APPDATA%\discord` cache folders |
| Visual Studio Code cache | `%APPDATA%\Code` cache folders |
| Visual Studio caches | `ComponentModelCache`, `Roslyn\Cache` |
| Steam web cache | cache folders of the Steam browser (sign-in is kept) |
| Application crash dumps | `%LOCALAPPDATA%\CrashDumps` |
| Windows error reports (user) | `%LOCALAPPDATA%\Microsoft\Windows\WER` |
| Explorer thumbnail cache | `thumbcache_*.db` (usually in use, so skipped) |

### Caution (not ticked by default)

| Item | Location | Admin |
|---|---|---|
| Windows temporary files (older than 1 day) | `%WINDIR%\Temp` | yes |
| Windows Update downloads | `%WINDIR%\SoftwareDistribution\Download` | yes |
| Delivery Optimization cache | `%WINDIR%\ServiceProfiles\NetworkService\...` | yes |
| Windows error reports (system) | `%PROGRAMDATA%\Microsoft\Windows\WER` | yes |
| Steam shader cache | `steamapps\shadercache` | no |
| Steam download leftovers | `steamapps\downloading`, `steamapps\temp` | no |
| Recycle Bin (all drives) | | no |
| npm cache | `%LOCALAPPDATA%\npm-cache` | no |
| Yarn cache | `%LOCALAPPDATA%\Yarn\Cache` | no |
| pip cache | `%LOCALAPPDATA%\pip\Cache` | no |
| NuGet packages | `%USERPROFILE%\.nuget\packages` | no |
| Gradle cache | `%USERPROFILE%\.gradle\caches` | no |
| Old Gradle distributions (newest version is kept) | `%USERPROFILE%\.gradle\wrapper\dists` | no |

### Review only (reported, never deleted)

Android emulators, Android system images, Flutter/Dart pub cache, Visual Studio installer packages, `Windows.old`, and your Downloads folder (with its ten largest files).

Steam is located through its registry entry, so it works on any drive. Only the main library is checked. If Steam is installed under Program Files, its items are shown but cannot be ticked, because that folder is on the deny list.

### Info (shown for reference)

`hiberfil.sys` and `pagefile.sys`.

### Old project build folders

You choose one or more root folders. A folder is offered only if its marker file sits next to it and the project has not changed for more than 30 days (adjustable, at least 1).

| Folder | Marker next to it |
|---|---|
| `node_modules` | `package.json` |
| `bin`, `obj` | `*.csproj`, `*.vbproj`, `*.fsproj` |
| `build`, `.dart_tool` | `pubspec.yaml` |
| `build`, `.gradle` | `build.gradle`, `build.gradle.kts`, `settings.gradle*` |
| `dist`, `.next`, `.astro` | `package.json` |
| `__pycache__`, `.venv` | `*.py`, `requirements.txt`, `pyproject.toml` |

## Folder knowledge base

The explanations in the Largest folders tab come from [knowledge.json](src/CacheSweep.Core/knowledge.json), written for this project. It is information only and never causes anything to be deleted. Sizes in that tab skip junctions and symlinks; folders that cannot be read are counted and reported, and hard-linked files (as in `WinSxS`) are counted more than once.

## Report

The **Report** tab does one read-only pass with one button: every cleanup rule, then the large folders (500 MB or more) in your user profile. It sorts the result into three lists:

- **Suggested to clean:** only rules marked Safe.
- **Consider first:** Caution and review-only rules, and folders the knowledge base knows, with what you would lose.
- **Large unknown folders:** up to 10. If the AI model is installed it describes each one, without any advice to delete. The report never downloads the model.

Creating the report changes nothing. Cleaning caches stays in the Cache tab.

After reviewing an unknown folder you can press **Move to Recycle Bin** on its row. It asks for confirmation, never deletes permanently and is written to the cleanup log. It works only inside your user profile and is disabled for protected folders (Documents, Videos and the like), browser, Windows and key folders such as `.ssh`, and refused for folders that contain `.git` or links. Disk space is freed when you empty the Recycle Bin.

## History

The **History** tab reads the plain-text logs in `%LOCALAPPDATA%\CacheSweep\logs\` and shows one row per cleaned rule, old-project folder or folder moved from the Report tab, newest first, with "This month you freed ..." and an all-time total. Lines that do not match the log format (a damaged or hand-edited file) are skipped, and logs written by earlier versions are read the same way. The tab never changes anything. A folder moved to the Recycle Bin is counted when it is moved, although the disk space only returns once you empty the bin.

## Local AI (optional)

In the Largest folders tab, a folder that [knowledge.json](src/CacheSweep.Core/knowledge.json) does not explain has an **Explain with AI** button. A language model on your own computer then guesses which program the folder belongs to and what it holds, in the interface language.

- The answer is marked **AI guess, may be wrong**, and local models can be wrong. It is text only: it cannot tick, delete or change anything, and it is never turned into a rule.
- Answers are remembered in `%LOCALAPPDATA%\CacheSweep\ai-cache.json` (a hash of the model file name, interface language, folder path, its largest subfolders and a size bucket, plus the answer text; at most about 500 answers, each kept for 30 days). A remembered answer is marked *cached* and has an **Ask again** button that asks the model afresh. A folder that changed a lot gets a new answer. **Remove model** also deletes this file.
- Neither the model nor the llama.cpp libraries are part of the exe, which keeps it small (about 69 MB). **Download AI model** asks first, showing both downloads with their sizes and sources, then fetches the AI runtime (the llama.cpp libraries, about 23 MB, MIT) from a GitHub Release of this repository and [Qwen3 4B, Q4_K_M](https://huggingface.co/Qwen/Qwen3-4B-GGUF) (about 2.5 GB, Apache 2.0) from a pinned revision, both over HTTPS. The runtime goes to `%LOCALAPPDATA%\CacheSweep\runtime\<version>\` and the model to `%LOCALAPPDATA%\CacheSweep\models\`. Each file is downloaded to a `.part` file and checked against a SHA-256 pinned in the code; one that does not match is deleted. The runtime zip may contain only the expected library names, and any path that leaves the folder rejects it. The model download can be cancelled and resumed. **Remove model** deletes the model and the runtime folder. If you used version 1.3, its smaller model is deleted once the new one has been verified. If you already have the model from an earlier version, only the runtime is offered (**Download AI runtime**) and the model is not downloaded again.
- It runs on a GPU through Vulkan (NVIDIA, AMD or Intel, with a current graphics driver). If the whole model does not fit in video memory, it uses part of the GPU, and otherwise the CPU. The status line shows which one answered. A GPU with 4 GB is enough for the whole model; on the CPU expect a few gigabytes of RAM and slower answers. On a GTX 1650 an answer takes about 1.5 s (4.5 s the first time), on a Ryzen 5 5600H CPU about 6 s.
- The downloads and the [update check](#update-check) are the app's only use of the network. Guessing runs offline on your computer.
- The model sees the folder path, the names of its largest subfolders and its size. It never sees file names or contents, and your user name is replaced by `%USERPROFILE%` or `%USERNAME%`.
- It needs the [Microsoft Visual C++ Redistributable 2015-2022 (x64)](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist), which most PCs already have. The rest of the app does not need it.

## Update check

A few seconds after the window opens, CacheSweep asks `https://api.github.com/repos/Jiiooo/CacheSweep/releases/latest` on a background thread (8-second timeout). The request is a plain GET whose only identifying header is `User-Agent: CacheSweep/<version>`: no user data, no cookies, no token. If the latest `v*` tag is newer than the running version, a banner offers **Open release page**; the app never downloads or installs anything itself. Tags such as `runtime-0.30.0`, prereleases and anything that is not a version are ignored, and every failure (offline, rate limit, bad answer) is silent.

It asks at most once a day (the time of the last check and the newest tag seen are stored in `settings.json`), and **Dismiss** hides that release until a newer one appears. Untick **Check for updates on startup** at the bottom of the window to turn it off: then nothing is requested at all. Release builds get their version from the tag (`release.yml` passes it to `build/publish.ps1 -Version`); a local build is `0.0.0-dev` and never checks.

For testing, a *debug* build treats the environment variable `CACHESWEEP_FAKE_RELEASE` (for example `v9.9.9`) as GitHub's answer, without any network; release builds ignore it.

## Safety levels

| Level | Meaning |
|---|---|
| 🟢 `Safe` | Recreated automatically. Ticked by default. |
| 🟡 `Caution` | Safe to remove, but something has to be downloaded or rebuilt, or is gone for good (Recycle Bin, old reports). You decide. |
| 🔴 `ReviewOnly` | Reported with an "open folder" button. The app has no way to delete it. |
| ℹ️ `Info` | Shown only. |

## Safety notes

- Scanning never changes anything. Deleting requires ticking items, pressing **Clean** and confirming.
- Junctions, symlinks and other reparse points are never followed.
- A hard-coded deny list is checked before every deletion: drive roots, the Windows and System32 folders, Program Files, the user profile folder itself, Documents, Desktop, Pictures, Videos, Music, OneDrive, and anything inside `.git`. Custom rules cannot bypass it.
- Files that are locked, read-only or access-denied are skipped and counted. No process or service is stopped.
- The app runs as a normal user and never asks for or stores a password.
- Old project folders go to the Recycle Bin, and nothing is ticked for you. Folders that contain links or `.git`, have paths too long for the Recycle Bin, or cannot be fully read are left alone.
- Every cleanup is logged to `%LOCALAPPDATA%\CacheSweep\logs\`.

Cleaning with the `Delete` action is permanent. Read the item's description before you confirm.

## Build, test, publish

You need Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`winget install Microsoft.DotNet.SDK.8`).

```powershell
dotnet build
```

```powershell
dotnet test
```

```powershell
dotnet run --project src/CacheSweep.App
```

To produce the single-file executable in `publish\CacheSweep.exe`:

```powershell
powershell -ExecutionPolicy Bypass -File build/publish.ps1
```

Add `-Version 1.7.0` to stamp the assembly version (the release workflow does this from the tag).

`build/make-icon.ps1` regenerates the application icon and `docs/icon.png`.

`build/make-screenshots.ps1` retakes the README screenshots and the demo GIF from the published exe with UI Automation (the GIF needs Python with Pillow). It runs the app in a throwaway profile (`C:\DemoProfile` and `D:\DemoProjects`, removed afterwards), so your caches, settings, logs and AI cache are not read or changed, and nothing is cleaned or moved. For the AI shots pass `-RuntimeZip` with a zip from `build/make-runtime.ps1`; the model must already be downloaded. `-DebugExe` also saves a picture of the update banner to the frames folder.

### Layout

| Path | Content |
|---|---|
| `src/CacheSweep.Core` | Rules, scanner, cleaner, folder explorer, knowledge base, AI prompt, model download and answer cache, update check, and safety guard, without any UI dependency |
| `src/CacheSweep.App` | WPF interface (MVVM) |
| `tests/CacheSweep.Core.Tests` | xUnit tests that run in temporary sandbox folders |
| `tests/CacheSweep.App.Tests` | xUnit tests of the view models (command availability, busy states, language switch, age validation, report lists). Dialogs, the Recycle Bin, logs and settings are replaced by fakes in a sandbox, so no window opens and nothing real is touched |

## Releases and CI

Every push and pull request to `main` is built and tested on GitHub Actions (`.github/workflows/ci.yml`: `dotnet build` and `dotnet test` on `windows-latest`, with the SDK from `global.json`).

Releases are built by GitHub, not by hand. Pushing a tag such as `v1.5.0` (the version `1.5.0` is stamped into the exe for the update check) runs `.github/workflows/release.yml`: build, tests, `build/publish.ps1`, then a GitHub Release with `CacheSweep.exe` and its SHA-256 in the notes. To check a download, compare `(Get-FileHash .\CacheSweep.exe).Hash` with the notes. `publish.ps1` also builds the runtime archive and checks that the exe loads the libraries from it. A runner has no GPU driver, so that check covers the CPU libraries only.

### AI runtime release

The llama.cpp libraries are published separately, once per LLamaSharp version, as an asset of a GitHub Release with a fixed tag, never "latest": tag `runtime-0.30.0`, asset `llama-runtime-0.30.0-win-x64.zip`. The app pins this exact address, size and SHA-256 in `src/CacheSweep.Core/Ai/AiRuntime.cs`. The zip holds the `noavx`, `avx`, `avx2`, `avx512` and `vulkan` folders (four libraries each, `mtmd.dll` left out), copied unchanged from the `LLamaSharp.Backend.Cpu` and `LLamaSharp.Backend.Vulkan.Windows` NuGet packages by `build/make-runtime.ps1`. Pushing the tag `runtime-0.30.0` makes `release.yml` build the zip with Windows PowerShell and attach it to a release with that tag; the script fails if the zip does not match the pin. To use another LLamaSharp version, update the package versions, build the new zip, change the pin and publish a new `runtime-<version>` tag; older app versions keep using their own tag.

For testing, a *debug* build reads the environment variable `CACHESWEEP_RUNTIME_ZIP` (a path to a locally built zip) instead of the GitHub address. The size and SHA-256 must still match the pin, and release builds ignore the variable.

## Code signing

Releases are **not signed yet**, which is why SmartScreen warns. Signing needs a certificate from a third party that only the project owner can obtain; the workflow signs with [SignPath Foundation](https://signpath.org/) (free for open-source projects) as soon as these are set, and skips the step with a notice otherwise.

1. Apply for the free open-source plan at signpath.org and add the code signing policy and attribution line it asks for to this README.
2. In SignPath, create a project and a signing policy that signs `CacheSweep.exe`, and connect the GitHub repository.
3. In the repository settings (Settings, Secrets and variables, Actions) add:

| Kind | Name | Value |
|---|---|---|
| Secret | `SIGNPATH_API_TOKEN` | API token of a SignPath user that may submit requests |
| Variable | `SIGNPATH_ORGANIZATION_ID` | Organization ID from SignPath |
| Variable | `SIGNPATH_PROJECT_SLUG` | Slug of the project |
| Variable | `SIGNPATH_SIGNING_POLICY_SLUG` | Slug of the signing policy |

Nothing else changes: the next tag is signed, the signature is verified before the hash is computed, and the Windows publisher name becomes "SignPath Foundation". The options and costs that were compared are in [SPEC.md](SPEC.md) (Tahap 11).

## Adding your own rules

Put a file named `rules.user.json` next to `CacheSweep.exe`. It is a JSON array. A rule with a new `id` is added, and a rule with the `id` of a built-in one replaces that rule entirely. The built-in list is in [rules.json](src/CacheSweep.Core/rules.json). Restart the app after editing.

```json
[
  {
    "id": "my-tool-cache",
    "category": "Developer",
    "name": "My tool cache",
    "paths": ["%LOCALAPPDATA%\\MyTool\\Cache"],
    "pattern": "*",
    "safety": "Caution",
    "action": "Delete",
    "requiresAdmin": false,
    "minAgeDays": 7,
    "description": "Files downloaded by My tool.",
    "consequence": "My tool downloads them again."
  }
]
```

`category`, `name`, `description` and `consequence` take either a plain string, used for both languages, or one text per language:

```json
"name": { "en": "My tool cache", "id": "Cache alat saya" }
```

If a language is missing, the other one is shown.

| Field | Meaning |
|---|---|
| `paths` | Absolute paths. Environment variables (and `%STEAMPATH%`) are allowed, and `*` matches within one folder level. |
| `pattern` | Filter for file names inside the target folder. |
| `safety` | `Safe`, `Caution`, `ReviewOnly` (the default) or `Info`. |
| `action` | `Delete` (empties the folder, keeps the folder), `RecycleBin`, `EmptyRecycleBin` or `None` (the default). `ReviewOnly` and `Info` are always `None`. |
| `requiresAdmin` | Disables the item unless the app is elevated. |
| `minAgeDays` | Only files last modified more than this many days ago. |
| `keepNewest` | Keeps the newest N versions among the matched paths, judged by the version number in the folder name. |

If the file cannot be parsed, the app shows a warning and uses the built-in rules only.

## License

[MIT](LICENSE)

The AI feature uses [LLamaSharp](https://github.com/SciSharp/LLamaSharp) (MIT) and [llama.cpp](https://github.com/ggml-org/llama.cpp) (MIT), LLamaSharp is included in the exe; the llama.cpp libraries are downloaded with the AI runtime. The optional model, [Qwen3](https://huggingface.co/Qwen/Qwen3-4B-GGUF) by the Qwen team, is licensed under Apache 2.0 and downloaded separately.

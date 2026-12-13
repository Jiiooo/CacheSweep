# CacheSweep: Spesifikasi Aplikasi

Aplikasi desktop Windows untuk **mendeteksi dan membersihkan cache dan file sampah**, termasuk cache developer yang tidak disentuh Disk Cleanup bawaan Windows. Setiap item dijelaskan dengan bahasa sederhana: apa isinya, dan apa akibatnya kalau dihapus.

Asal ide: pembersihan manual di laptop Linux pemilik proyek berhasil menaikkan ruang kosong dari 23 GB menjadi 37 GB. Sumber terbesarnya adalah cache Gradle, browser, npm, pip, paket sistem, log, dan emulator Android. CacheSweep mengotomatiskan proses itu untuk Windows.

Pemilik: Januar Rio Grace Sitorus (GitHub `Jiiooo`). Proyek ini juga akan masuk ke portofolio (januar-rio.vercel.app, kategori *Tools*).

---

## 1. Teknologi

| Bagian | Pilihan |
|---|---|
| Bahasa | C# 12 |
| Runtime | .NET 8 (LTS) |
| UI | WPF, pola MVVM dengan `CommunityToolkit.Mvvm` |
| Tes | xUnit |
| AI lokal (opsional) | `LLamaSharp` + `LLamaSharp.Backend.Cpu` + `LLamaSharp.Backend.Vulkan.Windows` 0.30.0, lihat bagian 8 Tahap 6 |
| Distribusi | `dotnet publish` single-file, self-contained, `win-x64` → satu `CacheSweep.exe` |

Jangan menambah library lain tanpa alasan yang jelas. Kalau perlu, tulis alasannya di commit message.

## 2. Struktur proyek

```text
CacheSweep/
  CacheSweep.sln
  src/
    CacheSweep.Core/          class library, target net8.0 (tanpa WPF, bisa dites)
      Rules/            model aturan + pemuat rules.json
      Scanning/         Scanner, hasil scan, hitung ukuran
      Cleaning/         Cleaner, laporan hasil pembersihan
      Exploring/        penjelajah folder terbesar (hanya baca)
      Reporting/        pemilihan folder untuk tab Laporan
      Knowledge/        pemuat knowledge.json
      Ai/               model dan runtime terpin, unduhan, prompt, IFolderExplainer, cache jawaban
      Updates/          pengecekan rilis baru (Tahap 13)
      Platform/         P/Invoke (Recycle Bin, cek Admin), path expander
      rules.json        daftar aturan bawaan (EmbeddedResource)
      knowledge.json    penjelasan folder terkenal (EmbeddedResource)
    CacheSweep.App/           WPF, target net8.0-windows
      Views/ ViewModels/ Converters/ Assets/
      Ai/               inferensi llama.cpp (LLamaSharp)
      app.manifest      requestedExecutionLevel = asInvoker
  tests/
    CacheSweep.Core.Tests/    xUnit, memakai folder sementara sebagai sandbox
    CacheSweep.App.Tests/     xUnit, net8.0-windows, tes ViewModel tanpa jendela (Tahap 9)
  docs/screenshots/
  README.md  LICENSE (MIT)  .gitignore (template VisualStudio)
```

## 3. Model aturan (`rules.json`)

Semua lokasi yang dideteksi didefinisikan di `rules.json`, bukan di kode. Pengguna boleh menaruh `rules.user.json` di samping `CacheSweep.exe` untuk menambah atau menimpa aturan (dicocokkan berdasarkan `id`).

```json
{
  "id": "npm-cache",
  "category": "Developer",
  "name": "npm cache",
  "paths": ["%LOCALAPPDATA%\\npm-cache"],
  "pattern": "*",
  "safety": "Caution",
  "action": "Delete",
  "requiresAdmin": false,
  "minAgeDays": 0,
  "description": { "en": "npm packages that were downloaded before.", "id": "Paket npm yang sudah pernah diunduh." },
  "consequence": { "en": "The next npm install downloads the packages again.", "id": "npm install berikutnya mengunduh ulang paketnya." }
}
```

- `category`, `name`, `description`, `consequence`: objek per bahasa (`en`, `id`) atau string biasa. String biasa dipakai untuk kedua bahasa, jadi `rules.user.json` format lama tetap bisa dimuat. Bahasa yang tidak ada diganti dengan bahasa yang lain (Inggris lebih dulu). Semua aturan bawaan wajib punya keduanya.
- `paths`: boleh memakai variabel lingkungan (`%TEMP%`, `%LOCALAPPDATA%`, `%APPDATA%`, `%USERPROFILE%`, `%WINDIR%`, `%PROGRAMDATA%`, `%SystemDrive%`, serta `%STEAMPATH%` dari registry) dan wildcard satu tingkat folder (`*`), misalnya `...\User Data\*\Cache`.
- `safety`: `Safe` (🟢), `Caution` (🟡), `ReviewOnly` (🔴, tidak pernah dihapus aplikasi), `Info` (ℹ️, hanya ditampilkan).
- `action`: `Delete` (hapus isi folder, folder itu sendiri tetap ada), `RecycleBin` (pindahkan ke Recycle Bin), `EmptyRecycleBin`, `None`.
- `keepNewest`: dari path yang cocok, sisakan N versi terbaru (dibandingkan dari nomor versi di nama folder). Folder tanpa nomor versi tidak pernah disentuh.
- `pattern`: menyaring nama file di dalam folder target.
- Aturan `ReviewOnly` dan `Info` selalu dipaksa ber-`action: None` oleh pemuat, termasuk dari `rules.user.json`.
- `minAgeDays`: hanya file yang `LastWriteTime`-nya lebih lama dari N hari.

## 4. Daftar aturan bawaan

Path yang ditandai *(cek)* harus diverifikasi ada di Windows 10/11 sebelum dimasukkan. Kalau path tidak ada di mesin, aturan dilewati tanpa error.

### 🟢 Safe
| id | Lokasi | Catatan |
|---|---|---|
| user-temp | `%TEMP%` | `minAgeDays: 1` |
| chrome-cache | `%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache`, `...\*\Code Cache`, `...\*\GPUCache` | Hanya folder cache. **Jangan** sentuh Cookies, Login Data, History, dll. |
| edge-cache | Sama, di bawah `%LOCALAPPDATA%\Microsoft\Edge\User Data\*\` | Sama seperti Chrome |
| firefox-cache | `%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2` | |
| discord-cache | `%APPDATA%\discord\Cache`, `Code Cache`, `GPUCache` | |
| vscode-cache | `%APPDATA%\Code\Cache`, `CachedData`, `CachedExtensionVSIXs`, `Code Cache`, `GPUCache` | |
| spotify-cache | `%LOCALAPPDATA%\Spotify\Data` *(cek)* | **Belum dimasukkan:** path tidak ada di mesin pengembangan (Spotify tidak terpasang). |
| crash-dumps | `%LOCALAPPDATA%\CrashDumps` | |
| wer-user | `%LOCALAPPDATA%\Microsoft\Windows\WER\ReportArchive`, `ReportQueue` | |
| thumbcache | `%LOCALAPPDATA%\Microsoft\Windows\Explorer\thumbcache_*.db` | Biasanya terkunci Explorer, jadi dilewati. Itu normal. |

| vs-cache | `%LOCALAPPDATA%\Microsoft\VisualStudio\*\ComponentModelCache`, `...\VisualStudio\Roslyn\Cache` | |
| steam-web-cache | `%LOCALAPPDATA%\Steam\htmlcache\Default\{Cache, Code Cache, GPUCache}`, `%STEAMPATH%\appcache\httpcache` | Cookie dan login Steam tidak disentuh |

### 🟡 Caution
| id | Lokasi | Admin | Catatan |
|---|---|---|---|
| windows-temp | `%WINDIR%\Temp` | ya | `minAgeDays: 1` |
| wu-download | `%WINDIR%\SoftwareDistribution\Download` | ya | Jangan menghentikan service Windows Update di v1. File terkunci dilewati. |
| delivery-opt | `%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache` | ya | |
| wer-system | `%PROGRAMDATA%\Microsoft\Windows\WER\ReportArchive`, `ReportQueue` | ya | |
| recycle-bin | semua drive | tidak | `action: EmptyRecycleBin`, ukuran lewat `SHQueryRecycleBin` |
| npm-cache | `%LOCALAPPDATA%\npm-cache` | tidak | |
| yarn-cache | `%LOCALAPPDATA%\Yarn\Cache` | tidak | |
| pip-cache | `%LOCALAPPDATA%\pip\Cache` | tidak | |
| nuget-cache | `%USERPROFILE%\.nuget\packages` | tidak | Restore berikutnya lebih lama |
| gradle-cache | `%USERPROFILE%\.gradle\caches` | tidak | Build Android berikutnya jauh lebih lama |
| gradle-dists | `%USERPROFILE%\.gradle\wrapper\dists\*` | tidak | **Simpan versi terbaru**, hapus sisanya (`keepNewest: 1`) |

| steam-shader-cache | `%STEAMPATH%\steamapps\shadercache` | tidak | |
| steam-downloads | `%STEAMPATH%\steamapps\downloading`, `temp` | tidak | |

`%STEAMPATH%` bukan variabel lingkungan: nilainya dibaca dari registry `HKCU\Software\Valve\Steam\SteamPath`. Hanya library utama yang diperiksa, bukan library tambahan. Kalau Steam terpasang di Program Files, daftar larangan menolak penghapusan di sana; item ditampilkan tetapi tidak bisa dicentang.

### 🔴 ReviewOnly (hanya dilaporkan, tombol "Buka folder")
| id | Lokasi | Catatan |
|---|---|---|
| android-avd | `%USERPROFILE%\.android\avd\*` | Sarankan "Wipe Data" lewat Android Studio |
| android-images | `%LOCALAPPDATA%\Android\Sdk\system-images\*\*\*` | Sarankan hapus lewat SDK Manager |
| pub-cache | `%LOCALAPPDATA%\Pub\Cache` | Cache Flutter/Dart |
| windows-old | `%SystemDrive%\Windows.old` | Sarankan Settings → Storage → Temporary files |
| vs-packages | `%PROGRAMDATA%\Microsoft\VisualStudio\Packages` | Atur lewat Visual Studio Installer |
| downloads | `%USERPROFILE%\Downloads` | Tampilkan ukuran dan 10 file terbesar |

### ℹ️ Info
| id | Lokasi | Catatan |
|---|---|---|
| hiberfil | `%SystemDrive%\hiberfil.sys` | Jelaskan `powercfg /h off`, tapi jangan jalankan |
| pagefile | `%SystemDrive%\pagefile.sys` | Jangan disentuh |

### Proyek lama (fitur terpisah, Tahap 3)
Pengguna memilih satu atau beberapa folder akar (misalnya `D:\Project Program`). CacheSweep mencari folder build yang bisa dibuat ulang **di proyek yang tidak diubah lebih dari 30 hari** (bisa diatur):

| Folder | Hanya jika di folder yang sama ada |
|---|---|
| `node_modules` | `package.json` |
| `bin`, `obj` | `*.csproj` / `*.vbproj` / `*.fsproj` |
| `build`, `.dart_tool` | `pubspec.yaml` |
| `build`, `.gradle` | `build.gradle` / `build.gradle.kts` / `settings.gradle*` |
| `dist`, `.next`, `.astro` | `package.json` |
| `__pycache__`, `.venv` | `*.py` / `requirements.txt` / `pyproject.toml` |

Aksi default untuk proyek lama: `RecycleBin`. Jangan pernah masuk ke folder `.git`.

Ambang umur proyek paling kecil **1 hari**. Nilai 0 ditolak di UI dan di `CacheSweep.Core`, karena dengan nilai itu proyek yang sedang dikerjakan ikut ditawarkan. Kalau ada subfolder proyek yang tidak bisa dibaca, proyek itu dianggap baru saja diubah dan tidak ditawarkan, karena file yang baru diubah bisa tersembunyi di sana.

Keputusan desain (tabel di atas ada di kode, `Projects/ProjectLayout.cs`, bukan di `rules.json`):
- **Umur proyek** = waktu ubah file terbaru di proyek, tanpa menghitung folder build, `.git`, `node_modules`, dan `.venv`. "Proyek" adalah folder terluar di bawah folder akar yang berisi `.git`, `*.sln`, atau file penanda (selain `*.py`), jadi subproyek ikut umur induknya.
- Pencarian tidak masuk ke folder build yang terdeteksi, `node_modules`, `.venv`, `AppData`, folder berawalan titik, dan reparse point. Folder akar yang berada di dalam `.git`, `node_modules`, atau `.venv` ditolak.
- Folder build dipindahkan **utuh** (satu item di Recycle Bin), bukan per file. Sebelum dipindahkan diperiksa ulang: masih di dalam folder akar, penandanya masih ada, proyeknya masih lama.
- Folder tidak dipindahkan kalau: kena daftar larangan (termasuk proyek di Documents, Desktop, atau OneDrive), berisi junction/symlink atau `.git`, berisi path 260 karakter atau lebih (Windows menawarkan hapus permanen), sebagian tidak terbaca, atau drive-nya bukan drive tetap.
- Tidak ada folder yang dicentang otomatis.

## 5. Aturan keamanan (wajib)

1. **Scan tidak pernah mengubah apa pun.** Penghapusan hanya terjadi setelah pengguna mencentang item dan menekan **Bersihkan**, lalu menyetujui dialog konfirmasi yang menyebut total ukuran.
2. **Jangan ikuti reparse point** (junction, symlink, OneDrive placeholder). Cek `FileAttributes.ReparsePoint` sebelum masuk folder atau menghapus. Ini mencegah penghapusan di luar target.
3. **Daftar larangan keras** di kode (bukan di `rules.json`), dicek sebelum setiap penghapusan: akar drive, `%WINDIR%` dan `System32`, `Program Files*`, `%USERPROFILE%` itu sendiri, Documents, Desktop, Pictures, Videos, Music, folder OneDrive, dan apa pun di dalam `.git`. Path hasil ekspansi harus benar-benar berada di dalam path aturan (`Path.GetFullPath` + cek prefix).
4. File terkunci atau ditolak aksesnya **dilewati**, lalu dihitung dan dilaporkan ("23 file dilewati karena sedang dipakai"). Jangan memaksa, dan jangan menghentikan proses atau service.
5. Aplikasi berjalan sebagai pengguna biasa. Item yang perlu Admin tampil dengan ikon perisai dan nonaktif, ditambah tombol **"Jalankan ulang sebagai Administrator"** (`ProcessStartInfo` dengan `Verb = "runas"`). Jangan pernah meminta atau menyimpan password.
6. `ReviewOnly` dan `Info` tidak punya jalur kode yang bisa menghapus.
7. Setiap pembersihan ditulis ke log di `%LOCALAPPDATA%\CacheSweep\logs\` (waktu, aturan, jumlah file, byte, file yang dilewati).

## 6. Scanner dan Cleaner

- Scan berjalan async, bisa dibatalkan (`CancellationToken`), melaporkan progres per aturan, dan **tidak membekukan UI**.
- Hitung ukuran dengan enumerasi `FileSystemInfo` biasa, dengan `IgnoreInaccessible = true` dan `AttributesToSkip = ReparsePoint`.
- Hasil per aturan: ukuran total, jumlah file, path yang ditemukan, dan error yang dilewati.
- `Delete` menghapus **isi** folder target dari file paling dalam, lalu folder kosongnya. Folder target sendiri tetap ada.
- Recycle Bin: P/Invoke `SHQueryRecycleBinW` dan `SHEmptyRecycleBinW` (tanpa dialog Windows dan tanpa suara).
- Pindah ke Recycle Bin: `Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(..., RecycleOption.SendToRecycleBin)` atau `SHFileOperation`.
- Cleaner mengekspansi ulang path aturan saat membersihkan, bukan memakai daftar dari hasil scan.
- Target yang dirinya sendiri kena daftar larangan (misalnya aturan buatan pengguna yang menunjuk `%USERPROFILE%`) ditolak seluruhnya.
- File read-only dihitung sebagai dilewati. Atributnya tidak diubah paksa.
- Dengan `minAgeDays` atau `pattern`, folder kosong yang masih baru atau tidak terkait dibiarkan.
- Aksi `RecycleBin` memindahkan file satu per satu, supaya setiap file melewati pemeriksaan yang sama. `EmptyRecycleBin` dijalankan paling awal, jadi file yang baru dipindahkan tetap bisa dikembalikan.
- `CacheSweep.Core` tidak boleh bergantung pada WPF. Semua akses file lewat abstraksi tipis agar bisa dites di folder sandbox.

## 7. Tampilan (WPF)

Satu jendela utama dengan lima tab, **Cache** (gambar di bawah), **Proyek lama**, **Folder terbesar**, **Laporan** (Tahap 7), dan **Riwayat** (Tahap 8). Ukuran disk tampil di atas semua tab.

```text
┌ CacheSweep ────────────────────────────── [EN] [☀/☾] ┐
│ Disk C:  ████████████░░░░  178 GB / 237 GB          │
│ [ Scan ]   Bisa dibersihkan: 12,4 GB terpilih       │
├─────────────────────────────────────────────────────┤
│ ▾ Browser                                    2,1 GB │
│   ☑ 🟢 Chrome cache                          1,6 GB │
│   ☑ 🟢 Edge cache                            0,5 GB │
│ ▾ Developer                                  6,8 GB │
│   ☐ 🟡 Gradle cache                          4,2 GB │
│ ▾ Tinjau manual                             19,1 GB │
│     🔴 Emulator Android        [Buka folder] 11,0 GB│
├─────────────────────────────────────────────────────┤
│ Panel detail: deskripsi, akibat, path, jumlah file │
│                                     [ Bersihkan ]   │
└─────────────────────────────────────────────────────┘
```

- Daftar dikelompokkan per kategori dan diurutkan dari yang terbesar. Item 🟢 dicentang otomatis, 🟡 tidak.
- Klik item untuk melihat deskripsi, akibat, path lengkap, dan tombol "Buka folder".
- Progress bar saat scan dan saat membersihkan, dengan tombol Batal.
- Setelah selesai, tampilkan ringkasan: "12,4 GB dibersihkan, 23 file dilewati" dan ruang kosong sebelum dan sesudahnya.
- Tema terang dan gelap mengikuti setting Windows, dengan tombol untuk mengganti. Pilihan lewat tombol berlaku sampai aplikasi ditutup. Warnanya ada di `Themes/Light.xaml` dan `Themes/Dark.xaml` (template kontrol sendiri karena .NET 8 belum punya tema Fluent). Dialog konfirmasi bawaan Windows tetap terang.
- Bahasa UI: **Indonesia dan Inggris**. `Strings.resx` adalah bahasa netral (Indonesia, teks aslinya) dan `Strings.en.resx` bahasa Inggris. Keduanya harus punya key dan placeholder yang sama (dijaga tes).
- Bahasa awal: pilihan tersimpan, kalau tidak ada maka Indonesia jika bahasa tampilan Windows `id`, selain itu Inggris. Tombol **EN / ID** di dekat tombol tema menggantinya seketika (tanpa restart, hasil scan tetap ada) dan menyimpannya di `%LOCALAPPDATA%\CacheSweep\settings.json`.
- Angka, ukuran, dan tanggal mengikuti bahasa yang dipilih (`12,4 GB` atau `12.4 GB`). Tombol Yes/No di dialog bawaan Windows mengikuti bahasa Windows.
- Log pembersihan selalu berbahasa Inggris.
- Ukuran ditampilkan dengan satuan desimal yang konsisten (KB, MB, GB, satu angka desimal).

## 8. Tahapan dan kriteria selesai

Kerjakan berurutan. Setiap tahap: build tanpa warning baru, semua tes lulus, commit sendiri.

**Tahap 1: Inti dan scan (belum ada penghapusan)**
- Solution, tiga proyek, `.gitignore`, LICENSE MIT.
- Model aturan, pemuat `rules.json` + `rules.user.json`, path expander dengan wildcard.
- Scanner async dengan progres dan pembatalan.
- UI: tombol Scan, daftar berkelompok, panel detail, ukuran disk.
- Tes: ekspansi path, wildcard, `minAgeDays`, reparse point dilewati, path di luar target ditolak.
- **Selesai jika** aplikasi bisa scan laptop sungguhan dan menampilkan ukuran yang masuk akal, tanpa mengubah satu file pun.

**Tahap 2: Pembersihan**
- Cleaner, dialog konfirmasi, ringkasan hasil, log, Recycle Bin.
- Item Admin dan tombol jalankan ulang sebagai Administrator.
- Tes: hanya isi target yang terhapus, file terkunci dilewati dan dihitung, daftar larangan menolak path terlarang.
- **Selesai jika** membersihkan item 🟢 di laptop sungguhan berhasil dan ruang kosong bertambah sesuai perkiraan.

**Tahap 3: Proyek lama**
- Pilih folder akar, deteksi folder build sesuai tabel di bagian 4, ambang hari bisa diatur, aksi ke Recycle Bin.

**Tahap 4: Rilis dan portofolio**
- Ikon aplikasi (digambar oleh `build/make-icon.ps1`, versi lebih sederhana untuk ukuran kecil, `docs/icon.png` 256 px), `dotnet publish` single-file, uji `CacheSweep.exe` di luar Visual Studio.
- README bahasa Inggris: deskripsi, screenshot terang dan gelap, GIF demo, cara build, daftar yang dideteksi, catatan keamanan.
- GitHub Release dengan `CacheSweep.exe`.

**Tahap 5 (v1.2): tanpa AI** (disetujui pemilik, selesai)
- Tab **Folder terbesar**: pilih drive atau folder, tampilkan subfolder diurutkan dari yang terbesar, bisa masuk ke dalamnya. Hanya baca, satu-satunya aksi "Buka folder". Reparse point tidak diikuti dan tidak dihitung. Logikanya di `CacheSweep.Core/Exploring` lewat `IFileSystem`. Seluruh pohon folder disimpan, jadi drill-down tidak memindai ulang. Folder yang tidak bisa dibaca dihitung dan dilaporkan. Hard link (misalnya WinSxS) terhitung lebih dari sekali.
- Basis pengetahuan `knowledge.json` (ditulis sendiri, bukan disalin dari proyek GPL seperti BleachBit): `paths` (sintaks sama dengan aturan), `owner`, `safeToDelete` (`Yes`, `Careful`, `No`), `description` EN/ID. Cocok hanya untuk folder yang persis sama. Isinya cuma penjelasan dan tidak pernah memicu penghapusan.
- Aturan tambahan (path diperiksa di mesin pengembangan): Visual Studio dan Steam, lihat bagian 4. **Belum dimasukkan** karena path-nya tidak ada di mesin: Docker/WSL (`.vhdx`) dan cache JetBrains.

**Tahap 6 (v1.3): AI lokal tertanam** (disetujui pemilik, selesai)
- Menjelaskan folder yang tidak dikenal basis pengetahuan lewat tombol **Jelaskan dengan AI** di tab Folder terbesar. Basis pengetahuan selalu dicek dulu; AI hanya cadangan.
- Berjalan offline di dalam aplikasi, tanpa Ollama dan tanpa layanan berbayar.

| Pilihan | Nilai |
|---|---|
| Library | `LLamaSharp`, `LLamaSharp.Backend.Cpu`, dan `LLamaSharp.Backend.Vulkan.Windows` **0.30.0** (MIT, berisi llama.cpp, MIT) |
| Model | **Qwen3-4B** dari repo resmi `Qwen/Qwen3-4B-GGUF` |
| Kuantisasi | Q4_K_M |
| Ukuran | 2.497.280.256 byte (±2,5 GB) |
| Lisensi | Apache 2.0 (boleh dipakai dan disebarkan bersama aplikasi MIT) |
| URL | `https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/bc640142c66e1fdd12af0bd68f40445458f3869b/Qwen3-4B-Q4_K_M.gguf` |
| SHA-256 | `7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5` |

- **Alasan memakai LLamaSharp:** .NET 8 tidak bisa menjalankan model bahasa sendiri, dan LLamaSharp adalah binding llama.cpp yang berjalan di dalam proses, tanpa server atau program lain. 0.30.0 dipilih (bukan 0.27.0 yang punya target net8.0) karena membawa llama.cpp yang jauh lebih baru. Di .NET 8 yang terpakai build netstandard2.0-nya, yang tidak mencari library native sendiri, jadi aplikasi memuatnya secara eksplisit: varian CPU yang cocok (noavx, avx, avx2, avx512), ditambah build Vulkan kalau `vulkan-1.dll` ada.
- **Alasan memilih model:** pemilik menilai jawaban Qwen3-0.6B terlalu umum dan memilih model terpintar yang masih lancar di laptopnya (Ryzen 5 5600H, RAM 16 GB, GTX 1650 4 GB). Q4_K_M adalah kuantisasi terkecil di repo resmi, dan bobotnya plus konteks 2048 token muat di VRAM 4 GB (terpakai ±2,4 GB). Q5 ke atas lebih mepet, Q8_0 (4,3 GB) tidak muat.
- **Alasan Vulkan, bukan CUDA:** paket NuGet Vulkan ±17 MB sedangkan CUDA 12 ±228 MB; Vulkan jalan di NVIDIA, AMD, dan Intel hanya dengan driver grafis, tanpa runtime CUDA; di GTX 1650 sudah cukup cepat. CUDA tidak diukur di sini.
- **Urutan perangkat** (`Ai/DeviceExplainer.cs`): semua layer di GPU, lalu 24 layer, lalu CPU. Pindah ke langkah berikutnya kalau memuat atau menjalankan model gagal; langkah yang berhasil dipakai terus sampai model dilepas. Tanpa Vulkan atau GPU langsung CPU. GPU diskret didahulukan dari GPU terintegrasi (llama.cpp hanya memakai GPU terintegrasi kalau tidak ada yang diskret). UI menampilkan perangkat yang dipakai setelah jawaban pertama. Driver yang crash di dalam proses tidak bisa ditangkap, dan Windows bisa meminjamkan RAM biasa ke GPU, sehingga VRAM yang penuh kadang membuat jawaban lambat alih-alih gagal. Pindah langkah hanya diuji dengan runtime tiruan.
- **Migrasi:** file `Qwen3-0.6B-Q8_0.gguf` tidak pernah dimuat. Ia dihapus setelah model baru lolos verifikasi, atau lewat **Hapus model**. Hanya file bernama itu (dan `.part`-nya) di folder model.
- Model tidak dibundel di exe. Diunduh sekali setelah dialog persetujuan (ukuran, sumber, lisensi) ke `%LOCALAPPDATA%\CacheSweep\models\`, lewat file `.part`, bisa dibatalkan dan dilanjutkan, lalu diverifikasi SHA-256. Tidak cocok: dihapus. Ada tombol **Hapus model**. Akses jaringan aplikasi hanya dua: unduhan model dan runtime (Tahap 12) dan pengecekan rilis baru (Tahap 13).
- Prompt hanya berisi path folder, maksimal 12 nama subfolder terbesar, dan ukuran. Tidak ada nama atau isi file. Profil pengguna diganti `%USERPROFILE%`, nama pengguna di tempat lain diganti `%USERNAME%`.
- Seluruh prompt ditulis dalam bahasa jawabannya, karena dengan instruksi berbahasa Inggris model kecil cenderung kembali ke Inggris. Tanda markdown dibuang dari jawaban.
- Hasil uji dengan model asli di laptop pemilik, folder `.gradle` (waktu pertama termasuk memuat model):

| Perangkat | Jawaban pertama | Berikutnya | RAM puncak | VRAM |
|---|---|---|---|---|
| GPU penuh | 4,4 d | 1,3-1,4 d | 0,6 GB | ±2,4 GB |
| GPU sebagian (24 layer) | 4,7 d | 2,2-2,8 d | 1,7 GB | ±1,6 GB |
| CPU | 6,7 d | 5,5-6,2 d | 3,3 GB | 0 |

  Jawaban Indonesia sekarang utuh berbahasa Indonesia, tetapi masih tebakan: untuk `.gradle` ia menyebut Android Studio, padahal Gradle juga dipakai di luar itu.
- Model dimuat saat pertama dipakai, berjalan di thread latar, bisa dibatalkan, jawaban maksimal 180 token / 600 karakter, batas waktu 120 detik, dalam bahasa UI.
- Jawaban AI selalu ReviewOnly, diberi label "Tebakan AI, bisa salah", hanya teks: tidak punya jalur hapus, tidak bisa mencentang, tidak pernah jadi aturan. Sejak Tahap 13 jawabannya disimpan di cache (hash dan teks jawaban saja), tetap berlabel tebakan dan tetap ReviewOnly.
- Perlu Microsoft Visual C++ Redistributable 2015-2022 (x64) di komputer pengguna; tanpanya hanya fitur AI yang gagal, dengan pesan yang jelas.
- `build/publish.ps1` memeriksa bahwa library native, termasuk Vulkan kalau komputer punya `vulkan-1.dll`, termuat dari exe single-file (`--check-ai-runtime`). Sejak Tahap 12 library native tidak ada di exe (69,5 MB); `--check-ai-runtime <folder>` memeriksa bahwa library termuat dari folder runtime. Sebelumnya: 68,6 MB tanpa AI, 93,3 MB dengan Vulkan.

**Tahap 7: laporan otomatis** (disetujui pemilik, selesai)
- Tab **Laporan**: satu tombol memeriksa semua aturan lalu folder di `%USERPROFILE%` (ukuran 500 MB ke atas). Hanya baca.
- Tiga daftar: **Disarankan dibersihkan** (hanya aturan `Safe` yang bisa dicentang), **Pertimbangkan dulu** (aturan lain selain `Info`, dan folder basis pengetahuan yang `Yes` atau `Careful`), **Folder besar tak dikenal** (maksimal 10, `Reporting/ReportFolders.cs`).
- AI menjelaskan folder tak dikenal secara otomatis kalau modelnya sudah terpasang; tidak pernah mengunduh sendiri. **Saran hapus tidak pernah datang dari AI**, dan membuat laporan tidak mengubah apa pun.
- **Pindahkan ke Recycle Bin** (disetujui pemilik) hanya di baris folder tak dikenal. Ini pengecualian yang disengaja untuk aturan 1 di bagian 5: satu folder per klik, dengan dialog konfirmasi berisi path dan ukuran, tidak pernah permanen, dan dicatat di log. Pemicunya selalu klik pengguna, tidak pernah AI. Logikanya di `Reporting/FolderRemover.cs`: hanya di dalam `%USERPROFILE%`, daftar larangan tetap berlaku, ditambah daftar data sensitif (Microsoft, Packages, data browser, CacheSweep, Docker, WSL, `.ssh`, `.gnupg`, `.aws`, `.azure`, `.kube`, Downloads) beserta induknya. Ditolak kalau berisi `.git` atau link, ada path terlalu panjang, tidak terbaca, atau drive tanpa Recycle Bin. Diperiksa ulang tepat sebelum dipindahkan.

**Tahap 8: riwayat pembersihan** (disetujui pemilik)
- Tab **Riwayat**, hanya baca: tabel tanggal, aksi (Bersihkan / Proyek lama / Recycle Bin), target, jumlah file, ukuran yang dibebaskan, dan hasil; total "bulan ini" dan "sepanjang waktu"; tombol **Buka folder log**. Dimuat ulang setiap tab ditampilkan.
- Sumbernya log teks yang sudah ada (bagian 5 aturan 7), jadi tidak ada format log baru dan log versi lama tetap terbaca. Parser ada di `CacheSweep.Core/Cleaning/CleanHistory.cs`: baris tajuk `cleanup finished|cancelled`, baris per aturan (`old-project <path>` berarti proyek lama), dan baris `report folder moved to Recycle Bin|not moved`. Baris yang tidak cocok dilewati, begitu juga baris aturan yang tajuknya tidak sah, sehingga log rusak tidak menghentikan sisanya.
- "Berhasil" = proses tidak dibatalkan (pembersihan) atau folder benar-benar dipindahkan. Folder yang gagal dipindahkan dihitung 0 byte. Isi Recycle Bin dihitung sebagai dibebaskan saat dipindahkan, padahal ruang baru kembali setelah bin dikosongkan; ini dicatat di README.
- Bulan ini = bulan kalender sekarang. Tes memakai file log di sandbox, termasuk baris rusak.

**Tahap 9: tes ViewModel** (disetujui pemilik)
- `tests/CacheSweep.App.Tests` (`net8.0-windows`) menguji `MainViewModel`, `ProjectsViewModel`, `ReportViewModel`, dan riwayat tanpa membuka jendela: kapan perintah Bersihkan/Pindahkan/Cari bisa dijalankan, status sibuk, ganti bahasa, validasi umur proyek (1-36500 hari), dan pengelompokan daftar Laporan.
- Satu-satunya perubahan di kode aplikasi: dialog (`MessageBox`, pemilih folder) lewat `IDialogService` (`Services/IDialogService.cs`, implementasi WPF `WpfDialogService`), dan konstruktor menerima folder log, file setelan, folder model, aturan, Recycle Bin, profil, dan ambang ukuran. Konstruktor tanpa parameter tetap memakai yang asli.
- Tes tidak menyentuh data asli: log, setelan, dan model ada di sandbox, Recycle Bin diganti tiruan, profil laporan adalah folder sandbox. `PumpContext` menjalankan laporan progres dan kelanjutan perintah berurutan di satu thread, seperti thread UI. Tes tidak berjalan paralel karena bahasa disimpan di status statis.

**Tahap 10: CI dan rilis di GitHub Actions** (disetujui pemilik)
- `.github/workflows/ci.yml`: setiap push dan PR ke `main`, di `windows-latest`, SDK dari `global.json`, lalu `dotnet build` dan `dotnet test` (tes Core dan App).
- `.github/workflows/release.yml`: setiap tag `v*` yang di-push: build, tes, lalu `build/publish.ps1`, tanda tangan opsional (Tahap 11), hitung SHA-256 dari file yang benar-benar dilampirkan, lalu buat GitHub Release berisi `CacheSweep.exe` dan hash di catatan rilis. Mulai sekarang rilis dibuat oleh GitHub, bukan dari laptop.
- Pengecekan runtime AI di `publish.ps1` tidak gagal di runner tanpa `vulkan-1.dll`: tanpa driver Vulkan aplikasi hanya memakai library CPU, dan hanya itu yang diperiksa (skrip mencetak apakah Vulkan ada).
- **Belum terverifikasi**: `actionlint` tidak tersedia di mesin pengembangan, jadi YAML hanya ditinjau dengan teliti dan blok PowerShell-nya diurai dengan parser PowerShell. Sebelum push pertama, anggap workflow belum teruji; yang pertama kali membuktikannya adalah run pertama di GitHub (push ke `main` untuk CI, tag untuk rilis).

**Tahap 11: tanda tangan kode** (disetujui pemilik; sertifikatnya harus diurus pemilik sendiri)
Aplikasi dan CI tidak pernah membuat akun, membeli, atau menyimpan kredensial. Riset pada 12 Des 2026 (harga bisa berubah, cek halaman resminya sebelum memutuskan):

| Opsi | Biaya | Syarat dan catatan |
|---|---|---|
| **SignPath Foundation** (signpath.org) | Gratis untuk proyek sumber terbuka | Lisensi OSI (MIT memenuhi), repo publik, MFA di SignPath dan GitHub, halaman kebijakan tanda tangan di README dengan kalimat atribusi, hanya menandatangani biner buatan sendiri. Penerbit yang tampil di Windows adalah **SignPath Foundation**, bukan nama pemilik. Permohonan bisa ditolak, prosesnya manual dan butuh beberapa hari. Ada GitHub Action resmi. |
| **Azure Trusted Signing** (kini bernama Artifact Signing) | Berbayar bulanan; tingkat Basic berkisar US$10 per bulan (angka dari ingatan, halaman harga Microsoft tidak terbaca dalam riset ini: cek dulu) | Butuh langganan Azure dan verifikasi identitas; ketersediaannya untuk perorangan dan negara tertentu terbatas, **belum diverifikasi untuk Indonesia**. Sertifikat jangka pendek diperbarui otomatis. |
| **Sertifikat OV klasik** | Sekitar US$220 sampai US$440 per tahun lewat reseller (Sectigo/Comodo ±US$219, DigiCert ±US$438) | Sejak Juni 2023 kunci wajib ada di token keras atau HSM cloud (mis. eSigner SSL.com, biasanya biaya tambahan); umur sertifikat maksimal sekitar 15 bulan sejak Maret 2026, jadi diperbarui tiap tahun. Perorangan bisa kesulitan verifikasi organisasi. |

- SmartScreen: menurut dokumentasi Microsoft tidak ada opsi yang memberi kepercayaan instan, termasuk EV. Reputasi menempel pada sertifikat dan tumbuh seiring jumlah unduhan, tetapi file bertanda tangan menampilkan nama penerbit dan tidak mulai dari nol di setiap versi.
- **Rekomendasi: SignPath Foundation**, karena gratis dan proyek ini memenuhi syaratnya (MIT, publik). Langkah pemilik ada di bagian Code signing README.
- Langkah di `release.yml` memakai SignPath dan hanya jalan kalau secret `SIGNPATH_API_TOKEN` ada; tanpa itu langkahnya dilewati dengan pesan `notice` dan rilis tetap tanpa tanda tangan. Setelah ditandatangani, hasilnya diperiksa (`Get-AuthenticodeSignature` harus `Valid`) sebelum hash dihitung. Variabel repo yang dibutuhkan: `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`. Konfigurasi artefak di SignPath harus menandatangani `CacheSweep.exe` dari zip hasil unggahan. Langkah ini belum teruji (belum ada akun SignPath).
- Kalau pemilik memilih opsi lain, hanya langkah penandatanganan di `release.yml` yang diganti.

**Tahap 12: exe lebih kecil, runtime llama.cpp diunduh** (disetujui pemilik)
Exe turun dari 93,4 MB menjadi 69,5 MB tanpa pasang apa pun dan tanpa trimming atau framework-dependent (keduanya ditolak pemilik).
- **`mtmd.dll` dibuang.** Itu library multimodal LLamaSharp yang tidak dipakai CacheSweep. Terbukti: dengan runtime tanpa `mtmd.dll`, `llama.dll` termuat (cek publish) dan model menjawab di GPU dan CPU.
- **Library llama.cpp tidak ada di exe.** Paket `LLamaSharp.Backend.Cpu` dan `LLamaSharp.Backend.Vulkan.Windows` 0.30.0 tetap `PackageReference` dengan `ExcludeAssets="all"` (versi terpin dan tersedia untuk `build/make-runtime.ps1`), tetapi props-nya tidak menyalin DLL. LLamaSharp yang terkelola tetap di exe.
- **Runtime = satu zip** `llama-runtime-0.30.0-win-x64.zip` (23.274.298 byte), dibuat `build/make-runtime.ps1` dari isi paket NuGet apa adanya: folder `noavx`, `avx`, `avx2`, `avx512` (masing-masing `ggml-base`, `ggml-cpu`, `ggml`, `llama`) dan `vulkan` (`ggml-base`, `ggml-vulkan`, `ggml`, `llama`), tanpa `mtmd.dll`. Entri terurut dan berstempel waktu tetap, jadi SHA-256 stabil; skrip harus dijalankan di Windows PowerShell 5.1 (hasil `pwsh` berbeda) dan gagal kalau zip tidak cocok dengan pin.
- **Pin di kode** (`Core/Ai/AiRuntime.cs`, seperti `AiModel`): URL `https://github.com/Jiiooo/CacheSweep/releases/download/runtime-0.30.0/llama-runtime-0.30.0-win-x64.zip`, ukuran, dan SHA-256 `29d3931acd01ee83c0030f664bd48ffc3f89a8e6f88730744414c08ce1d20eb5`. Tag tetap `runtime-<versi LLamaSharp>`, bukan "latest". Satu tag dibuat sekali per versi LLamaSharp; versi aplikasi lama tetap memakai tag-nya sendiri.
- **Rilis runtime:** `release.yml` juga jalan untuk tag `runtime-*`: restore NuGet, `make-runtime.ps1` di Windows PowerShell, lalu membuat GitHub Release bertag itu berisi zip.
- **Unduh:** tombol **Unduh model AI** mengunduh runtime dulu lalu model, hanya yang belum ada (`AiSetup`). Dialog konfirmasi menampilkan setiap berkas dengan ukuran dan sumbernya, total, dan folder tujuan. Pengguna lama yang sudah punya model hanya ditawari **Unduh runtime AI (~23,3 MB)**; model tidak diunduh ulang. Runtime diunduh ke `.part`, SHA-256 diperiksa (tidak cocok: dihapus), lalu diekstrak ke `%LOCALAPPDATA%\CacheSweep\runtime\0.30.0\` lewat folder staging yang diganti namanya setelah lengkap. Zip ditolak seluruhnya, sebelum ada yang ditulis, kalau ada entri dengan path absolut, `..`, atau drive; nama berkas di luar daftar; nama ganda; atau ada berkas yang hilang. Hanya HTTPS.
- **Hapus model** menghapus model dan folder runtime-nya (folder versi, staging, `.part`, lalu folder `runtime` kalau kosong). Hanya folder milik aplikasi.
- **Memuat:** `LlamaRuntime` memuat dari folder runtime lewat pemuat eksplisit yang sama (varian CPU yang cocok, ditambah Vulkan bila `vulkan-1.dll` ada) dan urutan GPU → sebagian → CPU tidak berubah. Kegagalan memuat tidak diingat, jadi runtime yang baru diunduh langsung terpakai tanpa restart.
- **`build/publish.ps1`** membangun zip dari cache NuGet, mencocokkannya dengan pin, membukanya, dan menjalankan `CacheSweep.exe --check-ai-runtime <folder>`.
- **Uji lokal:** build *debug* membaca variabel lingkungan `CACHESWEEP_RUNTIME_ZIP` (path zip lokal) sebagai pengganti alamat GitHub. Hanya alamat yang diganti; ukuran dan SHA-256 tetap harus cocok dengan pin. Build Release mengabaikannya (kode file-lokal di `RuntimeStore` ada di `#if DEBUG`).
- **Hasil uji di laptop pemilik** (model asli, zip lokal, folder `.gradle`): ekstraksi 20 berkas; GPU penuh di GTX 1650, 9,0 d pertama dan 1,5 d berikutnya; CPU (tanpa folder `vulkan`) 8,5 d dan 5,4 d. Jawaban sama dengan sebelumnya.
- **Belum terverifikasi:** unduhan nyata dari GitHub dan jalannya `release.yml` untuk tag `runtime-*`; keduanya baru bisa setelah pemilik mendorong tag. Byte zip dari Windows PowerShell di runner GitHub harus sama dengan yang dibuat di laptop; kalau tidak, langkah rilis gagal dengan pesan jelas dan pin diperbarui.
- Tes: `RuntimeTests` (Core) dan `AiViewModelTests` (App) dengan zip palsu di sandbox: hash salah ditolak dan dihapus, zip-slip, nama tak dikenal, berkas hilang, hanya HTTPS, hanya runtime yang ditawarkan saat model ada, dan hapus menghapus keduanya.

**Tahap 13: pengecekan update, cache jawaban AI, screenshot baru** (disetujui pemilik)

*Pengecekan update (akses jaringan kedua)*
- Setelah jendela tampil, di thread latar, aplikasi meminta `https://api.github.com/repos/Jiiooo/CacheSweep/releases/latest` (GET biasa, batas waktu 8 detik). Satu-satunya yang terkirim adalah `User-Agent: CacheSweep/<versi>` dan header `Accept`. Tidak ada data pengguna, cookie, atau token. Aplikasi **tidak pernah mengunduh atau memasang update**; ia hanya menampilkan banner kecil yang bisa ditutup dengan tombol **Buka halaman rilis** yang membuka browser. Alamat yang dibuka selalu `https://github.com/Jiiooo/CacheSweep/releases/tag/<tag>` yang disusun dari tag yang lolos pemeriksaan, bukan `html_url` dari respons.
- Hanya tag `v*` yang terbaca sebagai versi (`ReleaseVersion`, urutan semver). Tag `runtime-*`, tag prarilis (`v1.7.0-rc.1`), dan tag sampah diabaikan. Versi yang berjalan prarilis dianggap lebih lama dari rilisnya. Build lokal tanpa versi (`0.0.0-dev`) tidak pernah bertanya.
- Paling sering sekali sehari: waktu pengecekan (juga yang gagal) disimpan di `settings.json` (`lastUpdateCheck`) bersama tag terbaru yang terlihat (`latestRelease`), jadi dalam 24 jam banner tetap bisa muncul tanpa permintaan baru. Tombol **Tutup** menyimpan `dismissedRelease`: banner untuk rilis itu tidak muncul lagi sampai ada yang lebih baru.
- Bisa dimatikan lewat kotak centang di bawah jendela (`updateCheck`, bawaan nyala). Mati berarti tidak ada permintaan sama sekali.
- Semua kegagalan (offline, batas laju, JSON rusak, waktu habis) diam: tidak ada pesan, tidak ada banner.
- **Versi dari tag:** `release.yml` memeriksa tag `vX.Y.Z[-pra]` dan meneruskan `-Version X.Y.Z[-pra]` ke `build/publish.ps1`, yang meneruskannya sebagai `-p:Version=`. Tanpa itu csproj memberi `0.0.0-dev`.
- **Debug saja:** variabel lingkungan `CACHESWEEP_FAKE_RELEASE=v9.9.9` mengganti GitHub dengan jawaban palsu, mengabaikan setelan dan batas harian, dan tidak menulis apa pun. Build Release mengabaikannya (kodenya di `#if DEBUG`).

*Cache jawaban AI*
- `%LOCALAPPDATA%\CacheSweep\ai-cache.json`. Kuncinya SHA-256 dari nama file model, bahasa UI, dan pertanyaan yang sudah disamarkan (path, subfolder terbesar, dan ukuran dalam keranjang pangkat dua), jadi folder yang berubah banyak mendapat jawaban baru. File hanya berisi hash, teks jawaban, dan waktu; tidak ada path.
- LRU maksimal 500 entri, entri kedaluwarsa 30 hari sejak dibuat, ditulis atomik (file sementara lalu dipindah). File rusak atau versi tak dikenal diabaikan dan diganti pada tulisan berikutnya. Gagal menulis tidak pernah menampilkan error.
- Jawaban dari cache tampil dengan label **Tebakan AI, bisa salah**, tulisan kecil "dari cache", dan tombol **Tanya lagi** yang melewati cache. Tetap `ReviewOnly`, hanya teks. Jawaban kosong atau gagal tidak disimpan.
- **Hapus model** juga menghapus cache.
- Perbaikan kecil di jalan: `RuntimeStore.Remove` tidak lagi gagal kalau folder runtime belum ada (pengguna yang hanya punya model).
- Tes: `UpdateTests`, `AiCacheTests` (Core), `UpdateViewModelTests` dan dua tes hapus-cache di `AiViewModelTests` (App), memakai `HttpMessageHandler` tiruan dan folder sandbox.

*Screenshot*
- README memakai screenshot baru (Inggris, tema gelap, satu terang) dan GIF demo baru, dibuat `build/make-screenshots.ps1` (UI Automation; GIF oleh `build/make-gif.py`) dari exe hasil `build/publish.ps1`, tanpa menekan Bersihkan atau Pindahkan. Aplikasi dijalankan dengan `USERPROFILE`, `LOCALAPPDATA`, `APPDATA`, dan `TEMP` ke profil demo `C:\DemoProfile` (cache, setelan, log, runtime, dan cache AI semuanya data demo) serta `D:\DemoProjects`. Teks yang memuat nama pengguna diburamkan.

## 9. Di luar cakupan v1

Penjadwalan otomatis, registry cleaner, uninstall aplikasi, defrag, mengubah setting Windows (hibernasi, pagefile, service). Jangan dibuat.

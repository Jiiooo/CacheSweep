# CacheSweep

Aplikasi desktop Windows (C#, .NET 8, WPF) untuk mendeteksi dan membersihkan cache dan file sampah. **Spesifikasi lengkapnya ada di [SPEC.md](SPEC.md). Itu sumber kebenaran proyek ini.**

## Saat sesi dimulai

Pemilik proyek tidak akan menulis prompt panjang. Pesan pendek seperti "mulai" atau "lanjut" artinya: kerjakan tahap berikutnya dari SPEC.md.

1. Baca SPEC.md sampai habis.
2. Lihat isi folder dan `git log` untuk tahu tahap mana yang sudah selesai. Kalau belum ada kode, mulai dari Tahap 1.
3. Cek prasyarat: `dotnet --list-sdks` harus menampilkan SDK 8.x. Kalau tidak ada, berhenti dan jelaskan cara memasangnya (`winget install Microsoft.DotNet.SDK.8`). Jangan memasang sendiri tanpa izin.
4. Kerjakan satu tahap sampai kriteria "selesai"-nya terpenuhi, lalu berhenti dan laporkan: apa yang dibuat, cara mencobanya, dan tahap berikutnya.

## Aturan kerja

- Bahasa percakapan dengan pemilik: **Indonesia**. Kode, komentar, nama commit, dan README: **Inggris**.
- Ikuti aturan keamanan di SPEC.md bagian 5 tanpa pengecualian. Saat menguji pembersihan, pakai folder sandbox di tes. Jangan menghapus cache sungguhan di laptop kecuali pemilik memintanya.
- Jalankan `dotnet build` dan `dotnet test` sebelum setiap commit. Jangan commit kalau ada yang gagal.
- Kalau sebuah path di SPEC.md tidak ada di Windows ini, catat dan lewati. Jangan menebak path pengganti tanpa memeriksanya.
- Kalau SPEC.md perlu diubah (misalnya keputusan desain baru), ubah filenya juga supaya tetap sesuai dengan kode.

## Git

- Kalau belum ada repo: `git init`, branch `main`.
- Commit dan push **hanya atas nama `Jiiooo <69598451+Jiiooo@users.noreply.github.com>`**. Atur `user.name` dan `user.email` di repo ini kalau belum sesuai.
- **Jangan pernah** menambahkan baris `Co-Authored-By: Claude` atau "Generated with Claude Code" di commit maupun PR.
- Satu commit per langkah yang berarti, dengan pesan gaya Conventional Commits (`feat:`, `fix:`, `test:`, `docs:`).
- Membuat repo GitHub (`Jiiooo/CacheSweep`) dan push: **tanya pemilik dulu**, lalu buat repo publik dengan `gh repo create` setelah disetujui.

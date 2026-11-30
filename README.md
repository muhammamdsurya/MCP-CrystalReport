# Crystal B1 MCP

[![CoreTests](https://github.com/muhammamdsurya/MCP-CrystalReport/actions/workflows/coretests.yml/badge.svg?branch=main)](https://github.com/muhammamdsurya/MCP-CrystalReport/actions/workflows/coretests.yml)

Server MCP untuk membuat dan mengubah Crystal Report melalui agen AI. Berjalan di Windows, mendukung SAP Business One dan database lain.

## Apa itu MCP?

**MCP (Model Context Protocol)** adalah standar terbuka yang memungkinkan agen AI memakai alat di luar dirinya dengan cara yang seragam. Agen AI bisa berupa Claude, Cursor, Codex, atau GitHub Copilot. Alat di luar bisa berupa file, database, atau aplikasi. Bayangkan seperti port USB-C: satu colokan standar untuk banyak perangkat.

- **MCP server** adalah program kecil yang menyediakan "tool". Proyek ini adalah MCP server.
- **MCP client** adalah agen AI yang memanggil tool tersebut.
- Keduanya berkomunikasi lewat stdio (pesan JSON-RPC). Agen menjalankan file `.exe` server ini di latar belakang, jadi Anda tidak perlu membukanya sendiri.

Pelajari lebih lanjut: [modelcontextprotocol.io](https://modelcontextprotocol.io/docs/getting-started/intro)

## Tujuan tool ini

Membuat Crystal Report lewat percakapan. Anda cukup menulis kebutuhan report dalam bahasa biasa, lalu agen AI akan:

1. membaca struktur data (template atau DSN ODBC),
2. menyusun layout, group, total, format, chart, dan subreport,
3. menyimpan file `.rpt`,
4. mengekspor ke PDF dan membaca isinya untuk memeriksa hasil.

```
Anda (chat) -> Agen AI -> crystal-b1 (server ini) -> runtime Crystal -> file .rpt / .pdf
                                                  -> driver ODBC     -> database
```

Crystal Reports Designer tetap dipakai untuk membuat template: logo, koneksi database, dan cross-tab. Server ini mengisi report di atas template tersebut.

| Tool | Fungsi |
|---|---|
| `server_info` | Menampilkan konfigurasi, versi runtime Crystal, dan bitness |
| `get_spec_reference` | Referensi format spec untuk agen AI |
| `list_odbc_dsn` / `describe_dsn` | Menampilkan DSN, tabel, kolom, dan contoh data |
| `list_reports` | Daftar `.rpt` di folder templates dan output |
| `create_report` | Membuat `.rpt` baru dari template |
| `modify_report` | Mengubah `.rpt` yang sudah ada, dengan cadangan `.bak` saat menimpa file sumber |
| `inspect_report` | Membaca isi `.rpt`: field, formula, group, section, objek |
| `export_report` | Mengekspor ke PDF, xlsx, csv, atau teks, beserta preview teks |

Kemampuan utama:

- Layout otomatis dari daftar kolom, group, dan total.
- Section tambahan, page break, dan warna latar section.
- Format angka dan tanggal: desimal, simbol mata uang, angka negatif, dan pola tanggal.
- Conditional formatting: warna, huruf tebal, latar, dan penyembunyian objek.
- Chart bar, line, area, pie, dan doughnut.
- Subreport yang terhubung ke report utama.

---

## 1. Requirements

| Kebutuhan | Keterangan | Unduh |
|---|---|---|
| Windows 10 atau 11 | | |
| Agen AI yang mendukung MCP | Pilih salah satu | [Claude Desktop](https://claude.com/download), [Claude Code](https://code.claude.com/docs/en/overview), [Cursor](https://cursor.com/downloads), [VS Code](https://code.visualstudio.com/download) + GitHub Copilot, [Codex CLI](https://github.com/openai/codex) |
| Crystal Reports Designer | Untuk membuat template. Berbayar, tersedia versi trial. CR 2016 = 32-bit, CR 2020/2025 = 64-bit. | [SAP Crystal Reports](https://www.sap.com/products/data-cloud/crystal-reports.html) |
| Runtime SAP Crystal Reports for Visual Studio 13.0.x | Gratis. Dipakai server untuk membaca dan menulis `.rpt`. | [Unduh (SAP)](https://www.sap.com/products/data-cloud/crystal-reports.html#visual-studio), [daftar Service Pack](https://help.sap.com/docs/SUPPORT_CONTENT/crystalreports/3354091173.html) |
| .NET SDK 8 atau lebih baru | Untuk build | [dotnet.microsoft.com](https://dotnet.microsoft.com/download) |
| .NET Framework 4.8 | Sudah bawaan Windows 10 (1903+) dan 11. Pasang hanya bila belum ada. | [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48) |
| Git | Untuk mengunduh kode | [Git for Windows](https://git-scm.com/download/win) |
| Driver ODBC database | Sesuai database proyek | [SQL Server](https://learn.microsoft.com/en-us/sql/connect/odbc/download-odbc-driver-for-sql-server), [SAP HANA Client](https://tools.hana.ondemand.com/#hanatools), [Access Database Engine](https://www.microsoft.com/en-us/download/details.aspx?id=54920) (driver CSV 64-bit untuk data contoh) |

> **Penting:** runtime Crystal, driver ODBC, dan hasil build harus memiliki bit yang sama. CR 2016 memakai 32-bit. CR 2020 dan 2025 memakai 64-bit.

### Cara menjalankan perintah

Setiap perintah di README ini ditandai **PowerShell** atau **CMD**. Salin seluruh isi blok, tempel di jendela yang sesuai, lalu tekan Enter.

- PowerShell: tekan `Win + R`, ketik `powershell`, Enter.
- CMD: tekan `Win + R`, ketik `cmd`, Enter.
- Perintah `git`, `claude`, dan `CrystalB1Mcp.exe` sama di kedua shell. Perbedaannya hanya pada perintah khusus PowerShell (`Get-ChildItem`, `Set-ExecutionPolicy`, file `.ps1`) dan pada tanda kutip.
- Pindah dulu ke folder repositori (`cd MCP-CrystalReport`) sebelum menjalankan `build.ps1` atau `smoke-test.ps1`.

## 2. Installation

### Langkah 1. Periksa versi Crystal Designer

**PowerShell**
```powershell
Get-ChildItem "C:\Program Files (x86)\SAP BusinessObjects","C:\Program Files\SAP BusinessObjects" -Recurse -Filter crw32.exe -ErrorAction SilentlyContinue | Select FullName, @{n='Versi';e={$_.VersionInfo.ProductVersion}}
```

**CMD** (hanya menampilkan lokasi file; baris yang foldernya tidak ada akan menampilkan ERROR, itu normal)
```bat
where /r "C:\Program Files (x86)\SAP BusinessObjects" crw32.exe
where /r "C:\Program Files\SAP BusinessObjects" crw32.exe
```

- Path berisi `win32_x86` atau versi `14.2.x` (CR 2016): gunakan **32-bit**.
- Path berisi `win64_x64` atau versi `14.3.x` ke atas (CR 2020/2025): gunakan **64-bit**.

### Langkah 2. Pasang runtime Crystal

Unduh MSI runtime dari [SAP Crystal Reports, version for Visual Studio](https://www.sap.com/products/data-cloud/crystal-reports.html#visual-studio). Daftar semua Service Pack ada di [SAP Help Portal](https://help.sap.com/docs/SUPPORT_CONTENT/crystalreports/3354091173.html). Klik kanan file MSI, lalu pilih **Run as administrator**.

| Bit | File |
|---|---|
| 32-bit | `CRRuntime_32bit_13_0_xx.msi` |
| 64-bit | `CRRuntime_64bit_13_0_xx.msi` |

Pilih Service Pack terbaru yang menyediakan bit sesuai Designer Anda. Periksa hasil instalasi:

**PowerShell**
```powershell
Get-ChildItem C:\Windows\Microsoft.NET\assembly\GAC_MSIL -Directory -Filter CrystalDecisions.* | Select Name
```

**CMD**
```bat
dir /b C:\Windows\Microsoft.NET\assembly\GAC_MSIL\CrystalDecisions.*
```

Daftar `CrystalDecisions.CrystalReports.Engine`, `CrystalDecisions.Shared`, dan `CrystalDecisions.ReportAppServer.*` harus muncul.

### Langkah 3. Clone & build

Build otomatis memakai DLL Crystal dari GAC hasil Langkah 2. Hapus `-Platform x86` untuk build 64-bit.

**PowerShell**
```powershell
git clone https://github.com/muhammamdsurya/MCP-CrystalReport.git
cd MCP-CrystalReport
Set-ExecutionPolicy -Scope Process Bypass
.\build.ps1 -Test -Platform x86
```

**CMD**
```bat
git clone https://github.com/muhammamdsurya/MCP-CrystalReport.git
cd MCP-CrystalReport
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test -Platform x86
```

Hasil yang diharapkan:

- `Hasil: 48 pass, 0 fail` (uji tanpa runtime Crystal).
- File exe tersalin ke `C:\Tools\CrystalB1Mcp`.
- Folder `C:\CrystalMcp\templates` dan `C:\CrystalMcp\output` terbentuk.
- Output `--info` menampilkan `crystalEngineVersion: 13.0.x` dan `processBitness` yang sesuai.

Opsi `build.ps1`: `-Platform x64|x86` (default x64), `-InstallDir <folder>` (default `C:\Tools\CrystalB1Mcp`), `-CrystalDir <folder>` (bila DLL Crystal tidak ada di GAC), `-Test` (jalankan uji dulu).

### Langkah 4. Siapkan template

Simpan template di `C:\CrystalMcp\templates`. Gunakan nama file tanpa spasi. Setiap pengguna membuat template dengan logo dan nama perusahaannya sendiri.

Repositori hanya menyertakan `examples\templates\Template_Contoh.rpt`. Template ini netral, tanpa logo, berukuran A4 landscape, dengan Page Header a dan b. Template ini dipakai smoke test dan dapat menjadi titik awal.

**Template kop: `Template_Logo.rpt`** (template default):

1. Di Crystal Designer, pilih **File > New > Blank Report**, lalu **Cancel** pada Database Expert. Alternatif: salin `Template_Contoh.rpt` ke folder templates dengan nama `Template_Logo.rpt`, lalu buka di Designer.
2. Atur kertas, orientasi, dan margin melalui **File > Page Setup**.
3. Letakkan logo dan judul di **Page Header** (**Insert > Picture**).
4. Opsional, untuk spec low-level: klik kanan Page Header, pilih **Insert Section Below**, lalu biarkan Page Header b kosong sebagai tempat isi report. Pada mode `layout`, judul dan header kolom otomatis diletakkan di Page Header tepat di bawah logo, jadi Page Header b sebaiknya dibuat setipis mungkin.
5. Simpan sebagai `C:\CrystalMcp\templates\Template_Logo.rpt`.

**Template data: misalnya `Penjualan_Data.rpt`** (disarankan untuk data asli):

1. Buka `Template_Logo.rpt`, lalu buka **Database Expert**. Pilih koneksi (SQL Server, HANA, ODBC, atau Command), tabel, dan link.
2. Jangan letakkan field di halaman. Simpan dengan **Save As** `Penjualan_Data.rpt`.

### Langkah 5. Register MCP di agen AI

Gunakan konfigurasi berikut (sama dengan `mcp.example.json`). Sesuaikan nama template.

```json
{
  "mcpServers": {
    "crystal-b1": {
      "command": "C:\\Tools\\CrystalB1Mcp\\CrystalB1Mcp.exe",
      "env": {
        "CRMCP_HOME": "C:\\CrystalMcp",
        "CRMCP_DEFAULT_TEMPLATE": "Template_Logo.rpt"
      }
    }
  }
}
```

| Aplikasi | Lokasi konfigurasi |
|---|---|
| Claude Desktop | **Settings > Developer > Edit Config**. Tutup aplikasi dari tray sebelum membuka ulang. |
| Claude Code | Perintah di bawah, atau file `.mcp.json` di folder proyek. |
| Cursor | `.cursor\mcp.json` (per proyek) atau `%USERPROFILE%\.cursor\mcp.json` (semua proyek). |
| VS Code (GitHub Copilot) | `.vscode\mcp.json` di folder proyek. Ganti `"mcpServers"` menjadi `"servers"`. |
| Aplikasi MCP lain | Daftarkan sebagai server stdio dengan path exe dan env di atas. |

Claude Code:

**PowerShell** (tanda `--` wajib dikutip)
```powershell
claude mcp add crystal-b1 --scope user -e CRMCP_HOME=C:\CrystalMcp -e CRMCP_DEFAULT_TEMPLATE=Template_Logo.rpt '--' C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe
```

**CMD** (tanda `--` tanpa kutip)
```bat
claude mcp add crystal-b1 --scope user -e CRMCP_HOME=C:\CrystalMcp -e CRMCP_DEFAULT_TEMPLATE=Template_Logo.rpt -- C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe
```

- Tulis nama server tepat setelah `mcp add`.
- Di PowerShell, `--` tanpa kutip dibuang oleh PowerShell dan muncul error `missing required argument`.
- Alternatif tanpa perintah: simpan konfigurasi JSON di atas sebagai `.mcp.json` di folder proyek, lalu jalankan `claude` dari folder itu.

### Langkah 6. Testing

1. Mulai ulang aplikasi agen AI.
2. Kirim pesan: `Cek server crystal-b1. Template apa saja yang tersedia?`
3. Jika versi 13.0.x dan daftar template tampil, server siap digunakan. Lanjutkan ke [Vibe the Report](#3-vibe-the-report).

### Opsional: uji dengan data contoh

Data dummy di `examples\data` dapat dipakai untuk mencoba semua tool. Jalankan dari folder repositori.

1. Buat DSN ke folder data contoh. Pilih blok yang bitnya sama dengan build.

   **PowerShell** (32-bit)
   ```powershell
   Add-OdbcDsn -Name DUMMY_HPP_CSV -DriverName "Microsoft Text Driver (*.txt; *.csv)" -DsnType User -Platform 32-bit -SetPropertyValue @("DefaultDir=$PWD\examples\data")
   ```

   **PowerShell** (64-bit, butuh [Access Database Engine](https://www.microsoft.com/en-us/download/details.aspx?id=54920) bila driver belum ada)
   ```powershell
   Add-OdbcDsn -Name DUMMY_HPP_CSV -DriverName "Microsoft Access Text Driver (*.txt, *.csv)" -DsnType User -Platform 64-bit -SetPropertyValue @("DefaultDir=$PWD\examples\data")
   ```

   **CMD**: tidak ada perintah setara. Buka ODBC Administrator, lalu tambahkan User DSN `DUMMY_HPP_CSV` yang mengarah ke folder `examples\data`.
   ```bat
   C:\Windows\SysWOW64\odbcad32.exe
   ```
   Perintah di atas untuk 32-bit. Untuk 64-bit, jalankan `C:\Windows\System32\odbcad32.exe`.

2. Jalankan smoke test:

   **PowerShell**
   ```powershell
   .\smoke-test.ps1
   ```

   **CMD**
   ```bat
   powershell -NoProfile -ExecutionPolicy Bypass -File .\smoke-test.ps1
   ```

Semua langkah harus berstatus **OK**. Hasil tersimpan di folder uji `%TEMP%\crmcp_smoke\home\output`, sehingga folder kerja tetap kosong. Contoh fitur lanjutan ada di file `Contoh_Lanjutan_v2.pdf` di folder uji tersebut. Jika ada langkah yang gagal, periksa `smoke-test-result.txt`. Untuk menguji exe di lokasi lain, tambahkan `-Exe <path exe>`.

Smoke test juga memeriksa regresi. Hasil `verify` dan `textPreview` tiap langkah dibandingkan dengan snapshot di `examples\expected` (jam cetak, path absolut, dan baris kosong berlebih diabaikan). Bila berbeda, langkah berstatus **GAGAL**, potongan diff tampil di layar dan di log, dan skrip keluar dengan kode 1. Bila perubahan hasil memang disengaja, tulis ulang snapshot lalu periksa diff-nya di git sebelum commit:

**PowerShell**
```powershell
.\smoke-test.ps1 -UpdateGolden
```

**CMD**
```bat
powershell -NoProfile -ExecutionPolicy Bypass -File .\smoke-test.ps1 -UpdateGolden
```

## 3. Vibe the Report

| Kebutuhan | Contoh perintah |
|---|---|
| Cek kesiapan | Cek server crystal-b1. Template apa saja yang tersedia? |
| Lihat isi data | Field apa saja yang ada di template [nama template]? |
| Buat report | Buat report dari [nama template]. Group per [field], urutkan berdasarkan [field]. Kolom: [field dan format]. Total [field] per group. Simpan sebagai [nama file].rpt. |
| Ubah report | Pada [nama file].rpt, [ganti judul kolom / lebarkan kolom / tambah parameter / tambah filter]. |
| Format | Tampilkan [field tanggal] dengan format dd-MMM-yyyy. Tampilkan angka negatif dalam kurung dan berwarna merah. |
| Section dan kondisi | Tambahkan section Details kedua untuk catatan. Sembunyikan section itu jika catatan kosong. |
| Chart | Tambahkan chart batang total [field] per [field group] di Report Footer. |
| Subreport | Sisipkan [file].rpt sebagai subreport di Group Footer, terhubung melalui [field]. |
| Cek hasil | Ekspor [nama file].rpt ke PDF, lalu periksa hasilnya. |

**Contoh:** Buat report dari Penjualan_Data.rpt. Group per CardName, urutkan berdasarkan DocDate. Kolom DocNum, DocDate (dd-MMM-yyyy), ItemCode, Quantity (2 desimal), LineTotal (2 desimal, total per customer). Simpan sebagai Laporan_Penjualan.rpt.

**Note:**

- Setelah membuat atau mengubah report, minta ekspor PDF untuk pemeriksaan.
- Semua hasil tersimpan di `C:\CrystalMcp\output`.
- Cadangan `.bak` hanya dibuat saat `modify_report` menimpa file sumbernya sendiri. `create_report` dengan `overwrite` dan `export_report` menimpa file lama tanpa cadangan.
- File output yang sudah ada tidak ditimpa kecuali diminta (`overwrite`).

## 4. Troubleshoot

| Masalah | Solusi |
|---|---|
| `build.ps1` tidak dapat dijalankan | Di PowerShell, jalankan `Set-ExecutionPolicy -Scope Process Bypass` terlebih dahulu. Di CMD, pakai `powershell -ExecutionPolicy Bypass -File .\build.ps1`. |
| Build gagal: assembly `CrystalDecisions.*` tidak ditemukan | Runtime belum terpasang (ulangi Langkah 2), atau DLL ada di folder lain: tambahkan `-CrystalDir <folder berisi DLL>`. |
| crystal-b1 tidak muncul | Periksa path exe dan konfigurasi, lalu mulai ulang aplikasi agen AI. |
| Muncul "Logon failed" | Bit DSN atau driver berbeda. Minta agen menjalankan `list_odbc_dsn`: DSN dengan `usable=false` tidak bisa dipakai server ini. Samakan 32/64-bit dengan hasil build. |
| Muncul "Parameter belum diisi" | Cek `warnings` di hasil export: nama parameter yang salah ketik ditampilkan di sana. Huruf besar/kecil tidak berpengaruh. |
| Muncul "Template tidak ditemukan" | Pastikan file ada di `C:\CrystalMcp\templates` dan namanya benar. |
| Muncul "Tabel '...' tidak ada di DSN" | Jalankan `describe_dsn` tanpa `table` untuk melihat nama tabel yang benar. |
| Muncul "File output sudah ada" | Minta agen menimpa file (`overwrite`), atau simpan dengan nama lain. |
| Muncul "Section ... tidak ditemukan" | Buat section tersebut di template, atau minta agen AI menambahkannya. |
| Muncul "Path di luar folder yang diizinkan" | Pindahkan file ke `C:\CrystalMcp`, atau tambahkan foldernya di `CRMCP_ALLOWED_DIRS`. |
| Muncul "file TIDAK disimpan" | Ada operasi yang gagal. Minta agen AI membaca pesan error lalu memperbaikinya. |
| Chart ditolak | Field `by` harus group terluar untuk chart di Report Header/Footer. Untuk group lain, letakkan chart di Group Header/Footer. |
| Tulisan terpotong di PDF | Minta agen AI memendekkan judul kolom atau melebarkan kolom. |
| Error `crdb_adoplus` atau assembly Crystal saat berjalan | Runtime Crystal dengan bit yang sama belum terpasang. |
| Exe terkunci saat build ulang | Tutup aplikasi agen AI dulu, karena agen menjalankan exe di latar belakang. |
| Masalah belum teratasi | Kirim pesan error lengkap ke tim pengelola. |

## 5. Security

- Jangan menulis password database di chat. Gunakan DSN dengan kredensial tersimpan atau Windows Authentication.
- Password di argumen operasi ditampilkan sebagai `***` di log hasil tool, tetapi tetap tersimpan di riwayat chat bila Anda menuliskannya.
- Gunakan data dummy saat menyusun layout.
- Server hanya dapat membaca dan menulis di `CRMCP_HOME`, folder templates/output, dan `CRMCP_ALLOWED_DIRS`.
- `describe_dsn` hanya menjalankan query pada tabel yang terdaftar di katalog database, sehingga nama tabel tidak bisa disisipi perintah SQL.

---

## Reference

### Environment variable (opsional)

Diisi di bagian `env` konfigurasi MCP (Langkah 5).

| Variabel | Default | Fungsi |
|---|---|---|
| `CRMCP_HOME` | `C:\CrystalMcp` | Folder kerja |
| `CRMCP_TEMPLATE_DIR` | `{HOME}\templates` | Folder template |
| `CRMCP_OUTPUT_DIR` | `{HOME}\output` | Folder hasil `.rpt`, `.pdf`, `.bak` |
| `CRMCP_DEFAULT_TEMPLATE` | `Template_Logo.rpt` | Template jika tidak disebutkan |
| `CRMCP_DEFAULT_DSN` | Kosong | DSN ODBC default |
| `CRMCP_ALLOWED_DIRS` | Kosong | Folder tambahan yang boleh diakses, dipisahkan `;` |

### Testing tanpa agen AI

Perintah sama untuk **PowerShell** dan **CMD**:

```bat
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --info
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --call list_reports
```

- `--info`: menampilkan konfigurasi dan runtime.
- `--call <tool> [args.json]`: menjalankan satu tool, dengan argumen opsional dari file JSON. Contoh file argumen ada di folder `examples`, misalnya `--call inspect_report examples\basic_inspect.json`.
- Exit code: `0` sukses, `1` tool gagal, `2` tool atau argumen tidak dikenal.

### Update

**PowerShell**
```powershell
git pull
.\build.ps1 -Platform x86
```

**CMD**
```bat
git pull
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Platform x86
```

Sesuaikan `-Platform` dengan bit Anda. Tutup aplikasi agen AI sebelum build ulang agar file exe tidak terkunci.

### Scope

- Koneksi SQL Server, HANA, dan B1 dibuat melalui Database Expert di template. Server hanya dapat membuat koneksi ODBC DSN.
- Cross-tab tidak dapat dibuat melalui runtime Crystal. Rancang cross-tab di Crystal Designer, lalu sisipkan sebagai subreport.
- Chart hanya berbasis group.
- Subreport diambil dari file `.rpt` yang sudah ada.
- Pola tanggal belum mendukung nama hari (`ddd`, `dddd`). Gunakan formula untuk kebutuhan tersebut.
- Ukuran kertas yang didukung: A4, Letter, Legal, Folio.

### Pengembangan berikutnya

CI sudah ada: GitHub Actions (`.github/workflows/coretests.yml`) menjalankan CoreTests di runner Windows pada setiap push dan pull request ke `main`.

Ide yang bisa dikembangkan:

1. **Test lebih luas**: test khusus `LayoutCompiler`.
2. **Log audit**: catat setiap operasi (waktu, tool, file) ke `CRMCP_HOME\logs`.
3. **Fitur MCP lain**: SPEC_REFERENCE sebagai `resources`, contoh perintah sebagai `prompts`, notifikasi progress untuk export yang lama, dan dukungan versi protokol MCP terbaru.
4. **Koneksi subreport**: `set_datasource_dsn` ikut mengganti koneksi subreport.
5. **Format lanjutan**: group descending, serta nama hari (`ddd`/`dddd`) lewat formula yang dibuat otomatis.
6. **Format angka per proyek**: env `CRMCP_NUMBER_CULTURE`, karena simbol desimal default sekarang mengikuti Regional Settings Windows di mesin server.
7. **`diff_report`**: membandingkan dua `.rpt` sebelum menimpa.
8. **Distribusi**: rilis zip di GitHub Releases, dan deteksi bit otomatis di `build.ps1`.

### Repository Structure

```
src/CrystalB1Mcp/   kode server
  Program.cs          entry point: mode server, --info, --call
  Core/               logika murni, bisa diuji tanpa Crystal
    McpServer.cs        protokol MCP (JSON-RPC lewat stdio)
    ToolHandlers.cs     implementasi tiap tool + path guard
    SpecTranslator.cs   spec create_report -> daftar operasi + validasi
    LayoutCompiler.cs   spec.layout -> posisi objek otomatis
    DatePattern.cs      pola tanggal .NET -> format Crystal
    ServerConfig.cs     environment variable + folder yang diizinkan
    Json.cs             parser/serializer JSON tanpa dependency
  Crystal/            akses runtime Crystal (engine API + RAS)
  Odbc/               daftar DSN dan isi database lewat ODBC
  Docs/               tools.json (daftar tool) dan SPEC_REFERENCE.md
tests/              CoreTests (tanpa runtime Crystal)
examples/           contoh spec, data dummy (examples/data), snapshot smoke test (examples/expected)
build.ps1           build dan instalasi
smoke-test.ps1      uji semua tool dengan runtime Crystal
mcp.example.json    contoh konfigurasi agen AI
Panduan_Crystal_B1_MCP.docx   panduan singkat pengguna
Dokumentasi_Teknis_Crystal_B1_MCP.docx   arsitektur, struktur kode, dan tech stack untuk pengembang
```

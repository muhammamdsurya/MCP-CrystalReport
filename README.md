# Crystal B1 MCP

Server MCP untuk membuat dan mengubah Crystal Report melalui agen AI.

Server berjalan di Windows (stdio). Agen AI dapat membuat, mengubah, memeriksa, dan mengekspor file `.rpt`. Mendukung SAP Business One dan database lain.

| Tool | Fungsi |
|---|---|
| `server_info` | Menampilkan konfigurasi, versi runtime Crystal, dan bitness |
| `get_spec_reference` | Referensi format spec untuk agen AI |
| `list_odbc_dsn` / `describe_dsn` | Menampilkan DSN, tabel, kolom, dan contoh data |
| `list_reports` | Daftar `.rpt` di folder templates dan output |
| `create_report` | Membuat `.rpt` baru dari template |
| `modify_report` | Mengubah `.rpt` yang sudah ada, dengan cadangan `.bak` otomatis |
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

- Windows 10 atau 11.
- Agen AI yang mendukung MCP, misalnya Claude Code, Cursor, atau Codex.
- Crystal Reports Designer.
- Crystal Reports runtime for Visual Studio 13.0.x.
- .NET SDK 8 atau lebih baru, serta Git.
- Driver database proyek, misalnya SQL Server atau HANA.

> **Note:** runtime, driver, dan hasil build harus memiliki bit yang sama. CR 2016 memakai 32-bit. CR 2020 dan 2025 memakai 64-bit.

## 2. Installation

### Langkah 1. Periksa versi Crystal Designer

```powershell
Get-ChildItem "C:\Program Files (x86)\SAP BusinessObjects","C:\Program Files\SAP BusinessObjects" -Recurse -Filter crw32.exe -ErrorAction SilentlyContinue |
  Select FullName, @{n='Versi';e={$_.VersionInfo.ProductVersion}}
```

- Path `win32_x86` atau versi `14.2.x` (CR 2016): gunakan **32-bit**.
- Path `win64_x64` atau versi `14.3.x` ke atas (CR 2020/2025): gunakan **64-bit**.

### Langkah 2. Pasang runtime Crystal

Unduh MSI runtime dari SAP Software Downloads, bagian *SAP Crystal Reports for Visual Studio*.

| Bit | File |
|---|---|
| 32-bit | `CRRuntime_32bit_13_0_39.msi` (SP 39, versi 32-bit terakhir) |
| 64-bit | `CRRuntime_64bit_13_0_xx.msi` (SP terbaru) |

Periksa hasil instalasi:

```powershell
Get-ChildItem C:\Windows\Microsoft.NET\assembly\GAC_MSIL -Directory -Filter CrystalDecisions.* | Select Name
```

### Langkah 3. Clone & build

```powershell
git clone https://github.com/muhammamdsurya/MCP-CrystalReport.git
cd MCP-CrystalReport
Set-ExecutionPolicy -Scope Process Bypass

# Salin DLL Crystal dari GAC sebagai referensi build
New-Item C:\Tools\CrystalRefs -ItemType Directory -Force | Out-Null
Get-ChildItem C:\Windows\Microsoft.NET\assembly\GAC_MSIL\CrystalDecisions.*, C:\Windows\Microsoft.NET\assembly\GAC_32\CrystalDecisions.* `
  -Recurse -Filter *.dll -ErrorAction SilentlyContinue | Copy-Item -Destination C:\Tools\CrystalRefs -Force

.\build.ps1 -Test -Platform x86 -CrystalDir C:\Tools\CrystalRefs   # 32-bit
# .\build.ps1 -Test -CrystalDir C:\Tools\CrystalRefs              # 64-bit
```

Hasil :

- `Hasil: 37 pass, 0 fail` (uji tanpa runtime Crystal).
- File exe tersalin ke `C:\Tools\CrystalB1Mcp`.
- Folder `C:\CrystalMcp\templates` dan `C:\CrystalMcp\output` terbentuk.
- `--info` menampilkan `crystalEngineVersion: 13.0.x` dan `processBitness` yang sesuai.

### Langkah 4. Siapkan template

Simpan template di `C:\CrystalMcp\templates`. Gunakan nama file tanpa spasi. Setiap pengguna membuat template dengan logo dan nama perusahaannya sendiri.

Repositori hanya menyertakan `examples\templates\Template_Contoh.rpt`. Template ini netral, tanpa logo, berukuran A4 landscape, dengan Page Header a dan b. Template ini dipakai smoke test dan dapat menjadi titik awal.

**Template kop: `Template_Logo.rpt`** (template default):

1. Di Crystal Designer, pilih **File > New > Blank Report**, lalu **Cancel** pada Database Expert. Alternatif: salin `Template_Contoh.rpt` ke folder templates dengan nama `Template_Logo.rpt`, lalu buka di Designer.
2. Atur kertas, orientasi, dan margin melalui **File > Page Setup**.
3. Letakkan logo dan judul di **Page Header** (**Insert > Picture**).
4. Klik kanan Page Header, pilih **Insert Section Below**. Biarkan Page Header b kosong untuk isi report.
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

Claude Code (PowerShell):

```powershell
claude mcp add crystal-b1 --scope user -e CRMCP_HOME=C:\CrystalMcp -e CRMCP_DEFAULT_TEMPLATE=Template_Logo.rpt '--' C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe
```

- Tulis nama server tepat setelah `mcp add`.
- Di PowerShell, tanda `--` wajib dikutip (`'--'`). Tanpa kutip, PowerShell membuangnya dan muncul error `missing required argument`.
- Alternatif tanpa perintah: simpan konfigurasi JSON di atas sebagai `.mcp.json` di folder proyek, lalu jalankan `claude` dari folder itu.

### Langkah 6. Testing

1. Mulai ulang aplikasi agen AI.
2. Kirim pesan: `Cek server crystal-b1. Template apa saja yang tersedia?`
3. Jika versi 13.0.x dan daftar template tampil, server siap digunakan. Lanjutkan ke [Cara Penggunaan](#3-cara-penggunaan).

### Opsional: uji dengan data contoh

Data dummy di `examples\data` dapat dipakai untuk mencoba semua tool.

1. Buat DSN ke folder data contoh (sesuaikan path repositori):

   ```powershell
   # 32-bit
   Add-OdbcDsn -Name DUMMY_HPP_CSV -DriverName "Microsoft Text Driver (*.txt; *.csv)" -DsnType User -Platform 32-bit `
     -SetPropertyValue @("DefaultDir=$PWD\examples\data")
   # 64-bit
   # Add-OdbcDsn -Name DUMMY_HPP_CSV -DriverName "Microsoft Access Text Driver (*.txt, *.csv)" -DsnType User -Platform 64-bit `
   #   -SetPropertyValue @("DefaultDir=$PWD\examples\data")
   ```

   Jika perintah ditolak, buat DSN melalui ODBC Administrator (`C:\Windows\SysWOW64\odbcad32.exe` untuk 32-bit, `C:\Windows\System32\odbcad32.exe` untuk 64-bit).
2. Jalankan:

   ```powershell
   .\smoke-test.ps1
   ```

Semua langkah harus berstatus **OK**. Hasil tersimpan di folder uji `%TEMP%\crmcp_smoke\home\output`, sehingga folder kerja tetap kosong. Contoh fitur lanjutan ada di `Contoh_Lanjutan_v2.pdf`. Jika ada langkah yang gagal, periksa `smoke-test-result.txt`.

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
- File yang ditimpa dicadangkan otomatis (`.bak`).

## 4. Troubleshoot

| Masalah | Solusi |
|---|---|
| `build.ps1` tidak dapat dijalankan | Jalankan `Set-ExecutionPolicy -Scope Process Bypass` terlebih dahulu. |
| Build gagal: assembly `CrystalDecisions.*` tidak ditemukan | Runtime belum terpasang atau `-CrystalDir` salah. Ulangi Langkah 2 dan 3. |
| crystal-b1 tidak muncul | Periksa path exe dan konfigurasi, lalu mulai ulang aplikasi agen AI. |
| Muncul "Logon failed" | Bit DSN atau driver berbeda. Samakan 32/64-bit dengan hasil build. |
| Muncul "Template tidak ditemukan" | Pastikan file ada di `C:\CrystalMcp\templates` dan namanya benar. |
| Muncul "Section ... tidak ditemukan" | Buat section tersebut di template, atau minta agen AI menambahkannya. |
| Muncul "Path di luar folder yang diizinkan" | Pindahkan file ke `C:\CrystalMcp`, atau tambahkan foldernya di `CRMCP_ALLOWED_DIRS`. |
| Muncul "file TIDAK disimpan" | Ada operasi yang gagal. Minta agen AI membaca pesan error lalu memperbaikinya. |
| Chart ditolak | Field `by` harus group terluar untuk chart di Report Header/Footer. Untuk group lain, letakkan chart di Group Header/Footer. |
| Tulisan terpotong di PDF | Minta agen AI memendekkan judul kolom atau melebarkan kolom. |
| Error `crdb_adoplus` atau assembly Crystal saat berjalan | Runtime Crystal dengan bit yang sama belum terpasang. |
| Masalah belum teratasi | Kirim pesan error lengkap ke tim pengelola. |

## 5. Security

- Jangan menulis password database di chat. Gunakan DSN dengan kredensial tersimpan atau Windows Authentication.
- Gunakan data dummy saat menyusun layout.
- Server hanya dapat membaca dan menulis di `CRMCP_HOME`, folder templates/output, dan `CRMCP_ALLOWED_DIRS`.

---

## Reference

### .env (opsional)

| Variabel | Default | Fungsi |
|---|---|---|
| `CRMCP_HOME` | `C:\CrystalMcp` | Folder kerja |
| `CRMCP_TEMPLATE_DIR` | `{HOME}\templates` | Folder template |
| `CRMCP_OUTPUT_DIR` | `{HOME}\output` | Folder hasil `.rpt`, `.pdf`, `.bak` |
| `CRMCP_DEFAULT_TEMPLATE` | `Template_Logo.rpt` | Template jika tidak disebutkan |
| `CRMCP_DEFAULT_DSN` | Kosong | DSN ODBC default |
| `CRMCP_ALLOWED_DIRS` | Kosong | Folder tambahan yang boleh diakses, dipisahkan `;` |

### Testing tanpa agen AI

```powershell
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --info                       # konfigurasi dan runtime
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --call <tool> <args.json>    # menjalankan satu tool
```

### Update

```powershell
git pull
.\build.ps1 -Platform x86 -CrystalDir C:\Tools\CrystalRefs   # sesuaikan bit
```

Tutup aplikasi agen AI sebelum build ulang agar file exe tidak terkunci.

### Scope

- Koneksi SQL Server, HANA, dan B1 dibuat melalui Database Expert di template. Server hanya dapat membuat koneksi ODBC DSN.
- Cross-tab tidak dapat dibuat melalui runtime Crystal. Rancang cross-tab di Crystal Designer, lalu sisipkan sebagai subreport.
- Chart hanya berbasis group.
- Subreport diambil dari file `.rpt` yang sudah ada.
- Pola tanggal belum mendukung nama hari (`ddd`, `dddd`). Gunakan formula untuk kebutuhan tersebut.

### Repository Structure

```
src/CrystalB1Mcp/   kode server (Core, Odbc, Crystal), Docs/tools.json, Docs/SPEC_REFERENCE.md
tests/              CoreTests (tanpa runtime Crystal)
examples/           contoh spec dan data dummy (examples/data)
build.ps1           build dan instalasi
smoke-test.ps1      uji semua tool
mcp.example.json    contoh konfigurasi agen AI
Panduan_Crystal_B1_MCP.docx   panduan singkat pengguna
Dokumentasi_Teknis_Crystal_B1_MCP.docx   arsitektur, struktur kode, dan tech stack untuk pengembang
```

# Crystal B1 MCP — MCP server untuk Crystal Reports SAP Business One

| | |
|---|---|
| **Versi** | 0.2.0 (2026-11-29) |
| **Platform** | Windows + Claude Desktop (MCP stdio) |
| **Teknologi** | C# .NET Framework 4.8, SAP Crystal Reports for Visual Studio (engine API + RAS in-process) |
| **Datasource** | Koneksi apa pun yang dibuat di Database Expert (disimpan di template `.rpt`), atau ODBC DSN |

Dengan MCP ini Claude bisa **membuat**, **mengubah**, **menginspeksi**, dan **meng-export** file `.rpt` langsung di komputer Windows Anda.

---

## 1. Tujuan
Claude bisa menyusun Crystal Report (layout, group, formula, parameter, datasource) dari spesifikasi JSON. Hasilnya bisa langsung dicek lewat export PDF/teks, tanpa membuka Crystal Designer setiap kali ada perubahan.

## 2. Arsitektur / logika

```
Claude Desktop ──stdio JSON-RPC──► CrystalB1Mcp.exe (.NET 4.8, STA)
                                     ├─ Core      : protokol MCP, path guard, penerjemah spec → operasi
                                     ├─ Odbc      : daftar DSN (registry), tabel & kolom (System.Data.Odbc)
                                     └─ Crystal   : engine API  → inspect, export (PDF/teks/xlsx…)
                                                    RAS in-proc → create/modify (tabel, formula, group, objek…)
```

- **Create** = buka template `.rpt` (blank, layout perusahaan, atau **template berisi database**) → jalankan daftar operasi → simpan.
- **Layout otomatis** = spec `layout` (kolom, group, total) diterjemahkan server menjadi objek dengan posisi twips, formula total per group/grand total, dan footer halaman. Spec tingkat rendah (posisi manual) tetap bisa dipakai.
- **Modify** = buka `.rpt` yang sudah ada → jalankan daftar operasi → simpan. Bila file ditimpa, file `.bak` dibuat otomatis lebih dulu.
- Setiap operasi dicatat (`ok`, `error`, `warnings`). Kalau ada satu yang gagal, **file tidak disimpan** (kecuali `continueOnError=true`).
- Pemanggilan RAS ditulis *late-bound*, jadi perbedaan nama API antar service pack muncul sebagai pesan error per operasi, bukan crash.
- Path dibatasi: server hanya membaca/menulis di `CRMCP_HOME`, folder template, folder output, dan folder di `CRMCP_ALLOWED_DIRS`.

### Tool yang tersedia

| Tool | Fungsi |
|---|---|
| `server_info` | Konfigurasi, versi runtime Crystal, bitness proses |
| `get_spec_reference` | Referensi format spec & operasi (dibaca Claude) |
| `list_odbc_dsn` | Daftar DSN User/System |
| `describe_dsn` | Daftar tabel, atau kolom + sampel data |
| `list_reports` | Daftar `.rpt` di folder template/output |
| `create_report` | Buat `.rpt` baru dari spec JSON |
| `modify_report` | Ubah `.rpt` dengan daftar operasi |
| `inspect_report` | Baca struktur `.rpt` (tabel, formula, group, section, objek) |
| `export_report` | Jalankan report → PDF/teks/xlsx, plus preview teks |

## 3. Langkah instalasi

### 3.1 Tentukan bitness (paling penting)
Proses MCP, driver ODBC, dan DSN **harus sama bitnya**.

| Crystal Designer yang dipakai | Build MCP | ODBC Administrator |
|---|---|---|
| CR 2016 (32-bit) | `.\build.ps1 -Platform x86` | `C:\Windows\SysWOW64\odbcad32.exe` |
| CR 2020 / 2025 (64-bit) | `.\build.ps1` (x64) | `C:\Windows\System32\odbcad32.exe` |

Dengan begitu satu DSN (`DUMMY_HPP_CSV`) bisa dipakai bersama oleh MCP dan Crystal Designer.

### 3.2 Install prasyarat
1. **SAP Crystal Reports, developer version for Microsoft Visual Studio** (SP terbaru 13.0.x). Download dari situs SAP. Pastikan runtime yang sesuai bitness (32/64-bit) ikut ter-install.
2. **.NET SDK 8** (untuk `dotnet build`), atau Visual Studio 2022 dengan workload .NET desktop.
3. **Microsoft Access Database Engine** dengan bitness yang sama, untuk *Microsoft Access Text Driver (*.txt, *.csv)*.

### 3.3 Siapkan DSN & data
- Folder `C:\Mockup_HPP\` berisi `HPP_Waterfall_Dummy.csv`, `HPP_Waterfall_Recon_Dummy.csv`, dan `schema.ini`.
- Buat **User DSN** `DUMMY_HPP_CSV` di ODBC Administrator dengan bitness yang sesuai. Driver: Microsoft Access Text Driver. Directory: `C:\Mockup_HPP\`.

### 3.4 Buat template blank (sekali saja)
1. Buka Crystal Designer, klik **File → New → Blank Report**. Saat Database Expert muncul, klik **Cancel**.
2. Atur **File → Page Setup** ke A4 Landscape, margin 1 cm.
3. Simpan sebagai `%USERPROFILE%\Documents\CrystalMcp\templates\Blank_A4_Landscape.rpt`.

Template layout perusahaan (misalnya ada logo dan header) juga bisa dipakai. Simpan di folder yang sama, lalu tulis namanya di `spec.template`.

### 3.4b Template berisi database (alur yang disarankan)
1. Di Crystal Designer: **File → New → Blank Report**, lalu di **Database Expert** pilih koneksi (SQL Server, HANA, ODBC, atau Command SQL B1), tambahkan tabel, dan atur link.
2. Atur Page Setup bila perlu, lalu simpan **tanpa layout** ke folder template, misalnya `templates\HPP_Data.rpt`.
3. Minta Claude, misalnya: *"buat report HPP waterfall dari template HPP_Data.rpt, group per DeliveryNo dan ItemCode, total AmountLC"*.
   Claude akan memanggil `inspect_report` untuk membaca field, lalu `create_report` dengan `layout` (contoh: `examples\create_hpp_layout.json`).

Koneksi tersimpan di template, jadi MCP tidak perlu DSN. `examples\create_hpp_data_template.json` membuat template seperti ini dari DSN dummy untuk smoke test.

### 3.5 Build & install
```powershell
cd <folder CrystalB1Mcp>
.\build.ps1 -Test              # tambahkan -Platform x86 bila perlu
```
Hasil build disalin ke `C:\Tools\CrystalB1Mcp\`. Di akhir, `--info` akan menampilkan versi runtime Crystal.

### 3.6 Smoke test tanpa Claude
```powershell
.\smoke-test.ps1
```
Skrip ini menjalankan seluruh alur: info → DSN → create → inspect → modify → export PDF, lalu alur template: buat `HPP_Data.rpt` → create dengan `layout` → export PDF. Hasilnya tersimpan di `smoke-test-result.txt`. **Kalau ada langkah yang gagal, kirimkan file ini ke Claude untuk diperbaiki.**

### 3.7 Daftarkan ke Claude Desktop
Edit `%APPDATA%\Claude\claude_desktop_config.json`. Contohnya ada di `claude_desktop_config.example.json`:
```json
{
  "mcpServers": {
    "crystal-b1": {
      "command": "C:\\Tools\\CrystalB1Mcp\\CrystalB1Mcp.exe",
      "env": { "CRMCP_DEFAULT_DSN": "DUMMY_HPP_CSV", "CRMCP_ALLOWED_DIRS": "C:\\Mockup_HPP" }
    }
  }
}
```
Setelah itu restart Claude Desktop. Tool `crystal-b1` akan muncul di menu tools.

### Variabel environment
| Variabel | Default | Keterangan |
|---|---|---|
| `CRMCP_HOME` | `%USERPROFILE%\Documents\CrystalMcp` | Folder kerja |
| `CRMCP_TEMPLATE_DIR` | `{HOME}\templates` | Template `.rpt` |
| `CRMCP_OUTPUT_DIR` | `{HOME}\output` | Hasil `.rpt`, `.pdf`, `.bak` |
| `CRMCP_ALLOWED_DIRS` | – | Folder tambahan yang boleh diakses (pisahkan dengan `;`) |
| `CRMCP_DEFAULT_TEMPLATE` | `Blank_A4_Landscape.rpt` | Template default |
| `CRMCP_DEFAULT_DSN` | – | DSN default kalau spec tidak menyebutkan |

## 4. Verifikasi
1. `CrystalB1Mcp.exe --info` menampilkan `crystalEngineVersion` 13.0.x dan `processBitness` yang sesuai.
2. `smoke-test.ps1`: semua langkah OK, dan file berikut ada di `Documents\CrystalMcp\output\`:
   - `HPP_Waterfall_Mockup.rpt`
   - `HPP_Waterfall_Mockup_v2.rpt`
   - `HPP_Waterfall_Mockup_v2.pdf`
3. Buka `HPP_Waterfall_Mockup.rpt` di Crystal Designer, lalu cek:
   - Group 1 DeliveryNo dan Group 2 ItemCode,
   - detail urut StageOrder,
   - di footer item, nilai **Selisih rekonsiliasi = 0**.
4. Di Claude Desktop, minta misalnya *"inspect report HPP_Waterfall_Mockup.rpt"*. Claude harus memanggil `inspect_report` dan menampilkan strukturnya.

## 5. Troubleshooting
| Gejala | Penyebab & solusi |
|---|---|
| `Logon failed` / `architecture mismatch` | Bitness DSN/driver berbeda dari MCP. Lihat 3.1 |
| `FileNotFoundException crdb_adoplus` / assembly Crystal | Runtime Crystal for VS belum ter-install dengan bitness yang sama. Cek `App.config` ikut tersalin |
| Operasi RAS gagal: *Tipe RAS 'X' tidak ditemukan* / *Member enum … tidak ditemukan* | Nama API berbeda di versi runtime Anda. Pesan error menyebutkan nama yang tersedia; kirim log ke Claude untuk disesuaikan |
| Field tabel CSV 0 / tipe kolom String | `schema.ini` tidak di folder DSN, atau nama tabel salah. Pakai `describe_dsn` |
| Format angka tidak terpasang (warning) | Pakai formula `ToText({WF.Field}, 4)` |
| Tool tidak muncul di Claude Desktop | Cek path exe di config, lalu lihat log di `%APPDATA%\Claude\logs\mcp-server-crystal-b1.log` |

## 6. Batasan
- Koneksi native (SQL Server / HANA / B1) dibuat lewat Database Expert di template. MCP sendiri hanya bisa membuat koneksi ODBC DSN.
- `export_report` `logon` hanya mengganti server, user, dan password; nama database belum bisa diganti.
- `layout`: satu baris per record di Details; total memakai formula `Sum/Count/Average/Minimum/Maximum`. Group pada formula selalu bernomor setelah group pada field database.
- Belum bisa membuat section tambahan (`Details:2`); section itu harus sudah ada di template.
- Subreport, chart, cross-tab, dan conditional formatting belum didukung. Inspect tetap membaca keberadaannya.
- Format angka/tanggal lewat properti objek bersifat *best-effort*. Formula `ToText()` selalu bisa dipakai sebagai alternatif.

## Struktur folder
```
CrystalB1Mcp/
├─ src/CrystalB1Mcp/        # kode server (Core + LayoutCompiler, Odbc, Crystal, Docs/tools.json, Docs/SPEC_REFERENCE.md)
├─ tests/                   # CoreTests (tanpa runtime Crystal)
├─ examples/                # contoh create/modify/inspect/export report HPP Waterfall
├─ build.ps1  smoke-test.ps1  claude_desktop_config.example.json
```

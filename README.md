# Crystal B1 MCP

Bikin & ubah Crystal Report cukup lewat chat AI Agent.

MCP server (stdio) yang jalan di Windows. Tinggal suruh AI Agent: bikin, ubah, cek, atau export file `.rpt`. Bisa buat SAP Business One maupun database lain.

| Tool | Fungsi |
|---|---|
| `server_info` | Cek config, versi runtime Crystal, dan bitness |
| `get_spec_reference` | Referensi format spec (dibaca AI Agent) |
| `list_odbc_dsn` / `describe_dsn` | Lihat DSN, tabel, kolom, dan sampel data |
| `list_reports` | Daftar `.rpt` di folder templates/output |
| `create_report` | Bikin `.rpt` baru dari template |
| `modify_report` | Ubah `.rpt` yang sudah ada (otomatis backup `.bak`) |
| `inspect_report` | Baca isi `.rpt`: field, formula, group, section, objek |
| `export_report` | Export ke PDF/xlsx/csv/teks + preview teks buat dicek |

---

## 1. Requirement

- AI Agent yang dukung MCP (Claude Code, Cursor, Codex, dll).
- Crystal Reports runtime for Visual Studio 13.0.x.
- Crystal Reports Designer.
- Driver database project (SQL Server, HANA, dll).
- .NET SDK 8+ (cuma kalau build dari source).

> **Note:** runtime, driver, dan build harus sama bit-nya. CR 2016 → 32-bit, CR 2020/2025 → 64-bit.

## 2. Installation

### Build dari source

```powershell
git clone https://github.com/muhammamdsurya/MCP-CrystalReport.git
cd MCP-CrystalReport

# Ambil DLL Crystal dari GAC buat referensi build
New-Item C:\Tools\CrystalRefs -ItemType Directory -Force | Out-Null
Get-ChildItem C:\Windows\Microsoft.NET\assembly\GAC_MSIL\CrystalDecisions.*, C:\Windows\Microsoft.NET\assembly\GAC_32\CrystalDecisions.* `
  -Recurse -Filter *.dll -ErrorAction SilentlyContinue | Copy-Item -Destination C:\Tools\CrystalRefs -Force

.\build.ps1 -Platform x86 -CrystalDir C:\Tools\CrystalRefs   # CR 2016 (32-bit)
# .\build.ps1 -CrystalDir C:\Tools\CrystalRefs              # CR 2020/2025 (64-bit)
```

Hasil build otomatis ke `C:\Tools\CrystalB1Mcp`, lalu `--info` jalan buat ngecek runtime.

### Setup

1. Copy folder build ke `C:\Tools\CrystalB1Mcp` (boleh di tempat lain, asal sama dengan config).
2. Bikin `C:\CrystalMcp\templates` dan `C:\CrystalMcp\output`, taruh template di folder templates.
3. Daftarkan di AI Agent. Ganti nama template sesuai punya kamu:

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

4. Restart aplikasi AI Agent.
5. Tes chat: `Cek server crystal-b1`. Muncul versi 13.0.x? Berarti siap.

**Lokasi config:**

| Aplikasi | Config-nya di mana |
|---|---|
| Claude Desktop | Settings → Developer → Edit Config. Tutup juga dari tray sebelum buka lagi. |
| Claude Code | Pakai perintah di bawah, atau file `.mcp.json` di folder project. |
| Cursor | `.cursor\mcp.json` (per project) atau `%USERPROFILE%\.cursor\mcp.json` (semua project). |
| VS Code (GitHub Copilot) | `.vscode\mcp.json` di folder project. Ganti `"mcpServers"` jadi `"servers"`. |
| Aplikasi MCP lain | Daftarkan sebagai server stdio: path exe + env di atas. |

Claude Code:

```powershell
claude mcp add --scope user --env CRMCP_HOME=C:\CrystalMcp --env CRMCP_DEFAULT_TEMPLATE=Template_Logo.rpt crystal-b1 -- C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe
```

**Env (opsional):**

| Variabel | Default | Fungsi |
|---|---|---|
| `CRMCP_HOME` | `%USERPROFILE%\Documents\CrystalMcp` | Folder kerja (disarankan `C:\CrystalMcp`) |
| `CRMCP_TEMPLATE_DIR` | `{HOME}\templates` | Folder template |
| `CRMCP_OUTPUT_DIR` | `{HOME}\output` | Folder hasil `.rpt`, `.pdf`, `.bak` |
| `CRMCP_DEFAULT_TEMPLATE` | `Blank_A4_Landscape.rpt` | Template kalau tidak disebut |
| `CRMCP_DEFAULT_DSN` | – | DSN ODBC default |
| `CRMCP_ALLOWED_DIRS` | – | Folder tambahan yang boleh diakses (pisah `;`) |

## 3. Template

File `.rpt` dasar report. Simpan di `C:\CrystalMcp\templates`.

- **Template kop** (mis. `Template_Logo.rpt`): logo, judul, kertas, margin. Isi report ditaruh di bawahnya.
- **Template data** (mis. `Penjualan_Data.rpt`): buka template kop, set koneksi, tabel, dan link di Database Expert, lalu Save As. Jangan taruh field di halaman.
- Nama file tanpa spasi.

## 4. Vibe the Report

| Mau apa | Ketik ini |
|---|---|
| Cek kesiapan | Cek server crystal-b1. Template apa aja yang ada? |
| Lihat isi data | Field apa aja di template [nama template]? |
| Buat report | Buat report dari [nama template]. Group per [field], urut [field]. Kolom: [field + format]. Total [field] per group. Simpan jadi [nama file].rpt. |
| Ubah report | Di [nama file].rpt, [ganti judul kolom / lebarin kolom / tambah parameter / tambah filter]. |
| Cek hasil | Export [nama file].rpt ke PDF, terus cek. |

**Contoh:** Buat report dari Penjualan_Data.rpt. Group per CardName, urut DocDate. Kolom DocNum, DocDate, ItemCode, Quantity (2 desimal), LineTotal (2 desimal, total per customer). Simpan jadi Laporan_Penjualan.rpt.

**Ingat:**

- Habis bikin/ubah report, selalu minta export PDF buat dicek.
- Semua hasil ada di `C:\CrystalMcp\output`.
- File lama yang ditimpa otomatis di-backup (`.bak`).

## 5. Troubleshoot

| Masalah | Solusi |
|---|---|
| crystal-b1 nggak muncul | Cek path exe & config, lalu restart aplikasi AI. |
| Muncul "Logon failed" | DSN/driver beda bit. Samain 32/64-bit dengan build. |
| Muncul "Template tidak ditemukan" | Cek file-nya ada di `C:\CrystalMcp\templates` dan namanya bener. |
| Muncul "Path di luar folder yang diizinkan" | Pindahin file ke `C:\CrystalMcp`, atau tambah foldernya di `CRMCP_ALLOWED_DIRS`. |
| Muncul "file TIDAK disimpan" | Ada langkah yang gagal. Suruh AI baca error-nya lalu benerin. |
| Tulisan kepotong di PDF | Minta AI pendekin judul kolom atau lebarin kolom. |
| Error `crdb_adoplus` / assembly Crystal | Runtime Crystal belum ke-install dengan bit yang sama. |
| Masih error | Kirim pesan error lengkap ke tim pengelola. |

## 6. Security

- Jangan tulis password database di chat. Pakai DSN yang simpan kredensial, atau Windows Authentication.
- **Pakai data dummy pas nyusun layout.**
- Server cuma bisa baca/tulis di `CRMCP_HOME`, folder templates/output, dan `CRMCP_ALLOWED_DIRS`.

---

## Tes tanpa AI Agent

```powershell
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --info                       # cek config & runtime
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --call <tool> <args.json>    # jalanin 1 tool
.\smoke-test.ps1                                                     # uji semua tool pakai examples\
```

`examples\` berisi contoh spec + data dummy CSV (`examples\data`). Buat smoke test, bikin DSN ODBC ke folder data itu dengan bit yang sama dengan build.

## Batasan

- Koneksi SQL Server/HANA/B1 dibikin lewat Database Expert di template. MCP sendiri cuma bisa bikin koneksi ODBC DSN.
- Belum bisa bikin section baru, subreport, chart, cross-tab, dan conditional formatting.
- Format angka/tanggal best-effort. Kalau meleset, pakai formula `ToText()`.

## Struktur repo

```
src/CrystalB1Mcp/   kode server (Core, Odbc, Crystal) + Docs/tools.json, Docs/SPEC_REFERENCE.md
tests/              CoreTests (tanpa runtime Crystal)
examples/           contoh spec + data dummy
build.ps1           build & install
mcp.example.json    contoh config AI Agent
smoke-test.ps1      uji semua tool
Panduan_Crystal_B1_MCP.docx   panduan singkat user
```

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

- Windows 10/11.
- AI Agent yang dukung MCP (Claude Code, Cursor, Codex, dll).
- Crystal Reports Designer.
- Crystal Reports runtime for Visual Studio 13.0.x.
- .NET SDK 8 atau lebih baru, plus Git.
- Driver database project (SQL Server, HANA, dll).

> **Note:** runtime, driver, dan build harus sama bit-nya. CR 2016 → 32-bit, CR 2020/2025 → 64-bit.

## 2. Dari clone sampai jalan

### Langkah 1 — Cek versi Crystal Designer

```powershell
Get-ChildItem "C:\Program Files (x86)\SAP BusinessObjects","C:\Program Files\SAP BusinessObjects" -Recurse -Filter crw32.exe -ErrorAction SilentlyContinue |
  Select FullName, @{n='Versi';e={$_.VersionInfo.ProductVersion}}
```

- Path `win32_x86` atau versi `14.2.x` (CR 2016) → pakai **32-bit**.
- Path `win64_x64` atau versi `14.3.x` ke atas (CR 2020/2025) → pakai **64-bit**.

### Langkah 2 — Install runtime Crystal

Download dari SAP Software Downloads (bagian *SAP Crystal Reports for Visual Studio*), cukup MSI runtime-nya:

| Bit | File |
|---|---|
| 32-bit | `CRRuntime_32bit_13_0_39.msi` (SP 39, SP terakhir yang ada 32-bit) |
| 64-bit | `CRRuntime_64bit_13_0_xx.msi` (SP terbaru) |

Cek sudah ke-install:

```powershell
Get-ChildItem C:\Windows\Microsoft.NET\assembly\GAC_MSIL -Directory -Filter CrystalDecisions.* | Select Name
```

### Langkah 3 — Clone & build

```powershell
git clone https://github.com/muhammamdsurya/MCP-CrystalReport.git
cd MCP-CrystalReport
Set-ExecutionPolicy -Scope Process Bypass

# Ambil DLL Crystal dari GAC buat referensi build
New-Item C:\Tools\CrystalRefs -ItemType Directory -Force | Out-Null
Get-ChildItem C:\Windows\Microsoft.NET\assembly\GAC_MSIL\CrystalDecisions.*, C:\Windows\Microsoft.NET\assembly\GAC_32\CrystalDecisions.* `
  -Recurse -Filter *.dll -ErrorAction SilentlyContinue | Copy-Item -Destination C:\Tools\CrystalRefs -Force

.\build.ps1 -Test -Platform x86 -CrystalDir C:\Tools\CrystalRefs   # 32-bit
# .\build.ps1 -Test -CrystalDir C:\Tools\CrystalRefs              # 64-bit
```

Hasilnya:
- `Hasil: 29 pass, 0 fail` (tes tanpa runtime Crystal).
- Exe ke-copy ke `C:\Tools\CrystalB1Mcp`.
- Folder `C:\CrystalMcp\templates` dan `C:\CrystalMcp\output` dibuat.
- `--info` muncul dengan `crystalEngineVersion: 13.0.x` dan `processBitness` sesuai pilihan.

### Langkah 4 — Bikin template

Simpan semua template di `C:\CrystalMcp\templates`, nama file tanpa spasi.

**Template kop — `Template_Logo.rpt`** (default server):
1. Crystal Designer → **File → New → Blank Report** → **Cancel** di Database Expert.
2. **File → Page Setup**: kertas, orientasi, margin.
3. Taruh logo/judul perusahaan di **Page Header** (**Insert → Picture**).
4. Klik kanan Page Header → **Insert Section Below**. Page Header b dibiarkan kosong, buat isi report.
5. Save sebagai `C:\CrystalMcp\templates\Template_Logo.rpt`.

**Template data — mis. `Penjualan_Data.rpt`** (disarankan buat data asli):
1. Buka `Template_Logo.rpt` → **Database Expert** → pilih koneksi (SQL Server, HANA, ODBC, atau Command), tabel, dan link.
2. Jangan taruh field di halaman. **Save As** `Penjualan_Data.rpt`.

### Langkah 5 — Daftarkan di AI Agent

Isi config (sama dengan `mcp.example.json`). Ganti nama template sesuai punya kamu:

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

### Langkah 6 — Tes

1. Restart aplikasi AI Agent.
2. Chat: `Cek server crystal-b1. Template apa aja yang ada?`
3. Muncul versi 13.0.x dan daftar template? Berarti siap. Lanjut ke [Vibe the Report](#3-vibe-the-report).

### (Opsional) Coba pakai data contoh

Buat nyobain semua tool tanpa database asli. Pakai data dummy di `examples\data`.

1. Bikin DSN ke folder data contoh (sesuaikan path repo):

   ```powershell
   # 32-bit
   Add-OdbcDsn -Name DUMMY_HPP_CSV -DriverName "Microsoft Text Driver (*.txt; *.csv)" -DsnType User -Platform 32-bit `
     -SetPropertyValue @("DefaultDir=$PWD\examples\data")
   # 64-bit
   # Add-OdbcDsn -Name DUMMY_HPP_CSV -DriverName "Microsoft Access Text Driver (*.txt, *.csv)" -DsnType User -Platform 64-bit `
   #   -SetPropertyValue @("DefaultDir=$PWD\examples\data")
   ```

   Kalau ditolak, bikin manual lewat ODBC Administrator (`C:\Windows\SysWOW64\odbcad32.exe` buat 32-bit, `C:\Windows\System32\odbcad32.exe` buat 64-bit).
2. Pastikan `Template_Logo.rpt` (Page Header a + b) sudah ada.
3. Jalankan:

   ```powershell
   .\smoke-test.ps1
   ```

Semua langkah harus **OK**. Hasilnya ada di `C:\CrystalMcp\output` (`HPP_Waterfall_Mockup*.rpt/.pdf`, `HPP_Waterfall_Layout.pdf`). Kalau ada yang gagal, cek `smoke-test-result.txt`.

## 3. Vibe the Report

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

## 4. Troubleshoot

| Masalah | Solusi |
|---|---|
| `build.ps1` tidak bisa dijalankan | `Set-ExecutionPolicy -Scope Process Bypass` dulu. |
| Build error: assembly `CrystalDecisions.*` tidak ketemu | Runtime belum ke-install, atau `-CrystalDir` salah. Ulangi Langkah 2–3. |
| crystal-b1 nggak muncul | Cek path exe & config, lalu restart aplikasi AI. |
| Muncul "Logon failed" | DSN/driver beda bit. Samain 32/64-bit dengan build. |
| Muncul "Template tidak ditemukan" | Cek file-nya ada di `C:\CrystalMcp\templates` dan namanya bener. |
| Muncul "Section PageHeader:2 tidak ada" | Template belum dipecah. Insert Section Below di Page Header. |
| Muncul "Path di luar folder yang diizinkan" | Pindahin file ke `C:\CrystalMcp`, atau tambah foldernya di `CRMCP_ALLOWED_DIRS`. |
| Muncul "file TIDAK disimpan" | Ada langkah yang gagal. Suruh AI baca error-nya lalu benerin. |
| Tulisan kepotong di PDF | Minta AI pendekin judul kolom atau lebarin kolom. |
| Error `crdb_adoplus` / assembly Crystal waktu jalan | Runtime Crystal belum ke-install dengan bit yang sama. |
| Masih error | Kirim pesan error lengkap ke tim pengelola. |

## 5. Security

- Jangan tulis password database di chat. Pakai DSN yang simpan kredensial, atau Windows Authentication.
- **Pakai data dummy pas nyusun layout.**
- Server cuma bisa baca/tulis di `CRMCP_HOME`, folder templates/output, dan `CRMCP_ALLOWED_DIRS`.

---

## Referensi

### Env (opsional)

| Variabel | Default | Fungsi |
|---|---|---|
| `CRMCP_HOME` | `C:\CrystalMcp` | Folder kerja |
| `CRMCP_TEMPLATE_DIR` | `{HOME}\templates` | Folder template |
| `CRMCP_OUTPUT_DIR` | `{HOME}\output` | Folder hasil `.rpt`, `.pdf`, `.bak` |
| `CRMCP_DEFAULT_TEMPLATE` | `Template_Logo.rpt` | Template kalau tidak disebut |
| `CRMCP_DEFAULT_DSN` | – | DSN ODBC default |
| `CRMCP_ALLOWED_DIRS` | – | Folder tambahan yang boleh diakses (pisah `;`) |

### Tes tanpa AI Agent

```powershell
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --info                       # cek config & runtime
C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe --call <tool> <args.json>    # jalanin 1 tool
```

### Update

```powershell
git pull
.\build.ps1 -Platform x86 -CrystalDir C:\Tools\CrystalRefs   # sesuaikan bit
```

Tutup dulu aplikasi AI Agent sebelum build ulang, biar exe-nya tidak kekunci.

### Batasan

- Koneksi SQL Server/HANA/B1 dibikin lewat Database Expert di template. MCP sendiri cuma bisa bikin koneksi ODBC DSN.
- Belum bisa bikin section baru, subreport, chart, cross-tab, dan conditional formatting.
- Format angka/tanggal best-effort. Kalau meleset, pakai formula `ToText()`.

### Struktur repo

```
src/CrystalB1Mcp/   kode server (Core, Odbc, Crystal) + Docs/tools.json, Docs/SPEC_REFERENCE.md
tests/              CoreTests (tanpa runtime Crystal)
examples/           contoh spec + data dummy (examples/data)
build.ps1           build & install
smoke-test.ps1      uji semua tool
mcp.example.json    contoh config AI Agent
Panduan_Crystal_B1_MCP.docx   panduan singkat user
```

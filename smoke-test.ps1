<#
  smoke-test.ps1 - Uji semua tool langsung (tanpa AI Agent) pakai contoh di folder examples.
  Hasil tiap langkah disimpan ke smoke-test-result.txt -> kirim file ini kalau ada error.
  Report contoh ditulis ke folder uji %TEMP%\crmcp_smoke\home, bukan ke folder kerja Anda.
  Prasyarat (lihat README, bagian "Coba pakai data contoh"):
    - build.ps1 sudah dijalankan
    - DSN ODBC DUMMY_HPP_CSV -> folder examples\data (bit sama dengan build)
  Template netral examples\templates\Template_Contoh.rpt (tanpa logo) disalin ke folder uji.
#>
param([string]$Exe = 'C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe', [string]$Dsn = 'DUMMY_HPP_CSV')
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = "$root\smoke-test-result.txt"
"Smoke test $(Get-Date -Format s)" | Out-File $log -Encoding utf8

$tmp = Join-Path $env:TEMP 'crmcp_smoke'
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

# Folder kerja terpisah, dikosongkan tiap run, agar folder kerja Anda tetap bersih.
$workHome = if ($env:CRMCP_HOME) { $env:CRMCP_HOME } else { 'C:\CrystalMcp' }
$testHome = "$tmp\home"
Remove-Item $testHome -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "$testHome\templates", "$testHome\output" | Out-Null
Copy-Item "$root\examples\templates\Template_Contoh.rpt" "$testHome\templates\"
$saved = @{}
foreach ($k in 'CRMCP_HOME', 'CRMCP_TEMPLATE_DIR', 'CRMCP_OUTPUT_DIR') { $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process') }
$env:CRMCP_HOME = $testHome; $env:CRMCP_TEMPLATE_DIR = $null; $env:CRMCP_OUTPUT_DIR = $null
'{"dsn":"' + $Dsn + '"}' | Out-File "$tmp\dsn.json" -Encoding ascii
'{"dsn":"' + $Dsn + '","table":"HPP_Waterfall_Dummy.csv","sampleRows":3}' | Out-File "$tmp\table.json" -Encoding ascii

$steps = @(
  @('server_info',    $null),
  @('list_odbc_dsn',  $null),
  @('describe_dsn',   "$tmp\dsn.json"),
  @('describe_dsn',   "$tmp\table.json"),
  @('create_report',  "$root\examples\basic_create.json"),
  @('inspect_report', "$root\examples\basic_inspect.json"),
  @('modify_report',  "$root\examples\basic_modify.json"),
  @('export_report',  "$root\examples\basic_export.json"),
  # Alur template berisi database (setara Database Expert) + layout otomatis
  @('create_report',  "$root\examples\layout_data_template.json"),
  @('create_report',  "$root\examples\layout_create.json"),
  @('export_report',  "$root\examples\layout_export.json"),
  # Fitur lanjutan: section baru, format tanggal/angka, conditional formatting, subreport, chart
  @('create_report',  "$root\examples\advanced_subreport_source.json"),
  @('create_report',  "$root\examples\advanced_create.json"),
  @('modify_report',  "$root\examples\advanced_modify.json"),
  @('export_report',  "$root\examples\advanced_export.json")
)
try {
  foreach ($s in $steps) {
    Write-Host "== $($s[0]) ==" -ForegroundColor Cyan
    "`n===== $($s[0]) $($s[1]) =====" | Out-File $log -Append -Encoding utf8
    if ($s[1]) { $out = & $Exe --call $s[0] $s[1] 2>&1 } else { $out = & $Exe --call $s[0] 2>&1 }
    $code = $LASTEXITCODE
    $out | Out-File $log -Append -Encoding utf8
    if ($code -eq 0) { Write-Host "  OK" -ForegroundColor Green } else { Write-Host "  GAGAL (lihat $log)" -ForegroundColor Red }
  }
}
finally {
  foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') }
}
Write-Host "`nSelesai. Log lengkap: $log"
Write-Host "Report contoh: $testHome\output (folder kerja $workHome tidak diubah)"

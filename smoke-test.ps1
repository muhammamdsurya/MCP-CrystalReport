<#
  smoke-test.ps1 - Uji semua tool langsung (tanpa AI Agent) pakai contoh di folder examples.
  Hasil tiap langkah disimpan ke smoke-test-result.txt -> kirim file ini kalau ada error.
  Prasyarat (lihat README, bagian "Coba pakai data contoh"):
    - build.ps1 sudah dijalankan
    - DSN ODBC DUMMY_HPP_CSV -> folder examples\data (bit sama dengan build)
    - template Template_Logo.rpt (Page Header a + b) di folder templates
#>
param([string]$Exe = 'C:\Tools\CrystalB1Mcp\CrystalB1Mcp.exe', [string]$Dsn = 'DUMMY_HPP_CSV')
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = "$root\smoke-test-result.txt"
"Smoke test $(Get-Date -Format s)" | Out-File $log -Encoding utf8

$tmp = Join-Path $env:TEMP 'crmcp_smoke'
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
'{"dsn":"' + $Dsn + '"}' | Out-File "$tmp\dsn.json" -Encoding ascii
'{"dsn":"' + $Dsn + '","table":"HPP_Waterfall_Dummy.csv","sampleRows":3}' | Out-File "$tmp\table.json" -Encoding ascii

$steps = @(
  @('server_info',    $null),
  @('list_odbc_dsn',  $null),
  @('describe_dsn',   "$tmp\dsn.json"),
  @('describe_dsn',   "$tmp\table.json"),
  @('create_report',  "$root\examples\create_hpp_waterfall.json"),
  @('inspect_report', "$root\examples\inspect_hpp_waterfall.json"),
  @('modify_report',  "$root\examples\modify_hpp_waterfall.json"),
  @('export_report',  "$root\examples\export_hpp_waterfall.json"),
  # Alur template berisi database (setara Database Expert) + layout otomatis
  @('create_report',  "$root\examples\create_hpp_data_template.json"),
  @('create_report',  "$root\examples\create_hpp_layout.json"),
  @('export_report',  "$root\examples\export_hpp_layout.json"),
  # Fitur lanjutan: section baru, format tanggal/angka, conditional formatting, subreport, chart
  @('create_report',  "$root\examples\create_hpp_rekon_sub.json"),
  @('create_report',  "$root\examples\create_hpp_features.json"),
  @('modify_report',  "$root\examples\modify_hpp_features.json"),
  @('export_report',  "$root\examples\export_hpp_features.json")
)
foreach ($s in $steps) {
  Write-Host "== $($s[0]) ==" -ForegroundColor Cyan
  "`n===== $($s[0]) $($s[1]) =====" | Out-File $log -Append -Encoding utf8
  if ($s[1]) { $out = & $Exe --call $s[0] $s[1] 2>&1 } else { $out = & $Exe --call $s[0] 2>&1 }
  $code = $LASTEXITCODE
  $out | Out-File $log -Append -Encoding utf8
  if ($code -eq 0) { Write-Host "  OK" -ForegroundColor Green } else { Write-Host "  GAGAL (lihat $log)" -ForegroundColor Red }
}
Write-Host "`nSelesai. Log lengkap: $log"

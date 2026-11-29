<#
  build.ps1 - Build & install CrystalB1Mcp (Windows PowerShell 5+)
  Contoh:
    .\build.ps1                       # build x64, install ke C:\Tools\CrystalB1Mcp
    .\build.ps1 -Platform x86         # bila Crystal Designer / DSN Anda 32-bit
    .\build.ps1 -Test                 # jalankan uji lapisan non-Crystal dulu
    .\build.ps1 -CrystalDir "D:\...\dotnet"   # bila assembly Crystal di lokasi lain
  Dibuat: 2026-11-29
#>
param(
  [ValidateSet('x64','x86')] [string]$Platform = 'x64',
  [string]$CrystalDir = '',
  [string]$InstallDir = 'C:\Tools\CrystalB1Mcp',
  [switch]$Test
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

if ($Test) {
  Write-Host "== Uji lapisan non-Crystal ==" -ForegroundColor Cyan
  Push-Location "$root\tests"
  dotnet run -c Release -- "$root\examples"
  if ($LASTEXITCODE -ne 0) { Pop-Location; throw "CoreTests gagal" }
  Pop-Location
}

Write-Host "== Build CrystalB1Mcp ($Platform) ==" -ForegroundColor Cyan
$props = @("-c", "Release", "-p:PlatformTarget=$Platform")
if ($CrystalDir) { $props += "-p:CrystalDotnetDir=$CrystalDir" }
dotnet build "$root\src\CrystalB1Mcp\CrystalB1Mcp.csproj" @props
if ($LASTEXITCODE -ne 0) { throw "Build gagal" }

$bin = Get-ChildItem "$root\src\CrystalB1Mcp\bin" -Recurse -Filter CrystalB1Mcp.exe | Sort-Object LastWriteTime -Descending | Select-Object -First 1
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item "$($bin.DirectoryName)\*" $InstallDir -Recurse -Force
Write-Host "Terpasang di $InstallDir" -ForegroundColor Green

$home2 = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'CrystalMcp'
New-Item -ItemType Directory -Force -Path "$home2\templates", "$home2\output" | Out-Null
Write-Host "Folder kerja: $home2 (templates, output)"
& "$InstallDir\CrystalB1Mcp.exe" --info

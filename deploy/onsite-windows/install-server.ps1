<#
.SYNOPSIS
  Installs Osampim on a Windows PC at the hotel (on-site server). Every phone, tablet and till on the hotel
  network then opens http://<this-pc-ip>:5000.

.DESCRIPTION
  Run as Administrator from the unzipped "Osampim-Server" package (built by CI, artifact osampim-server-windows):
      powershell -ExecutionPolicy Bypass -File .\install-server.ps1 -PostgresPassword "<postgres superuser password>"
  Needs PostgreSQL 16 installed first (https://www.postgresql.org/download/windows/, keep the default port 5432).
  The script: copies the server to C:\Osampim\Server, creates the database and its own login, writes the settings
  (new random keys), installs the Windows service "OsampimPos" that starts with the PC, opens port 5000 on the
  firewall and turns on nightly backups. Re-running it upgrades the server and keeps the settings and data.
#>
param(
    [string]$InstallDir = "C:\Osampim\Server",
    [string]$PostgresPassword = "",
    [string]$PostgresUser = "postgres",
    [int]$Port = 5000,
    [string]$CompanyName = "Osampim Hotel",
    [string]$BackupDir = "C:\Osampim\Backups"
)
$ErrorActionPreference = "Stop"
$ServiceName = "OsampimPos"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = Join-Path $here "server"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run PowerShell as Administrator."
}
if (-not (Test-Path (Join-Path $source "Osampim.Api.exe"))) { throw "Server files not found in $source. Run this from the unzipped Osampim-Server package." }

# ---- PostgreSQL 16 ----
$pgBin = Get-ChildItem "C:\Program Files\PostgreSQL" -Directory -ErrorAction SilentlyContinue | Sort-Object { [int]($_.Name -replace '\D','') } -Descending |
    ForEach-Object { Join-Path $_.FullName "bin" } | Where-Object { Test-Path (Join-Path $_ "psql.exe") } | Select-Object -First 1
if (-not $pgBin) { throw "PostgreSQL is not installed. Install PostgreSQL 16 from https://www.postgresql.org/download/windows/ and run this again." }
$psql = Join-Path $pgBin "psql.exe"; $pgDump = Join-Path $pgBin "pg_dump.exe"
Write-Host "PostgreSQL found: $pgBin"

$settingsFile = Join-Path $InstallDir "appsettings.Production.json"
$existing = if (Test-Path $settingsFile) { Get-Content $settingsFile -Raw | ConvertFrom-Json } else { $null }
function New-Secret([int]$n) { -join ((48..57 + 65..90 + 97..122) | Get-Random -Count $n | ForEach-Object { [char]$_ }) }

if ($existing) {
    Write-Host "Existing installation found: keeping its settings and database."
    $connection = $existing.ConnectionStrings.Default
    $jwtKey = $existing.Jwt.Key
    $adminPassword = $null
} else {
    if (-not $PostgresPassword) { $PostgresPassword = Read-Host "Password of the PostgreSQL '$PostgresUser' user (chosen when PostgreSQL was installed)" }
    $dbPassword = New-Secret 32
    $env:PGPASSWORD = $PostgresPassword
    $roleExists = & $psql -h localhost -U $PostgresUser -d postgres -tAc "SELECT 1 FROM pg_roles WHERE rolname='osampim'"
    if ($LASTEXITCODE -ne 0) { throw "Could not log in to PostgreSQL as '$PostgresUser'. Check the password." }
    if ($roleExists -eq "1") { & $psql -h localhost -U $PostgresUser -d postgres -c "ALTER ROLE osampim WITH LOGIN PASSWORD '$dbPassword'" | Out-Null }
    else { & $psql -h localhost -U $PostgresUser -d postgres -c "CREATE ROLE osampim WITH LOGIN PASSWORD '$dbPassword'" | Out-Null }
    $dbExists = & $psql -h localhost -U $PostgresUser -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname='osampim'"
    if ($dbExists -ne "1") { & $psql -h localhost -U $PostgresUser -d postgres -c "CREATE DATABASE osampim OWNER osampim" | Out-Null }
    Remove-Item Env:PGPASSWORD
    $connection = "Host=localhost;Port=5432;Database=osampim;Username=osampim;Password=$dbPassword"
    $jwtKey = New-Secret 64
    $adminPassword = "Adm-" + (New-Secret 8)
}

# ---- Off-site backups (Sprint 4.5): the passphrase that encrypts them, and where they go (kept from an earlier install) ----
$backupPassphrase = if ($existing -and $existing.Backups -and $existing.Backups.EncryptionPassphrase) { $existing.Backups.EncryptionPassphrase } else { New-Secret 32 }
$newPassphrase = -not ($existing -and $existing.Backups -and $existing.Backups.EncryptionPassphrase)
$offsite = if ($existing -and $existing.Backups -and $existing.Backups.Offsite) { $existing.Backups.Offsite } else { @{ Provider = "None" } }

# ---- Files ----
if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { Write-Host "Stopping the running server..."; Stop-Service $ServiceName -Force; Start-Sleep 2 }
New-Item -ItemType Directory -Force -Path $InstallDir, $BackupDir | Out-Null
Copy-Item -Path (Join-Path $source "*") -Destination $InstallDir -Recurse -Force

$settings = [ordered]@{
    ConnectionStrings = @{ Default = $connection }
    Jwt = @{ Key = $jwtKey }
    Kestrel = @{ Endpoints = @{ Http = @{ Url = "http://0.0.0.0:$Port" } } }
    Backups = [ordered]@{ Enabled = $true; Directory = $BackupDir; PgDumpPath = $pgDump; KeepDays = 30; EncryptionPassphrase = $backupPassphrase; Offsite = $offsite }
    Swagger = @{ Enabled = $false }
    Seed = @{ CompanyName = $CompanyName }
}
if ($adminPassword) { $settings.Seed.AdminPassword = $adminPassword }
if ($existing -and $existing.Seed) { $settings.Seed = $existing.Seed }
$settings | ConvertTo-Json -Depth 6 | Set-Content -Path $settingsFile -Encoding UTF8
# Only Administrators and the service account may read the settings (they hold the database password).
icacls $settingsFile /inheritance:r /grant:r "Administrators:F" "SYSTEM:F" | Out-Null

# ---- Service and firewall ----
$exe = Join-Path $InstallDir "Osampim.Api.exe"
if (-not (Get-Service $ServiceName -ErrorAction SilentlyContinue)) {
    New-Service -Name $ServiceName -BinaryPathName "`"$exe`"" -DisplayName "Osampim POS Server" -StartupType Automatic -Description "Osampim POS / Hotel Management server" | Out-Null
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
}
[Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production", "Machine")
Start-Service $ServiceName
if (-not (Get-NetFirewallRule -DisplayName "Osampim POS Server" -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName "Osampim POS Server" -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow -Profile Private,Domain | Out-Null
}

# ---- Done ----
$ok = $false
foreach ($i in 1..30) { try { Invoke-WebRequest "http://localhost:$Port/health" -UseBasicParsing -TimeoutSec 3 | Out-Null; $ok = $true; break } catch { Start-Sleep 2 } }
$ips = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notmatch '^(127\.|169\.254\.)' -and $_.PrefixOrigin -ne 'WellKnown' }).IPAddress
Write-Host ""
if ($ok) { Write-Host "Osampim is running." -ForegroundColor Green } else { Write-Host "The service started but is not answering yet. Logs: $InstallDir\logs" -ForegroundColor Yellow }
foreach ($ip in $ips) { Write-Host "  Open on any device on this network:  http://${ip}:$Port" }
if ($adminPassword) { Write-Host "  First login:  admin / $adminPassword   (write it down; you will be asked to change it)" -ForegroundColor Cyan }
Write-Host "  Nightly backups: $BackupDir  (copy them to a USB drive or cloud folder with backup.ps1)"
if ($newPassphrase) { Write-Host "  Backup passphrase: $backupPassphrase   (store it OFF this PC, e.g. in the owner's password manager: off-site backups cannot be restored without it)" -ForegroundColor Cyan }
Write-Host "  Off-site copies: set Backups.Offsite in $settingsFile (see DEPLOYMENT.md), then Settings > System > Test."
Write-Host "  Give this PC a fixed IP address in the router so the address does not change."

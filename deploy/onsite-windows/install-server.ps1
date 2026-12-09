<#
.SYNOPSIS
  Installs or upgrades the Osampim server on a Windows PC at the hotel (on-site server). Every phone, tablet and till on the hotel
  network then reaches it at http://<this-pc>:5000, and the desktop app finds it by itself.

.DESCRIPTION
  Normally you do not run this yourself: Osampim-Setup.exe runs it with -SkipCopy -BundledPostgres (its own database, nothing else to
  install). It can still be run by hand from the unzipped "Osampim-Server" package with PostgreSQL installed separately:
      powershell -ExecutionPolicy Bypass -File .\install-server.ps1 -PostgresPassword "<postgres superuser password>"
  It creates the database and its own login, writes the settings (new random keys), installs the Windows service "OsampimPos" that
  starts with the PC, opens the firewall for the hotel network, updates the database and starts the server. There is no default
  password: the first visit to http://localhost:5000 opens the set-up wizard. Re-running it upgrades and keeps the settings and data.
#>
param(
    [string]$InstallDir = "C:\Osampim\Server",
    [string]$PostgresPassword = "",
    [string]$PostgresUser = "postgres",
    [int]$Port = 5000,
    [string]$CompanyName = "Osampim Hotel",
    [string]$BackupDir = "C:\Osampim\Backups",
    # Sprint 5.4: used by Osampim-Setup.exe
    [switch]$SkipCopy,          # the setup program has already put the files in $InstallDir
    [switch]$BundledPostgres,   # use the PostgreSQL that comes with the setup program (C:\Osampim\pgsql), on its own port
    [string]$LogFile = ""
)
$ErrorActionPreference = "Stop"
if ($LogFile) { Start-Transcript -Path $LogFile -Append | Out-Null }
try {
$ServiceName = "OsampimPos"
$DbServiceName = "OsampimDb"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = Join-Path $here "server"
$root = Split-Path -Parent $InstallDir           # C:\Osampim
$bundledHome = Join-Path $root "pgsql"
$bundledData = Join-Path $root "Data\postgres"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run PowerShell as Administrator."
}

# ---- Folder permissions ----
# Folders made under C:\ let every signed-in user change them. The server and its database run as Windows services from here,
# so only Administrators and SYSTEM may change these files; other users may run nothing they could have swapped, and may not
# read the data, logs, backups or downloaded updates at all.
$Admins = "*S-1-5-32-544"; $System = "*S-1-5-18"; $UsersGroup = "*S-1-5-32-545"; $NetSvc = "*S-1-5-20"
function Lock-Tree([string]$path) {
    New-Item -ItemType Directory -Force -Path $path | Out-Null
    icacls $path /inheritance:r /grant:r "${Admins}:(OI)(CI)F" "${System}:(OI)(CI)F" "${UsersGroup}:(OI)(CI)RX" /C /Q | Out-Null
}
function Lock-Private([string]$path) {
    New-Item -ItemType Directory -Force -Path $path | Out-Null
    icacls $path /inheritance:r /grant:r "${Admins}:(OI)(CI)F" "${System}:(OI)(CI)F" /C /Q | Out-Null
}
# Only a folder of our own is locked down as a whole (never, say, C:\Program Files if the server was put directly inside it).
if ((Split-Path $root -Leaf) -eq "Osampim") { Lock-Tree $root } else { Lock-Tree $InstallDir }
Lock-Private (Join-Path $root "Data")
if (Test-Path $bundledData) { icacls (Join-Path $root "Data") /grant "${NetSvc}:(RX)" /C /Q | Out-Null; icacls $bundledData /grant "${NetSvc}:(OI)(CI)F" /C /Q | Out-Null }
Lock-Private $BackupDir
Lock-Private (Join-Path $InstallDir "logs")
Lock-Private (Join-Path $InstallDir "updates")

$exe = Join-Path $InstallDir "Osampim.Api.exe"
if ($SkipCopy) { if (-not (Test-Path $exe)) { throw "Server files not found in $InstallDir." } }
elseif (-not (Test-Path (Join-Path $source "Osampim.Api.exe"))) { throw "Server files not found in $source. Run this from the unzipped Osampim-Server package." }

function New-Secret([int]$n) { -join ((48..57 + 65..90 + 97..122) | Get-Random -Count $n | ForEach-Object { [char]$_ }) }
function Wait-Postgres([string]$bin, [int]$pgPort) {
    foreach ($i in 1..60) { & (Join-Path $bin "pg_isready.exe") -h localhost -p $pgPort -q; if ($LASTEXITCODE -eq 0) { return }; Start-Sleep 1 }
    throw "The database did not start on port $pgPort."
}
function Invoke-Psql([string]$bin, [int]$pgPort, [string]$sql) {
    $out = & (Join-Path $bin "psql.exe") -h localhost -p $pgPort -U $PostgresUser -d postgres -tAc $sql
    if ($LASTEXITCODE -ne 0) { throw "Could not log in to PostgreSQL as '$PostgresUser' on port $pgPort." }
    return $out
}
function New-AppDatabase([string]$bin, [int]$pgPort, [string]$superPassword) {
    $dbPassword = New-Secret 32
    $env:PGPASSWORD = $superPassword
    try {
        $roleExists = Invoke-Psql $bin $pgPort "SELECT 1 FROM pg_roles WHERE rolname='osampim'"
        if ($roleExists -eq "1") { Invoke-Psql $bin $pgPort "ALTER ROLE osampim WITH LOGIN PASSWORD '$dbPassword'" | Out-Null }
        else { Invoke-Psql $bin $pgPort "CREATE ROLE osampim WITH LOGIN PASSWORD '$dbPassword'" | Out-Null }
        $dbExists = Invoke-Psql $bin $pgPort "SELECT 1 FROM pg_database WHERE datname='osampim'"
        if ($dbExists -ne "1") { Invoke-Psql $bin $pgPort "CREATE DATABASE osampim OWNER osampim" | Out-Null }
    } finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
    return "Host=localhost;Port=$pgPort;Database=osampim;Username=osampim;Password=$dbPassword"
}

$settingsFile = Join-Path $InstallDir "appsettings.Production.json"
$existing = if (Test-Path $settingsFile) { Get-Content $settingsFile -Raw | ConvertFrom-Json } else { $null }
$install = if ($existing -and $existing.Install) { $existing.Install } else { $null }
$bundled = [bool]($install -and $install.BundledDatabase)

# An earlier attempt can leave settings that point at a database that was never there (a PostgreSQL that is not on this PC), and every
# later run would then fail the same way. With Osampim's own database in the installer, start afresh instead; the old settings are kept
# beside the new ones. A PostgreSQL that is installed but stopped is started, never replaced.
function Test-Port([int]$p) {
    $c = New-Object System.Net.Sockets.TcpClient
    try { $c.Connect("127.0.0.1", $p); return $true } catch { return $false } finally { $c.Close() }
}
if ($existing -and $BundledPostgres -and -not $bundled) {
    $cs = [string]$existing.ConnectionStrings.Default
    $csPort = if ($cs -match 'Port=(\d+)') { [int]$Matches[1] } else { 5432 }
    if ($cs -match 'Host=(localhost|127\.0\.0\.1)\s*(;|$)' -and -not (Test-Port $csPort)) {
        $pgServices = @(Get-Service 'postgresql*' -ErrorAction SilentlyContinue)
        if ($pgServices.Count -gt 0) {
            Write-Host "Starting PostgreSQL ($($pgServices[0].Name))..."
            $pgServices | Where-Object { $_.Status -ne 'Running' } | ForEach-Object { Start-Service $_.Name -ErrorAction SilentlyContinue }
            foreach ($i in 1..30) { if (Test-Port $csPort) { break }; Start-Sleep 1 }
            if (-not (Test-Port $csPort)) { throw "PostgreSQL is installed but does not answer on port $csPort. Start it (services.msc) and run this again." }
        } else {
            $aside = "$settingsFile.old-" + (Get-Date -Format "yyyyMMdd-HHmmss")
            Move-Item $settingsFile $aside -Force
            Write-Host "The earlier settings point at a PostgreSQL on port $csPort, and there is none on this PC."
            Write-Host "Starting afresh with Osampim's own database. The old settings are kept as $(Split-Path $aside -Leaf)."
            $existing = $null; $install = $null
        }
    }
}

# ---- Database ----
if ($existing) {
    Write-Host "Existing installation found: keeping its settings and database."
    $connection = $existing.ConnectionStrings.Default
    $jwtKey = $existing.Jwt.Key
} elseif ($BundledPostgres) {
    # Osampim's own PostgreSQL, in C:\Osampim\Data, as the Windows service "OsampimDb" on a port of its own (5433 or the next free one),
    # so it never clashes with another PostgreSQL on this PC.
    $bin = Join-Path $bundledHome "bin"
    if (-not (Test-Path (Join-Path $bin "initdb.exe"))) { throw "The bundled database files are missing from $bundledHome." }
    if (Test-Path (Join-Path $bundledData "PG_VERSION")) { throw "$bundledData already holds a database but this server has no settings. Restore appsettings.Production.json, or move that folder away to start fresh." }
    $pgPort = 5433..5450 | Where-Object { -not (Get-NetTCPConnection -LocalPort $_ -State Listen -ErrorAction SilentlyContinue) } | Select-Object -First 1
    $superPassword = New-Secret 32
    Write-Host "Creating the database in $bundledData (port $pgPort)..."
    New-Item -ItemType Directory -Force -Path $bundledData | Out-Null
    # initdb gives up its administrator rights before it writes, so "Administrators only" shuts it out of the locked Data folder:
    # let the person installing in by name while it runs, and take that away again afterwards.
    $me = "*" + [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    icacls (Join-Path $root "Data") /grant "${me}:(RX)" "${NetSvc}:(RX)" /C /Q | Out-Null
    icacls $bundledData /grant "${me}:(OI)(CI)F" /C /Q | Out-Null
    $pwFile = Join-Path $env:TEMP ("osampim-" + [guid]::NewGuid() + ".txt")
    Set-Content -Path $pwFile -Value $superPassword -NoNewline -Encoding ASCII
    try { & (Join-Path $bin "initdb.exe") -D $bundledData -U $PostgresUser -E UTF8 --no-locale -A scram-sha-256 --pwfile=$pwFile | Out-Host }
    finally { Remove-Item $pwFile -Force -ErrorAction SilentlyContinue }
    if ($LASTEXITCODE -ne 0) { throw "Creating the database failed (initdb)." }
    Add-Content -Path (Join-Path $bundledData "postgresql.conf") -Value "`r`n# Osampim`r`nport = $pgPort`r`nlisten_addresses = 'localhost'`r`n"
    # The database service runs as NETWORK SERVICE (S-1-5-20), which must own its folder.
    icacls $bundledData /grant "${NetSvc}:(OI)(CI)F" /T /Q | Out-Null
    if ($me -notin $Admins, $System) { icacls $bundledData /remove:g $me /T /C /Q | Out-Null; icacls (Join-Path $root "Data") /remove:g $me /C /Q | Out-Null }
    if (-not (Get-Service $DbServiceName -ErrorAction SilentlyContinue)) {
        & (Join-Path $bin "pg_ctl.exe") register -N $DbServiceName -D $bundledData -S auto -U "NT AUTHORITY\NetworkService" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Registering the database service failed." }
    }
    Start-Service $DbServiceName
    Wait-Postgres $bin $pgPort
    $connection = New-AppDatabase $bin $pgPort $superPassword
    $jwtKey = New-Secret 64
    $bundled = $true
    $install = [ordered]@{ BundledDatabase = $true; DatabasePort = $pgPort; DatabaseService = $DbServiceName; SuperuserPassword = $superPassword }
} else {
    $pgFound = Get-ChildItem "C:\Program Files\PostgreSQL" -Directory -ErrorAction SilentlyContinue | Sort-Object { [int]($_.Name -replace '\D','') } -Descending |
        ForEach-Object { Join-Path $_.FullName "bin" } | Where-Object { Test-Path (Join-Path $_ "psql.exe") } | Select-Object -First 1
    if (-not $pgFound) { throw "PostgreSQL is not installed. Use Osampim-Setup.exe (it brings its own), or install PostgreSQL 16 and run this again." }
    Write-Host "PostgreSQL found: $pgFound"
    if (-not $PostgresPassword) { $PostgresPassword = Read-Host "Password of the PostgreSQL '$PostgresUser' user (chosen when PostgreSQL was installed)" }
    $connection = New-AppDatabase $pgFound 5432 $PostgresPassword
    $jwtKey = New-Secret 64
}

# Backups need pg_dump at least as new as the database: the bundled one for the bundled database, otherwise the newest installed.
if ($bundled) {
    $bundledBin = Join-Path $bundledHome "bin"
    # After an uninstall and reinstall the data is still there but the service is not: register it again.
    if (-not (Get-Service $DbServiceName -ErrorAction SilentlyContinue)) {
        & (Join-Path $bundledBin "pg_ctl.exe") register -N $DbServiceName -D $bundledData -S auto -U "NT AUTHORITY\NetworkService" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Registering the database service failed." }
    }
    Start-Service $DbServiceName
    Wait-Postgres $bundledBin ([int]$install.DatabasePort)
    $pgDump = Join-Path $bundledBin "pg_dump.exe"
} else {
    $pgBin = Get-ChildItem "C:\Program Files\PostgreSQL" -Directory -ErrorAction SilentlyContinue | Sort-Object { [int]($_.Name -replace '\D','') } -Descending |
        ForEach-Object { Join-Path $_.FullName "bin" } | Where-Object { Test-Path (Join-Path $_ "pg_dump.exe") } | Select-Object -First 1
    $pgDump = if ($pgBin) { Join-Path $pgBin "pg_dump.exe" } elseif ($existing -and $existing.Backups.PgDumpPath) { $existing.Backups.PgDumpPath } else { Join-Path $bundledHome "bin\pg_dump.exe" }
}

# ---- Off-site backups (Sprint 4.5): the passphrase that encrypts them, and where they go (kept from an earlier install) ----
$backupPassphrase = if ($existing -and $existing.Backups -and $existing.Backups.EncryptionPassphrase) { $existing.Backups.EncryptionPassphrase } else { New-Secret 32 }
$newPassphrase = -not ($existing -and $existing.Backups -and $existing.Backups.EncryptionPassphrase)
$offsite = if ($existing -and $existing.Backups -and $existing.Backups.Offsite) { $existing.Backups.Offsite } else { @{ Provider = "None" } }

# ---- Files ----
if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { Write-Host "Stopping the running server..."; Stop-Service $ServiceName -Force; Start-Sleep 2 }
New-Item -ItemType Directory -Force -Path $InstallDir, $BackupDir | Out-Null
if (-not $SkipCopy) { Copy-Item -Path (Join-Path $source "*") -Destination $InstallDir -Recurse -Force }

$settings = [ordered]@{
    ConnectionStrings = @{ Default = $connection }
    Jwt = @{ Key = $jwtKey }
    Kestrel = @{ Endpoints = @{ Http = @{ Url = "http://0.0.0.0:$Port" } } }
    Backups = [ordered]@{ Enabled = $true; Directory = $BackupDir; PgDumpPath = $pgDump; KeepDays = 30; EncryptionPassphrase = $backupPassphrase; Offsite = $offsite }
    Swagger = @{ Enabled = $false }
    Seed = @{ CompanyName = $CompanyName }
}
if ($existing -and $existing.Seed) { $settings.Seed = $existing.Seed }
if ($existing -and $existing.Updates) { $settings.Updates = $existing.Updates }
if ($existing -and $existing.Discovery) { $settings.Discovery = $existing.Discovery }
if ($install) { $settings.Install = $install }
$settings | ConvertTo-Json -Depth 6 | Set-Content -Path $settingsFile -Encoding UTF8
# Only Administrators and the service account may read the settings (they hold the database passwords).
icacls $settingsFile /inheritance:r /grant:r "Administrators:F" "SYSTEM:F" | Out-Null

# ---- Service and firewall ----
if (-not (Get-Service $ServiceName -ErrorAction SilentlyContinue)) {
    New-Service -Name $ServiceName -BinaryPathName "`"$exe`"" -DisplayName "Osampim POS Server" -StartupType Automatic -Description "Osampim POS / Hotel Management server" | Out-Null
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
}
# The server waits for its own database after a reboot.
if ($bundled) { sc.exe config $ServiceName depend= $DbServiceName | Out-Null }
[Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production", "Machine")
if (-not (Get-NetFirewallRule -DisplayName "Osampim POS Server" -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName "Osampim POS Server" -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow -Profile Private,Domain | Out-Null
}
# Sprint 5.4: tills find the server with a broadcast on UDP 5001.
if (-not (Get-NetFirewallRule -DisplayName "Osampim POS Discovery" -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName "Osampim POS Discovery" -Direction Inbound -Protocol UDP -LocalPort 5001 -Action Allow -Profile Private,Domain | Out-Null
}

# Update the database here, in this window, before the service starts: an upgrade can take longer than Windows waits for
# a service to start, and any problem is shown below instead of a bare "cannot start service".
Write-Host "Updating the database (this can take a few minutes after an upgrade)..."
$env:ASPNETCORE_ENVIRONMENT = "Production"
Push-Location $InstallDir
# Windows PowerShell turns a program's error output into a stopping error when it is redirected; read it as text instead.
$ErrorActionPreference = "Continue"
try { & $exe migrate 2>&1 | ForEach-Object { Write-Host "  $_" }; $migrateCode = $LASTEXITCODE } finally { Pop-Location; $ErrorActionPreference = "Stop" }
if ($migrateCode -ne 0) { throw "The database update failed (messages above). The server was not started; fix the problem and run this again." }

try { Start-Service $ServiceName }
catch {
    Write-Host "The service did not start. Its last messages:" -ForegroundColor Red
    $log = Get-ChildItem (Join-Path $InstallDir "logs") -Filter "osampim-*.log" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($log) { Get-Content $log.FullName -Tail 30 | ForEach-Object { Write-Host "  $_" } }
    Get-WinEvent -FilterHashtable @{ LogName = "Application"; ProviderName = ".NET Runtime","Application Error"; StartTime = (Get-Date).AddMinutes(-5) } -MaxEvents 2 -ErrorAction SilentlyContinue |
        ForEach-Object { Write-Host ("  " + ($_.Message -split "`n" | Select-Object -First 12) -join "`n  ") }
    throw "Osampim POS Server could not start. Send the messages above to support."
}

# ---- Done ----
$ok = $false
foreach ($i in 1..45) { try { Invoke-WebRequest "http://localhost:$Port/health" -UseBasicParsing -TimeoutSec 3 | Out-Null; $ok = $true; break } catch { Start-Sleep 2 } }
$ips = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notmatch '^(127\.|169\.254\.)' -and $_.PrefixOrigin -ne 'WellKnown' }).IPAddress
Write-Host ""
if ($ok) { Write-Host "Osampim is running." -ForegroundColor Green } else { Write-Host "The service started but is not answering yet. Logs: $InstallDir\logs" -ForegroundColor Yellow }
if (-not $existing) { Write-Host "  Finish set-up on this PC: open http://localhost:$Port and create the owner account." -ForegroundColor Cyan }
foreach ($ip in $ips) { Write-Host "  Other devices on this network: http://${ip}:$Port  (or Settings > Terminals > Connect a device)" }
Write-Host "  Nightly backups: $BackupDir"
if ($newPassphrase -and -not $LogFile) { Write-Host "  Backup passphrase: $backupPassphrase   (store it OFF this PC, e.g. in the owner's password manager: off-site backups cannot be restored without it)" -ForegroundColor Cyan }
elseif ($newPassphrase) { Write-Host "  The off-site backup passphrase is in $settingsFile (Backups.EncryptionPassphrase). Copy it somewhere safe off this PC." }
exit 0
}
catch {
    Write-Host ""
    Write-Host ("Set-up failed: " + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
finally { if ($LogFile) { Stop-Transcript | Out-Null } }

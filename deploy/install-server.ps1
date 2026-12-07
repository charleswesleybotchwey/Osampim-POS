<#
.SYNOPSIS  Installs the Osampim POS server as a Windows Service on the on-site server.
.NOTES     Run as Administrator after `dotnet publish -c Release -o C:\Osampim\Server`.
           Requires PostgreSQL 16 installed locally (or reachable) and pg_dump on PATH for backups.
#>
param(
    [string]$InstallDir = "C:\Osampim\Server",
    [string]$ServiceName = "OsampimPos",
    [string]$ConnectionString = "Host=localhost;Port=5432;Database=osampim;Username=osampim;Password=CHANGE_ME",
    [string]$JwtKey = ""
)
$ErrorActionPreference = "Stop"
if (-not $JwtKey) { $JwtKey = -join ((48..57 + 65..90 + 97..122) | Get-Random -Count 64 | ForEach-Object { [char]$_ }) }

$settings = @{
    ConnectionStrings = @{ Default = $ConnectionString }
    Jwt = @{ Key = $JwtKey }
    Swagger = @{ Enabled = $false }
} | ConvertTo-Json -Depth 5
Set-Content -Path (Join-Path $InstallDir "appsettings.Production.json") -Value $settings -Encoding UTF8

$exe = Join-Path $InstallDir "Osampim.Api.exe"
if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { sc.exe stop $ServiceName | Out-Null; sc.exe delete $ServiceName | Out-Null; Start-Sleep 2 }
New-Service -Name $ServiceName -BinaryPathName "`"$exe`"" -DisplayName "Osampim POS Server" -StartupType Automatic -Description "Osampim POS / Hotel Management API"
[Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production", "Machine")
Start-Service $ServiceName
New-NetFirewallRule -DisplayName "Osampim POS Server (5000)" -Direction Inbound -Protocol TCP -LocalPort 5000 -Action Allow -ErrorAction SilentlyContinue | Out-Null
Write-Host "Service '$ServiceName' installed and started. Open http://<this-pc-ip>:5000 from any device on the LAN." -ForegroundColor Green

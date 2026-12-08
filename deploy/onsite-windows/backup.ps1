<#
.SYNOPSIS  Backs up the Osampim database now and copies it to a second place (USB drive, NAS, OneDrive/Google Drive folder).
.EXAMPLE   powershell -ExecutionPolicy Bypass -File .\backup.ps1 -Destination "E:\OsampimBackups"
           Schedule it daily with Task Scheduler for an off-site copy; the server's own nightly backup stays on this PC.
#>
param(
    [string]$Destination = "D:\OsampimBackups",
    [string]$SettingsFile = "C:\Osampim\Server\appsettings.Production.json",
    [int]$KeepDays = 60
)
$ErrorActionPreference = "Stop"
$settings = Get-Content $SettingsFile -Raw | ConvertFrom-Json
$parts = @{}; foreach ($kv in $settings.ConnectionStrings.Default.Split(';')) { if ($kv -match '^\s*([^=]+)=(.*)$') { $parts[$matches[1].Trim()] = $matches[2] } }
$pgDump = $settings.Backups.PgDumpPath
New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$file = Join-Path $Destination ("osampim_" + (Get-Date -Format "yyyyMMdd_HHmmss") + ".dump")
$env:PGPASSWORD = $parts["Password"]
& $pgDump -h $parts["Host"] -p $parts["Port"] -U $parts["Username"] -F c -f $file $parts["Database"]
Remove-Item Env:PGPASSWORD
if ($LASTEXITCODE -ne 0) { throw "pg_dump failed" }
Write-Host "Backup written: $file ($([math]::Round((Get-Item $file).Length / 1MB, 1)) MB)"
Get-ChildItem $Destination -Filter "osampim_*.dump" | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-$KeepDays) } | Remove-Item

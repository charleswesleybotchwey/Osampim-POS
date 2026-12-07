# Manual/offsite backup helper: dumps the database and copies it to a second location (USB, NAS, cloud-synced folder).
param(
    [string]$Database = "osampim", [string]$User = "osampim", [string]$PgHost = "localhost",
    [string]$Destination = "D:\OsampimBackups"
)
$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$file = Join-Path $Destination "osampim_$stamp.dump"
& pg_dump -h $PgHost -U $User -F c -f $file $Database
if ($LASTEXITCODE -eq 0) { Write-Host "Backup written: $file" } else { Write-Error "pg_dump failed" }
Get-ChildItem $Destination -Filter "osampim_*.dump" | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-60) } | Remove-Item

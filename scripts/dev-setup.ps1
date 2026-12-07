<#
.SYNOPSIS  One-time developer setup: PostgreSQL via Docker, initial migrations, web dependencies.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

Write-Host "1/4 Starting PostgreSQL (docker compose)..." -ForegroundColor Cyan
docker compose -f deploy/docker-compose.yml up -d postgres

Write-Host "2/4 Restoring .NET packages..." -ForegroundColor Cyan
dotnet restore

if (-not (Test-Path "src/Osampim.Infrastructure/Migrations")) {
    Write-Host "3/4 Creating initial migrations..." -ForegroundColor Cyan
    & "$PSScriptRoot/add-migration.ps1" -Name Initial
} else { Write-Host "3/4 Migrations already exist, skipping." }

Write-Host "4/4 Installing web dependencies..." -ForegroundColor Cyan
Push-Location apps/web
npm install
Pop-Location

Write-Host ""
Write-Host "Done. Run the API:   dotnet run --project src/Osampim.Api" -ForegroundColor Green
Write-Host "Run the web app:     cd apps/web; npm run dev" -ForegroundColor Green
Write-Host "Swagger:             http://localhost:5000/swagger" -ForegroundColor Green
Write-Host "Default login:       admin / Admin@12345 (you will be asked to change it)" -ForegroundColor Green
Write-Host "The first terminal's DEVICE KEY is printed in the API log on first start." -ForegroundColor Yellow

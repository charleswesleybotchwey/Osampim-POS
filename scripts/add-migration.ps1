<#
.SYNOPSIS  Adds an EF Core migration to one module (or all) and applies nothing.
.EXAMPLE   .\scripts\add-migration.ps1 -Name Initial            # all contexts
.EXAMPLE   .\scripts\add-migration.ps1 -Name AddRooms -Module FrontDesk
#>
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [string]$Module = "All"
)
$ErrorActionPreference = "Stop"
$env:ASPNETCORE_ENVIRONMENT = "Development"   # design-time host needs the dev Jwt key and connection string
$root = Split-Path $PSScriptRoot -Parent
$api = Join-Path $root "src/Osampim.Api"

# context name -> project folder
$contexts = [ordered]@{
    "InfrastructureDbContext" = "src/Osampim.Infrastructure"
    "IdentityDbContext"       = "src/Modules/Osampim.Modules.Identity"
    "OrganisationDbContext"   = "src/Modules/Osampim.Modules.Organisation"
    "CatalogueDbContext"      = "src/Modules/Osampim.Modules.Catalogue"
    "SalesDbContext"          = "src/Modules/Osampim.Modules.Sales"
    "InventoryDbContext"      = "src/Modules/Osampim.Modules.Inventory"
    "FrontDeskDbContext"      = "src/Modules/Osampim.Modules.FrontDesk"
}

if (-not (Get-Command dotnet-ef -ErrorAction SilentlyContinue)) {
    Write-Host "Installing dotnet-ef tool..." -ForegroundColor Yellow
    dotnet tool install --global dotnet-ef --version 8.0.11
}

foreach ($ctx in $contexts.Keys) {
    if ($Module -ne "All" -and -not $ctx.StartsWith($Module)) { continue }
    $project = Join-Path $root $contexts[$ctx]
    Write-Host "==> $ctx ($Name)" -ForegroundColor Cyan
    dotnet ef migrations add $Name --context $ctx --project $project --startup-project $api --output-dir Migrations
}

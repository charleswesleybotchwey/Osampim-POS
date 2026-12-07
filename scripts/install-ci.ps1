<#
.SYNOPSIS  Puts the GitHub Actions workflow where GitHub looks for it (.github\workflows\ci.yml).
           Remote tools cannot write inside .github, so the workflow ships as ci-workflow.yml in the repo root.
.EXAMPLE   .\scripts\install-ci.ps1 ; git add .github ; git commit -m "Add CI" ; git push
#>
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root "ci-workflow.yml"
$dir = Join-Path $root ".github\workflows"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
Copy-Item $src (Join-Path $dir "ci.yml") -Force
foreach ($old in @("ci\ci.yml", "src\Modules\Osampim.Modules.Sales\Events\OrderClosed.cs", "apps\web\src\features\dashboard\ComingSoonPage.tsx")) {
    $p = Join-Path $root $old
    if (Test-Path $p) { Remove-Item $p -Force; Write-Host "Removed obsolete $old" }
}
foreach ($d in @("ci", "src\Modules\Osampim.Modules.Sales\Events")) {
    $p = Join-Path $root $d
    if ((Test-Path $p) -and -not (Get-ChildItem $p)) { Remove-Item $p -Force }
}
Write-Host "Workflow installed at .github\workflows\ci.yml" -ForegroundColor Green
Write-Host "Now: git add -A; git commit -m 'Add CI workflow'; git push" -ForegroundColor Yellow

<#
.SYNOPSIS
  Option 2: lets the owner and managers reach the on-site server from anywhere, privately and free, with Tailscale.
  It also gives the server an https:// address, which phones need to install Osampim as an app and to keep working
  through short network drops.

.DESCRIPTION
  1. Install Tailscale on this server PC (https://tailscale.com/download/windows) and sign in.
  2. Run this script as Administrator.
  3. Install Tailscale on each phone or laptop that needs access and sign in with the same account (or invite users).
  Only devices in your Tailscale network can open the address; nothing is opened to the public internet.
#>
param([int]$Port = 5000)
$ErrorActionPreference = "Stop"
$ts = Get-Command tailscale -ErrorAction SilentlyContinue
if (-not $ts) { $candidate = "C:\Program Files\Tailscale\tailscale.exe"; if (Test-Path $candidate) { $ts = $candidate } else { throw "Install Tailscale first: https://tailscale.com/download/windows" } } else { $ts = $ts.Source }
$status = & $ts status --json | ConvertFrom-Json
if ($status.BackendState -ne "Running") { throw "Tailscale is installed but not signed in. Open Tailscale, sign in, then run this again." }
# HTTPS certificates must be allowed once in the Tailscale admin console (DNS page: enable MagicDNS and HTTPS certificates).
& $ts serve --bg --https=443 "http://localhost:$Port"
if ($LASTEXITCODE -ne 0) { throw "tailscale serve failed. In the Tailscale admin console, enable MagicDNS and HTTPS certificates (DNS page), then retry." }
$name = $status.Self.DNSName.TrimEnd('.')
Write-Host ""
Write-Host "Remote access is on." -ForegroundColor Green
Write-Host "  From any device signed in to your Tailscale network:  https://$name"
Write-Host "  On the hotel network the usual http://<this-pc-ip>:$Port still works."
Write-Host "  To turn it off:  tailscale serve --https=443 off"

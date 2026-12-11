<#
.SYNOPSIS
  Option 2: lets the owner and managers open the on-site server from anywhere, privately and free, with Tailscale.
  It also gives the server an https:// address, which phones need to install Osampim as an app.

.DESCRIPTION
  Run it from the Start menu (Osampim > Turn on remote access) or as Administrator:
      powershell -ExecutionPolicy Bypass -File .\enable-remote-access.ps1
  It installs Tailscale if it is missing (with winget), opens the sign-in page if nobody is signed in, and then
  passes https traffic from your Tailscale network to Osampim on this PC. Nothing is opened to the public internet:
  only devices signed in to the same Tailscale network can open the address.
  To turn it off again:  enable-remote-access.ps1 -Off
#>
param([int]$Port = 5000, [switch]$Off, [switch]$NoPause)
$ErrorActionPreference = "Stop"

function Finish([int]$code) {
    if (-not $NoPause) { Write-Host ""; Read-Host "Press Enter to close" | Out-Null }
    exit $code
}

# Changing Tailscale's settings needs an administrator.
$me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argList = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$PSCommandPath`"", "-Port", $Port)
    if ($Off) { $argList += "-Off" }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argList
    exit 0
}

function Find-Tailscale {
    $cmd = Get-Command tailscale -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidate = Join-Path $env:ProgramFiles "Tailscale\tailscale.exe"
    if (Test-Path $candidate) { return $candidate }
    return $null
}

try {
    $ts = Find-Tailscale
    if ($Off) {
        if ($ts) { & $ts serve --https=443 off | Out-Null }
        Write-Host "Remote access is off. Osampim still works on the property's network." -ForegroundColor Yellow
        Finish 0
    }

    if (-not $ts) {
        Write-Host "Tailscale is not installed on this PC yet."
        if (Get-Command winget -ErrorAction SilentlyContinue) {
            Write-Host "Installing Tailscale (this takes a minute)..."
            winget install --id Tailscale.Tailscale -e --silent --accept-package-agreements --accept-source-agreements | Out-Null
            $ts = Find-Tailscale
        }
        if (-not $ts) {
            Start-Process "https://tailscale.com/download/windows"
            Write-Host "Install Tailscale from the page that just opened, sign in, then run this again." -ForegroundColor Yellow
            Finish 1
        }
    }

    $status = $null
    try { $status = & $ts status --json 2>$null | ConvertFrom-Json } catch { }
    if (-not $status -or $status.BackendState -ne "Running") {
        Write-Host "Sign in to Tailscale in the window that opens (use the owner's account). Waiting..."
        Start-Process $ts -ArgumentList "up" -WindowStyle Hidden
        for ($i = 0; $i -lt 90; $i++) {
            Start-Sleep -Seconds 2
            try { $status = & $ts status --json 2>$null | ConvertFrom-Json } catch { $status = $null }
            if ($status -and $status.BackendState -eq "Running") { break }
            if ($i -eq 5 -and $status -and $status.AuthURL) { Start-Process $status.AuthURL }
        }
        if (-not $status -or $status.BackendState -ne "Running") {
            Write-Host "Tailscale is still not signed in. Open Tailscale from the system tray, sign in, then run this again." -ForegroundColor Yellow
            Finish 1
        }
    }

    & $ts serve --bg --https=443 "http://localhost:$Port"
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "Tailscale could not start the https address." -ForegroundColor Yellow
        Write-Host "One-time step: at https://login.tailscale.com/admin/dns turn on MagicDNS and HTTPS Certificates, then run this again."
        Start-Process "https://login.tailscale.com/admin/dns"
        Finish 1
    }

    $name = "$($status.Self.DNSName)".TrimEnd('.')
    Write-Host ""
    Write-Host "Remote access is on." -ForegroundColor Green
    Write-Host "  From anywhere, on a device signed in to your Tailscale:  https://$name"
    Write-Host "  On the property's network the usual address still works."
    Write-Host "  The address is also shown in Osampim under Settings > System."
    Write-Host ""
    Write-Host "Next: install Tailscale on each phone or laptop that needs access and sign in with the same account"
    Write-Host "(or invite people from https://login.tailscale.com/admin/users)."
    Finish 0
}
catch {
    Write-Host "Could not turn on remote access: $($_.Exception.Message)" -ForegroundColor Red
    Finish 1
}

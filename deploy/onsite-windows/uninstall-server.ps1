<#
.SYNOPSIS
  Removes the Osampim services and firewall rules (run by the Windows uninstaller). The data stays: the database in C:\Osampim\Data,
  the backups in C:\Osampim\Backups and the settings in C:\Osampim\Server\appsettings.Production.json. Reinstalling picks them up again.
#>
$ErrorActionPreference = "SilentlyContinue"
foreach ($name in "OsampimPos", "OsampimDb") {
    if (Get-Service $name) { Stop-Service $name -Force; Start-Sleep 2; sc.exe delete $name | Out-Null }
}
foreach ($rule in "Osampim POS Server", "Osampim POS Discovery") { Remove-NetFirewallRule -DisplayName $rule }
schtasks.exe /Delete /TN OsampimUpdate /F | Out-Null
exit 0

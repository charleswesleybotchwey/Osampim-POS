OSAMPIM POS - ON-SITE SERVER (WINDOWS)

The easy way: run Osampim-Setup-<version>.exe instead of this package. It brings its own database and needs nothing else.
See docs/DEPLOYMENT.md, option 1.

This package is the manual way, with PostgreSQL installed separately:
1. Install PostgreSQL 16 for Windows (https://www.postgresql.org/download/windows/).
   Keep port 5432 and note the password you give the "postgres" user.
2. Right-click Start > Terminal (Admin), go to this folder and run:
      powershell -ExecutionPolicy Bypass -File .\install-server.ps1
   It asks for the postgres password and installs everything.
3. On this PC open http://localhost:5000 and create the owner account (there is no default password).
4. Tills: install the Osampim desktop app; it finds this server and asks to join. Phones and tablets: Settings > Terminals >
   Connect a device, and scan the QR code. Approve each device under Settings > Terminals.
5. Keep this PC on a UPS and copy backups off it regularly:
      powershell -ExecutionPolicy Bypass -File .\backup.ps1 -Destination "E:\OsampimBackups"
6. Optional, remote access and phone app install (free): see enable-remote-access.ps1.

Upgrading: run the newer Osampim-Setup.exe, use Settings > System > Updates, or unzip the new package and run install-server.ps1 again.
Settings and data are kept.

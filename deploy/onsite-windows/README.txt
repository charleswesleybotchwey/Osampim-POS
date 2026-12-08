OSAMPIM POS - ON-SITE SERVER (WINDOWS)

1. Install PostgreSQL 16 for Windows (https://www.postgresql.org/download/windows/).
   Keep port 5432 and note the password you give the "postgres" user.
2. Right-click Start > Terminal (Admin), go to this folder and run:
      powershell -ExecutionPolicy Bypass -File .\install-server.ps1
   It asks for the postgres password, installs everything and prints the address and first admin password.
3. On every phone, tablet and PC on the hotel network open the address it printed, e.g. http://192.168.1.10:5000
   Tills: install the Osampim desktop app and enter the same address.
4. Give this PC a fixed IP in the router, keep it on a UPS, and copy backups off it regularly:
      powershell -ExecutionPolicy Bypass -File .\backup.ps1 -Destination "E:\OsampimBackups"
5. Optional, remote access and phone app install (free): see enable-remote-access.ps1.

Upgrading: unzip the new package and run install-server.ps1 again. Settings and data are kept.
Full guide: docs/DEPLOYMENT.md in the source.

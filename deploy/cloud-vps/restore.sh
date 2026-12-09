#!/usr/bin/env bash
# Restore a backup over the current database:  ./restore.sh backups/<file>.dump
# An off-site copy (<file>.dump.osenc, from the bucket or folder) is decrypted first with BACKUP_PASSPHRASE from .env:
#   copy it into backups/ and run  ./restore.sh backups/<file>.dump.osenc
# Everything entered since that backup is lost, so a safety backup is taken first.
set -euo pipefail
cd "$(dirname "$0")"
file=${1:?usage: ./restore.sh backups/<file>.dump[.osenc]}
[ -f "$file" ] || { echo "No such file: $file"; exit 1; }
if [[ "$file" == *.osenc ]]; then
  [ "$(dirname "$file")" = "backups" ] || { echo "Copy the encrypted file into backups/ first."; exit 1; }
  plain="${file%.osenc}"
  echo "Decrypting $file ..."
  docker compose exec -T api dotnet Osampim.Api.dll decrypt-backup "/app/$file" "/app/$plain"
  file="$plain"
fi
read -r -p "Replace the live database with $file? Type YES: " answer
[ "$answer" = "YES" ] || { echo "Cancelled."; exit 1; }
bash ./backup.sh
docker compose stop api
docker compose exec -T postgres pg_restore -U osampim -d osampim --clean --if-exists --no-owner < "$file"
docker compose start api
echo "Restored from $file."

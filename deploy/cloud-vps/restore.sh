#!/usr/bin/env bash
# Restore a backup over the current database:  ./restore.sh backups/<file>.dump
# Everything entered since that backup is lost, so a safety backup is taken first.
set -euo pipefail
cd "$(dirname "$0")"
file=${1:?usage: ./restore.sh backups/<file>.dump}
[ -f "$file" ] || { echo "No such file: $file"; exit 1; }
read -r -p "Replace the live database with $file? Type YES: " answer
[ "$answer" = "YES" ] || { echo "Cancelled."; exit 1; }
bash ./backup.sh
docker compose stop api
docker compose exec -T postgres pg_restore -U osampim -d osampim --clean --if-exists --no-owner < "$file"
docker compose start api
echo "Restored from $file."

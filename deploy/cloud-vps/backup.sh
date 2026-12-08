#!/usr/bin/env bash
# Backup now (the server also backs up every night at 02:30). Copy the backups folder off the server regularly,
# e.g. to a Hetzner Storage Box:  rsync -a backups/ u123456@u123456.your-storagebox.de:osampim/
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p backups
file="backups/osampim_manual_$(date +%Y%m%d_%H%M%S).dump"
docker compose exec -T postgres pg_dump -U osampim -F c osampim > "$file"
echo "Backup written: $(pwd)/$file ($(du -h "$file" | cut -f1))"

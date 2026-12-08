#!/usr/bin/env bash
# Pull the latest code and restart with it. The database stays; migrations run on start.
set -euo pipefail
cd "$(dirname "$0")"
bash ./backup.sh
git -C ../.. pull --ff-only
docker compose up -d --build
docker image prune -f >/dev/null
echo "Updated. Logs: docker compose logs -f api"

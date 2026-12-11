#!/usr/bin/env bash
# One-time setup of Osampim on a fresh Ubuntu 22.04/24.04 server (Hetzner Cloud or any VPS).
# Usage (as root, from this folder):  ./setup.sh [domain]
#   No domain yet? Leave it out: the server gets a free https://<ip>.sslip.io address. Change DOMAIN in .env later.
set -euo pipefail
cd "$(dirname "$0")"
[ "$(id -u)" -eq 0 ] || { echo "Run as root (sudo ./setup.sh)"; exit 1; }

echo "==> Installing Docker, firewall and tools"
export DEBIAN_FRONTEND=noninteractive
apt-get update -y
apt-get install -y ca-certificates curl git openssl ufw
if ! docker compose version >/dev/null 2>&1; then
  apt-get install -y docker.io docker-compose-v2 || curl -fsSL https://get.docker.com | sh
fi
systemctl enable --now docker

# Building the app needs memory; small servers get a swap file.
if [ "$(free -m | awk '/Mem:/ {print $2}')" -lt 3500 ] && ! swapon --show | grep -q /swapfile; then
  echo "==> Adding 2 GB swap"
  fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  grep -q /swapfile /etc/fstab || echo "/swapfile none swap sw 0 0" >> /etc/fstab
fi

if [ ! -f .env ]; then
  echo "==> Writing .env with new passwords"
  ip=$(ip -4 route get 1.1.1.1 | awk '{for(i=1;i<=NF;i++) if($i=="src") print $(i+1)}')
  domain=${1:-${ip//./-}.sslip.io}
  cat > .env <<ENV
# Osampim server settings. Keep this file private; it holds the database and token keys.
DOMAIN=$domain
COMPANY_NAME=Osampim Hotel
TIME_ZONE=Africa/Accra
POSTGRES_PASSWORD=$(openssl rand -hex 24)
JWT_KEY=$(openssl rand -hex 48)
# Asked for once, when the owner opens the address and creates their account. No account exists before that.
SETUP_CODE=$(openssl rand -hex 6 | tr 'a-f' 'A-F')
BACKUP_KEEP_DAYS=30
# Encrypts the backups sent off this server. Keep a copy elsewhere: without it they cannot be restored.
BACKUP_PASSPHRASE=$(openssl rand -hex 24)
# Off-site copies (S3-compatible: Backblaze B2, Cloudflare R2, Wasabi, AWS). Leave OFFSITE_PROVIDER=None to keep backups on this server only.
OFFSITE_PROVIDER=None
OFFSITE_ENDPOINT=
OFFSITE_REGION=us-east-1
OFFSITE_BUCKET=
OFFSITE_ACCESS_KEY=
OFFSITE_SECRET_KEY=
OFFSITE_PREFIX=osampim
# Cloud = this server is also the owners' hub that other properties report to.
DEPLOYMENT_MODE=Cloud
ENV
  chmod 600 .env
elif [ -n "${1:-}" ]; then
  sed -i "s/^DOMAIN=.*/DOMAIN=$1/" .env
fi
mkdir -p backups
set -a; . ./.env; set +a

echo "==> Firewall: SSH, HTTP and HTTPS only"
ufw allow OpenSSH >/dev/null; ufw allow 80/tcp >/dev/null; ufw allow 443/tcp >/dev/null; ufw allow 443/udp >/dev/null
ufw --force enable >/dev/null

echo "==> Building and starting (first build takes 5-10 minutes)"
docker compose up -d --build

echo "==> Waiting for https://$DOMAIN"
for i in $(seq 1 60); do
  if curl -fsS "https://$DOMAIN/health" >/dev/null 2>&1; then ok=1; break; fi
  sleep 5
done
echo
if [ "${ok:-0}" = 1 ]; then
  echo "Osampim is running:  https://$DOMAIN"
else
  echo "Started, but https://$DOMAIN is not answering yet. Check: docker compose logs -f api caddy"
  echo "If you used your own domain, its DNS A record must point to this server first."
fi
echo
if [ -n "${ADMIN_PASSWORD:-}" ]; then
  # Installed before 0.24.3: the administrator account already exists.
  echo "Sign in as before (admin). The first password is in $(pwd)/.env (ADMIN_PASSWORD)."
else
  echo "FINISH SET-UP"
  echo "  1. Open  https://$DOMAIN  in any browser."
  echo "  2. Enter the set-up code:  ${SETUP_CODE:-see docker compose logs api}"
  echo "  3. Name the business and create the owner account (your own username and password)."
  echo "The code works once; after the owner account exists it is no longer accepted."
  echo "Then on each till, phone or tablet open https://$DOMAIN (the desktop app asks for this address) and approve it under Settings > Terminals."
fi
echo "Daily backups go to $(pwd)/backups."
grep -q '^BACKUP_PASSPHRASE=' .env && echo "Backup passphrase (copy it somewhere safe, off this server): $(grep '^BACKUP_PASSPHRASE=' .env | cut -d= -f2)"

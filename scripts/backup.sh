#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

bucket="$(grep '^BACKUP_BUCKET=' .env | cut -d= -f2 || true)"
[ -n "$bucket" ] || { echo "BACKUP_BUCKET is not set in .env" >&2; exit 1; }

key="postgres/harborshield-$(date -u +%Y%m%dT%H%M%SZ).dump"
docker compose exec -T postgres pg_dump -U harborshield -d harborshield -Fc \
  | aws s3 cp - "s3://$bucket/$key" --only-show-errors

echo "backed up to s3://$bucket/$key"

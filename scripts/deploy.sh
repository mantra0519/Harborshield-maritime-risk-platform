#!/usr/bin/env bash
set -euo pipefail

tag="${1:?usage: deploy.sh <git-sha>}"
cd "$(dirname "${BASH_SOURCE[0]}")/.."

[ -f .env ] || { echo "missing .env; copy .env.example and set secrets first" >&2; exit 1; }
[ -d models ] || { echo "missing models/; run scripts/download-models.sh first" >&2; exit 1; }

state_file=.deployed-tag
previous="$(cat "$state_file" 2>/dev/null || true)"
app_services=(postgres ml worker api)

roll_out() {
  IMAGE_TAG="$1" docker compose pull --quiet "${app_services[@]}"
  IMAGE_TAG="$1" docker compose up -d --no-build --remove-orphans --wait --wait-timeout 180 postgres ml
  IMAGE_TAG="$1" docker compose up -d --no-build --remove-orphans
}

api_healthy() {
  for _ in $(seq 1 30); do
    if docker compose exec -T caddy wget -qO- http://api:8080/health >/dev/null 2>&1; then
      return 0
    fi
    sleep 5
  done
  return 1
}

echo "deploying $tag (previous: ${previous:-none})"
if roll_out "$tag" && api_healthy; then
  echo "$tag" > "$state_file"
  docker image prune -f >/dev/null
  echo "deployed $tag"
  exit 0
fi

echo "deploy of $tag failed health checks" >&2
docker compose logs --tail 80 api worker >&2 || true

if [ -n "$previous" ]; then
  echo "rolling back to $previous" >&2
  git checkout --quiet --detach "$previous"
  roll_out "$previous"
  api_healthy && echo "rolled back to $previous" >&2
fi
exit 1

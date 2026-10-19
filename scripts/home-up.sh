#!/usr/bin/env bash
# 집 서버(Mac)에서 Podman VM과 LongTerm7 컨테이너를 띄운다. 로그인할 때 LaunchAgent가 부른다 (scripts/home-launch-agents.sh).
# .env의 COMPOSE_FILE(scripts/home-server-wizard.sh가 쓴다) 덕분에 compose.home.yaml이 같이 쓰인다.
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ "$(podman machine inspect --format '{{.State}}' 2>/dev/null)" != "running" ]]; then
  podman machine start
fi
podman compose up -d

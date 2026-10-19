#!/usr/bin/env bash
# Postgres 컨테이너의 DB를 pg_dump(custom 형식)로 백업한다. 최근 LT7_BACKUP_KEEP개(기본 14)만 남긴다.
#   scripts/backup-db.sh                  # → ~/LongTerm7-backups/longterm7-YYYYmmdd-HHMMSS.dump
# 되돌리기 (지금 DB 내용을 지우고 백업으로 바꾼다):
#   podman compose exec -T db pg_restore -U longterm7 -d longterm7 --clean --if-exists < 파일.dump
set -euo pipefail
cd "$(dirname "$0")/.."

dir="${LT7_BACKUP_DIR:-$HOME/LongTerm7-backups}"
keep="${LT7_BACKUP_KEEP:-14}"
mkdir -p "$dir"

file="$dir/longterm7-$(date +%Y%m%d-%H%M%S).dump"
podman compose exec -T db pg_dump -U longterm7 -Fc longterm7 > "$file.tmp"
mv "$file.tmp" "$file"
echo "백업: $file ($(du -h "$file" | cut -f1))"

ls -1t "$dir"/longterm7-*.dump | tail -n +"$((keep + 1))" | while read -r old; do
  rm -f "$old"
  echo "지움: $old"
done

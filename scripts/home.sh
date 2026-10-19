#!/usr/bin/env bash
# 집 서버(Mac) 운영 명령. scripts/home-server-wizard.sh와 자동 실행(LaunchAgent)이 부르고, 필요하면 직접 쓴다.
#   scripts/home.sh up                            Podman VM과 컨테이너를 띄운다 (로그인할 때 자동)
#   scripts/home.sh backup                        DB를 ~/LongTerm7-backups에 백업한다 (매일 04:30 자동, 최근 14개)
#   scripts/home.sh users                         사용자 목록과 데이터 수
#   scripts/home.sh move-user FROM TO [--apply]   FROM의 코스와 제출 기록을 TO로 옮긴다 (--apply가 없으면 미리 보기)
#   scripts/home.sh autostart on|off              위 두 자동 실행을 켜거나 끈다
# 백업 되돌리기 (지금 DB 내용을 지우고 백업으로 바꾼다):
#   podman compose exec -T db pg_restore -U longterm7 -d longterm7 --clean --if-exists < 파일.dump
set -euo pipefail
cd "$(dirname "$0")/.."
repo="$PWD"

usage() {
  sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'
  exit 2
}

# .env의 COMPOSE_FILE(wizard가 쓴다) 덕분에 compose.home.yaml이 같이 쓰인다.
up() {
  if [[ "$(podman machine inspect --format '{{.State}}' 2>/dev/null)" != "running" ]]; then
    podman machine start
  fi
  podman compose up -d
}

# pg_dump custom 형식. 최근 LT7_BACKUP_KEEP개(기본 14)만 남긴다.
backup() {
  local dir="${LT7_BACKUP_DIR:-$HOME/LongTerm7-backups}" keep="${LT7_BACKUP_KEEP:-14}" file
  mkdir -p "$dir"
  file="$dir/longterm7-$(date +%Y%m%d-%H%M%S).dump"
  podman compose exec -T db pg_dump -U longterm7 -Fc longterm7 > "$file.tmp"
  mv "$file.tmp" "$file"
  echo "백업: $file ($(du -h "$file" | cut -f1))"
  ls -1t "$dir"/longterm7-*.dump | tail -n +"$((keep + 1))" | while read -r old; do
    rm -f "$old"
    echo "지움: $old"
  done
}

psql() { podman compose exec -T db psql -U longterm7 -d longterm7 -v ON_ERROR_STOP=1 -q "$@"; }

counts_sql() {
  cat <<'SQL'
SELECT u."Id", u."Email", split_part(u."Subject", ':', 1) AS "Login",
       (SELECT count(*) FROM "Courses" c WHERE c."UserId" = u."Id") AS "Courses",
       (SELECT count(*) FROM "Submissions" s WHERE s."UserId" = u."Id") AS "Submissions"
FROM "Users" u
SQL
}

# FROM과 TO는 사용자 Id 또는 이메일이다. 각각 한 명과 맞지 않으면 \gset이 실패해서 멈춘다.
resolve_sql() {
  cat <<'SQL'
SELECT "Id" AS from_id FROM "Users" WHERE "Id"::text = :'from' OR lower("Email") = lower(:'from') \gset
SELECT "Id" AS to_id FROM "Users" WHERE "Id"::text = :'to' OR lower("Email") = lower(:'to') \gset
SELECT :from_id = :to_id AS same \gset
\if :same
  DO $$ BEGIN RAISE EXCEPTION 'FROM과 TO가 같은 사용자입니다.'; END $$;
\endif
SQL
}

# 시간대와 하루 시작 시각 설정도 복사한다. FROM 사용자 행은 지우지 않는다.
# 코스 이름은 사용자마다 겹칠 수 없다. TO에 같은 이름의 코스가 있으면 트랜잭션 전체가 취소된다.
move_sql() {
  cat <<'SQL'
BEGIN;
UPDATE "Users" t SET "TimeZone" = f."TimeZone", "RolloverHour" = f."RolloverHour"
  FROM "Users" f WHERE t."Id" = :to_id AND f."Id" = :from_id;
UPDATE "Courses" SET "UserId" = :to_id WHERE "UserId" = :from_id;
UPDATE "Submissions" SET "UserId" = :to_id WHERE "UserId" = :from_id;
COMMIT;
SQL
}

# 개발용 로그인으로 쌓은 데이터를 Google 계정으로 가져올 때 쓴다. Google로 한 번 로그인해서 사용자를 만든 뒤에 실행한다.
move_user() {
  [[ $# -eq 2 || ( $# -eq 3 && "$3" == "--apply" ) ]] || usage
  local from="$1" to="$2" pair='WHERE u."Id" IN (:from_id, :to_id) ORDER BY u."Id" = :to_id;'
  if [[ "${3:-}" != "--apply" ]]; then
    echo "옮기기 전 (첫 줄이 FROM, 둘째 줄이 TO):"
    { resolve_sql; counts_sql; echo "$pair"; } | psql -v from="$from" -v to="$to"
    echo "실제로 옮기려면 끝에 --apply를 붙여 다시 실행하세요."
    return
  fi
  resolve_sql | psql -v from="$from" -v to="$to" # 백업하기 전에 FROM과 TO부터 확인한다
  backup
  { resolve_sql; move_sql; echo '\echo 옮긴 뒤 (첫 줄이 FROM, 둘째 줄이 TO):'; counts_sql; echo "$pair"; } | psql -v from="$from" -v to="$to"
}

# LaunchAgent 두 개. 로그는 ~/Library/Logs/com.longterm7.*.log에 남는다.
#   com.longterm7.up      로그인할 때 'home.sh up'
#   com.longterm7.backup  매일 04:30에 'home.sh backup' (그 시각에 잠들어 있었으면 깨어날 때)
labels=(com.longterm7.up com.longterm7.backup)

plist() {
  local label="$1" command="$2" when="$3" path
  # LaunchAgent는 셸의 PATH를 물려받지 않는다. podman과 compose 도구가 있는 폴더를 넣는다.
  path="$(dirname "$(command -v podman)")"
  if command -v docker-compose >/dev/null 2>&1; then path+=":$(dirname "$(command -v docker-compose)")"; fi
  path+=":/usr/bin:/bin:/usr/sbin:/sbin"
  cat <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>$label</string>
  <key>ProgramArguments</key>
  <array><string>/bin/bash</string><string>$repo/scripts/home.sh</string><string>$command</string></array>
  <key>EnvironmentVariables</key>
  <dict><key>PATH</key><string>$path</string></dict>
  $when
  <key>StandardOutPath</key><string>$HOME/Library/Logs/$label.log</string>
  <key>StandardErrorPath</key><string>$HOME/Library/Logs/$label.log</string>
</dict>
</plist>
EOF
}

autostart() {
  local agents="$HOME/Library/LaunchAgents" domain label
  domain="gui/$(id -u)"
  for label in "${labels[@]}"; do
    launchctl bootout "$domain/$label" 2>/dev/null || true
    rm -f "$agents/$label.plist"
  done
  case "${1:-}" in
    off) echo "자동 실행을 껐습니다." ;;
    on)
      mkdir -p "$agents"
      plist com.longterm7.up up '<key>RunAtLoad</key><true/>' > "$agents/com.longterm7.up.plist"
      plist com.longterm7.backup backup \
        '<key>StartCalendarInterval</key><dict><key>Hour</key><integer>4</integer><key>Minute</key><integer>30</integer></dict>' \
        > "$agents/com.longterm7.backup.plist"
      for label in "${labels[@]}"; do
        plutil -lint -s "$agents/$label.plist"
        launchctl bootstrap "$domain" "$agents/$label.plist"
        echo "켰습니다: $agents/$label.plist"
      done
      ;;
    *) usage ;;
  esac
}

case "${1:-}" in
  up) up ;;
  backup) backup ;;
  users) { counts_sql; echo 'ORDER BY u."Id";'; } | psql ;;
  move-user) shift; move_user "$@" ;;
  autostart) shift; autostart "$@" ;;
  *) usage ;;
esac

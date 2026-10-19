#!/usr/bin/env bash
# 한 사용자의 코스(카드 포함)와 제출 기록을 다른 사용자에게 옮긴다. 개발용 로그인으로 쌓은 데이터를
# Google 계정으로 가져올 때 쓴다. Google로 한 번 로그인해서 사용자를 만든 뒤에 실행한다.
#   scripts/move-user-data.sh --list                 # 사용자 목록과 데이터 수
#   scripts/move-user-data.sh FROM TO                # 무엇이 옮겨질지 보기만 한다
#   scripts/move-user-data.sh FROM TO --apply        # 백업한 뒤 한 트랜잭션으로 옮긴다
# FROM과 TO는 사용자 Id 또는 이메일이다. 각각 사용자 한 명과 맞아야 한다.
# 시간대와 하루 시작 시각 설정도 FROM에서 TO로 복사한다. FROM 사용자 행은 지우지 않는다.
set -euo pipefail
cd "$(dirname "$0")/.."

psql() { podman compose exec -T db psql -U longterm7 -d longterm7 -v ON_ERROR_STOP=1 -q "$@"; }

counts_sql() {
  cat <<'SQL'
SELECT u."Id", u."Email", split_part(u."Subject", ':', 1) AS "Login",
       (SELECT count(*) FROM "Courses" c WHERE c."UserId" = u."Id") AS "Courses",
       (SELECT count(*) FROM "Submissions" s WHERE s."UserId" = u."Id") AS "Submissions"
FROM "Users" u
SQL
}

# 사용자 한 명으로 정한다. 없거나 여러 명이면 \gset이 실패해서 멈춘다.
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

if [[ "${1:-}" == "--list" ]]; then
  { counts_sql; echo 'ORDER BY u."Id";'; } | psql
  exit
fi

if [[ $# -lt 2 || $# -gt 3 || ( $# -eq 3 && "$3" != "--apply" ) ]]; then
  sed -n '4,8p' "$0" | sed 's/^# \{0,1\}//'
  exit 2
fi
from="$1" to="$2" apply="${3:-}"
pair='WHERE u."Id" IN (:from_id, :to_id) ORDER BY u."Id" = :to_id;'

if [[ "$apply" != "--apply" ]]; then
  echo "옮기기 전 (첫 줄이 FROM, 둘째 줄이 TO):"
  { resolve_sql; counts_sql; echo "$pair"; } | psql -v from="$from" -v to="$to"
  echo "실제로 옮기려면 끝에 --apply를 붙여 다시 실행하세요."
  exit
fi

resolve_sql | psql -v from="$from" -v to="$to" # 백업하기 전에 FROM과 TO부터 확인한다
scripts/backup-db.sh
{ resolve_sql; move_sql; echo '\echo 옮긴 뒤 (첫 줄이 FROM, 둘째 줄이 TO):'; counts_sql; echo "$pair"; } | psql -v from="$from" -v to="$to"

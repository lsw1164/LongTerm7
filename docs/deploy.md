# 배포

운영은 집 서버(항상 켜 둔 Mac)에서 Podman으로 서버와 Postgres를 돌리고 Tailscale Funnel로 공개한다 (2026-10-19 결정, docs/design.md D6). 앱은 다음 두 가지만 있으면 어디서나 돈다.

- Docker 이미지 하나: 루트의 `Dockerfile`. ASP.NET Core 서버가 Blazor 클라이언트와 `/api`를 같은 origin에서 서빙한다.
- DB 연결: SQLite 파일 또는 Postgres.

## 설정 값

ASP.NET Core 설정이다. 환경 변수로 줄 때는 `:` 대신 `__`를 쓴다.

| 키 | 기본값 | 설명 |
|---|---|---|
| `Database__Provider` | `Sqlite` | `Sqlite` 또는 `Postgres` |
| `ConnectionStrings__Default` | `Data Source=/data/longterm7.db` (이미지) | Postgres는 `Host=…;Database=…;Username=…;Password=…;SSL Mode=Require;GSS Encryption Mode=Disable` |
| `Database__MigrateOnStartup` | `true` | 시작할 때 EF 마이그레이션을 적용한다 |
| `Auth__Google__ClientId` | (없음) | 비어 있으면 Google 로그인이 꺼진다 |
| `Auth__Google__ClientSecret` | (없음) | 비밀값 |
| `Auth__DevLogin` | `false` | 운영에서는 켜지 않는다 |
| `PORT` | (없음) | 있으면 그 포트로 듣는다 (Cloud Run). 없으면 8080 |

Google OAuth 클라이언트의 Authorized redirect URIs에 `https://<배포 주소>/signin-oidc`를 추가한다.

- 서버는 프록시가 보낸 `X-Forwarded-Proto`와 `X-Forwarded-Host`를 믿는다. 그래서 TLS를 앞단에서 끝내도 redirect URI가 https로 만들어진다.
- 로그인 쿠키를 암호화하는 Data Protection 키는 DB의 `DataProtectionKeys` 테이블에 저장한다. 그래서 컨테이너가 다시 뜨거나 여러 개로 늘어도 로그인이 유지된다.
  - 키는 암호화하지 않은 상태로 저장된다. DB 접근 권한을 관리해야 한다.

## 개발: Podman으로 로컬 실행 (서버 + Postgres)

루트의 `compose.yaml`이 Postgres 컨테이너와 앱 컨테이너를 같이 띄운다. 이미지는 루트 `Dockerfile`로 빌드한다.

```bash
brew install podman            # 처음 한 번
podman machine init            # 처음 한 번 (Linux VM을 만든다)
podman machine start
podman compose up -d --build   # http://localhost:8080
podman compose logs -f app     # 로그
podman compose down            # 멈춤. 데이터는 pgdata 볼륨에 남는다
podman compose down -v         # 데이터까지 지움
```

- `podman compose`는 설치된 compose 도구(docker-compose 또는 podman-compose)를 호출한다.
- 앱은 127.0.0.1:8080에만 열린다. 그래서 개발용 로그인을 켜 둔다 (`LT7_DEV_LOGIN=false`로 끈다).
- 집 서버로 설정한 Mac에서는 `.env`의 `COMPOSE_FILE` 때문에 같은 명령이 운영 설정(아래)으로 뜬다.
- Google 로그인은 HTTPS가 필요해서 이 로컬 모드에서는 쓰지 않는다. 집 서버 설정(아래)에서 켠다.
- DB 비밀번호는 `LT7_DB_PASSWORD`로 바꾼다 (기본 `longterm7`, 로컬 전용).
- 백업: `scripts/home.sh backup` (아래 "백업")

## 운영: 집 서버(Mac) + Tailscale Funnel

2026-10-19에 정했다 (docs/design.md D6). 항상 켜 둔 Mac에서 `compose.yaml`의 컨테이너를 그대로 돌리고, Tailscale Funnel로 `https://longterm7.<tailnet>.ts.net`에 공개한다. 누구나 Google 계정으로 가입할 수 있다.

```
브라우저 ──HTTPS──▶ Tailscale Funnel ◀── tailscale ──http──▶ app:8080 ──▶ db
                                       └──── Mac의 Podman (compose) ────┘
```

- 도메인이 필요 없다. 주소는 Tailscale이 주는 `<기기 이름>.<tailnet>.ts.net`이고, 기기 신원(`tsstate` 볼륨)이 남아 있는 동안 바뀌지 않는다.
- 공유기 포트를 열지 않고 고정 IP도 필요 없다. tailscale 컨테이너가 Tailscale 쪽으로 먼저 연결한다.
- HTTPS 인증서는 Tailscale이 맡는다. 앱까지는 compose 네트워크 안의 http다. Funnel은 `Host`를 그대로 넘기고 `X-Forwarded-Proto: https`를 붙인다.
- 비용: 무료 Personal 플랜으로 된다. Funnel은 베타이고 대역폭 제한이 있다 (수치는 공개하지 않는다).
- DB는 같은 Mac의 Postgres 컨테이너다. Cloudflare D1은 EF Core provider가 없어서 쓰지 않는다 (D7).
- 도메인을 사게 되면 Cloudflare Tunnel로 바꿀 수 있다. 그 설정(cloudflared 서비스와 wizard)은 커밋 `de05d6f`에 있다.

### 처음 설정

```bash
./scripts/home-server-wizard.sh
```

wizard가 8단계로 안내한다.

1. podman, Podman VM, Docker Compose 2.24 이상을 확인한다.
2. Google OAuth Client ID와 secret을 `.env`에 넣는다.
3. Tailscale에 가입하고 DNS 화면에서 MagicDNS와 HTTPS 인증서를 켠다. Funnel은 HTTPS 인증서가 있어야 된다.
4. 인증 키(Reusable 끔, Ephemeral 끔, 태그 없음)를 만들어 `.env`의 `TS_AUTHKEY`에 넣는다.
5. `.env`에 `COMPOSE_FILE=compose.yaml:compose.home.yaml`을 쓰고 컨테이너를 다시 만든다. `tailscale funnel status`에서 공개 주소를 읽어 `.env`의 `LT7_PUBLIC_HOST`에 쓰고 `https://<주소>/healthz`를 확인한다 (처음에는 DNS와 인증서 때문에 10분까지 걸릴 수 있다). 마지막으로 Machines에서 그 기기의 key expiry를 끈다.
6. Google 클라이언트에 `https://<주소>/signin-oidc`를 넣고, 앱을 Testing에서 In production으로 게시한다.
7. Google로 한 번 로그인한 뒤 개발용 로그인 사용자의 데이터를 옮긴다 (아래 "기존 데이터").
8. LaunchAgent(자동 시작, 매일 백업)를 설치하고 잠자기와 재시동 설정을 안내한다.

`.env`는 git에 올리지 않는다 (`.gitignore`). Tailscale 인증 키와 Google secret이 들어 있다.

### compose.home.yaml이 바꾸는 것

`compose.yaml` 위에 겹쳐 쓰는 파일이다. 프로젝트 이름이 같아서 `pgdata` 볼륨을 그대로 쓴다.

- 개발용 로그인을 `.env` 값과 상관없이 끈다.
- Google Client ID, secret, Tailscale 인증 키가 없으면 compose가 시작하지 않는다.
- 앱 포트(`127.0.0.1:8080`)를 열지 않는다 (`ports: !reset []`, Docker Compose 2.24 이상). 서버가 `X-Forwarded-*`를 믿으므로 tailscale을 거치지 않는 입구를 두지 않는다.
- `tailscale` 컨테이너를 더한다.
  - 처음 한 번만 인증 키로 로그인한다 (`TS_AUTH_ONCE`). 그 뒤로는 `tsstate` 볼륨에 저장된 상태를 쓰므로 인증 키가 만료돼도 재시동 뒤에 다시 붙는다.
  - Funnel 설정(serve.json)은 compose의 `configs`에 들어 있다. 인터넷의 443 포트를 `http://app:8080`으로 넘긴다.
  - `podman compose down -v`는 `tsstate`도 지운다. 그러면 새 기기가 되어 주소가 바뀌고, Google redirect URI를 다시 넣어야 한다.

`.env`의 `COMPOSE_FILE` 덕분에 그 뒤로는 `podman compose up -d`, `podman compose logs -f`만 쓰면 된다.

### 기존 데이터

- 이 Mac에서 쓰던 데이터는 그대로 쓴다. 같은 `pgdata` 볼륨이다.
- 다른 Mac으로 옮길 때는 원래 Mac에서 `scripts/home.sh backup`으로 백업하고, 새 Mac에서 wizard 4단계까지 마친 뒤 되돌린다.

  ```bash
  podman compose exec -T db pg_restore -U longterm7 -d longterm7 --clean --if-exists < longterm7-….dump
  ```

- 개발용 로그인으로 쌓은 데이터를 Google 계정으로 옮긴다. Google로 로그인하면 새 사용자가 생기고, 그동안의 코스와 제출 기록은 개발용 로그인 사용자(`dev:`)에 남아 있다. Google로 한 번 로그인한 뒤 실행한다.

  ```bash
  scripts/home.sh users                                          # 사용자와 데이터 수
  scripts/home.sh move-user dev@example.com me@gmail.com         # 무엇이 옮겨질지 보기만 한다
  scripts/home.sh move-user dev@example.com me@gmail.com --apply
  ```

  - `--apply`는 먼저 백업하고 한 트랜잭션으로 옮긴다. 시간대와 하루 시작 시각 설정도 복사한다.
  - 받는 사용자에게 같은 이름의 코스가 있으면 아무것도 바꾸지 않고 멈춘다.

### 백업

- `scripts/home.sh backup`이 `pg_dump`(custom 형식) 파일을 `~/LongTerm7-backups`에 만든다. 최근 14개만 남긴다 (`LT7_BACKUP_DIR`, `LT7_BACKUP_KEEP`로 바꾼다).
- LaunchAgent가 매일 04:30에 부른다. 그 시각에 잠들어 있었으면 깨어날 때 돈다.
- 백업 폴더는 다른 디스크나 클라우드 동기화 폴더에 두는 편이 안전하다.

### 상시 실행

- `scripts/home.sh autostart on`이 LaunchAgent 두 개를 설치한다 (`off`로 지운다). 로그는 `~/Library/Logs/com.longterm7.*.log`에 남는다.
  - `com.longterm7.up`: 로그인할 때 `scripts/home.sh up`을 부른다 (Podman VM 시작 → `podman compose up -d`).
  - `com.longterm7.backup`: 매일 04:30에 `scripts/home.sh backup`을 부른다.
- 시스템 설정
  - Energy에서 "Prevent automatic sleeping when the display is off"와 "Start up automatically after a power failure"를 켠다.
  - Users & Groups에서 "Automatically log in as"를 정해야 재시동 뒤에도 LaunchAgent가 돈다. FileVault가 켜져 있으면 자동 로그인이 안 되므로 정전 뒤에는 직접 로그인해야 한다.

### 운영 명령

```bash
git pull && podman compose up -d --build   # 새 버전 배포 (시작할 때 마이그레이션 적용)
podman compose logs -f app tailscale        # 로그
podman compose exec tailscale tailscale funnel status   # 공개 주소와 Funnel 상태
podman compose ps                           # 상태
```

로컬 모드로 되돌리기: `.env`에서 `COMPOSE_FILE` 줄을 지우고 `podman compose up -d --remove-orphans`를 실행한다. tailscale이 빠지고 `http://localhost:8080`과 개발용 로그인이 돌아온다. 다시 운영 모드로 가면 같은 주소로 돌아온다 (`tsstate` 볼륨). 데이터는 그대로다.

누구나 가입할 수 있다. Funnel에는 WAF나 속도 제한 기능이 없다. 악용이 보이면 도메인을 사서 Cloudflare Tunnel(위)로 옮기는 것이 다음 단계다.

### 0.1.0으로 되돌리기

0.1.0은 오프라인 모드(D13) 전 버전이다. git 태그 `0.1.0`(ed2e22f)과 이미지 `localhost/longterm7:0.1.0`이 같은 버전이다. 오프라인 모드를 배포하기 직전의 DB 백업은 `~/LongTerm7-backups/before-offline-0.1.0-20261104.dump`에 있다. 이 파일은 이름이 달라서 매일 백업을 정리할 때 지워지지 않는다.

DB도 같이 되돌려야 한다. 그 뒤 버전이 `Submissions`에 `ClientId` 열(NOT NULL, 기본값 0000…)과 `(UserId, ClientId)` 고유 인덱스를 더했기 때문이다. 0.1.0은 이 열을 쓰지 않으므로, 그대로 두면 사용자마다 두 번째 제출부터 고유 인덱스에 걸려 저장되지 않는다. 아래 SQL은 마이그레이션의 Down과 같고, 배포 뒤에 쌓인 제출은 남긴다. 운영 DB 복사본에서 되돌린 뒤 0.1.0으로 제출하고, 다시 새 버전을 올려 마이그레이션이 다시 적용되는 것까지 확인했다 (2026-11-04).

```bash
podman compose stop app
podman compose exec -T db psql -U longterm7 -d longterm7 -v ON_ERROR_STOP=1 <<'SQL'
BEGIN;
DROP INDEX "IX_Submissions_UserId_ClientId";
ALTER TABLE "Submissions" DROP COLUMN "ClientId";
CREATE INDEX "IX_Submissions_UserId" ON "Submissions" ("UserId");
DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261103172343_SubmissionClientId';
COMMIT;
SQL
podman tag localhost/longterm7:0.1.0 localhost/longterm7:latest
git checkout 0.1.0                          # 나중에 --build 해도 0.1.0이 빌드되게
podman compose up -d --force-recreate app
```

배포 뒤 기록을 버려도 되면 SQL 대신 위 백업을 되돌려도 된다 (`scripts/home.sh` 맨 위 주석의 `pg_restore --clean`). 다시 새 버전으로 갈 때는 브랜치로 돌아와 `podman compose up -d --build`를 하면 마이그레이션이 다시 적용된다.

이미 새 버전을 연 브라우저에는 서비스 워커가 남는다. 네트워크 우선이라 온라인이면 서버의 0.1.0을 받는다. 오프라인일 때만 받아 둔 새 버전이 열리고, 그 제출은 0.1.0 서버에 `/api/sync`가 없어서 저장되지 않는다.

### 확인한 것

- `.env`의 `COMPOSE_FILE`로 override가 적용된다. 개발용 로그인이 꺼지고, 앱 포트가 열리지 않고, 필요한 값이 없으면 시작하지 않는다.
- Tailscale 소스(`ipn/ipnlocal/serve.go`)에서 Funnel 프록시가 `Host`를 그대로 두고 `X-Forwarded-Proto: https`와 `X-Forwarded-Host`를 붙이며, 백엔드에는 시스템 네트워크로 접속하는 것(그래서 `app:8080`이 된다)을 확인했다.
- serve.json이 `configs`로 컨테이너의 `/config/serve.json`에 들어가고 `${TS_CERT_DOMAIN}`이 그대로 남는다 (컨테이너가 기기 주소로 바꾼다).
- 따로 띄운 시험용 스택에서, tailscale 이미지 컨테이너가 Funnel과 같은 헤더(`Host: <공개 주소>`, `X-Forwarded-Proto: https`)로 compose 네트워크의 `app:8080`에 요청을 보냈다.
  - Google 로그인만 켜져 있고 개발용 로그인은 404다.
  - Google로 보내는 `redirect_uri`가 `https://<공개 주소>/signin-oidc`다. 서버 테스트(`GoogleOidcTests`)도 같은 것을 확인한다.
- `home.sh move-user`: 목록, 미리 보기, 없는 사용자, 이메일이 겹치는 사용자, 같은 사용자, 코스 이름 충돌(전체 취소), 실제 이동. `home.sh backup`으로 만든 파일을 `pg_restore`로 되돌렸고, 오래된 백업이 지워진다.
- LaunchAgent plist가 `plutil -lint`를 통과한다.
- 아직 안 한 것: 실제 Funnel 연결과 실제 Google 로그인. 사용자의 Tailscale과 Google 계정이 필요해서 wizard를 실행할 때 확인한다. Google이 `ts.net` 주소를 redirect URI로 받는지도 그때 확인한다 (`ts.net`은 public suffix list에 있어서 받아야 한다).

## 다른 곳에 올릴 때 (참고)

### Cloud Run + 무료 Postgres (Neon / Supabase)

Cloud Run은 디스크가 휘발성이라서 SQLite 파일을 둘 수 없다. 외부 Postgres를 쓴다.

```bash
# 1. Postgres를 만들고 연결 문자열을 받는다 (Neon 또는 Supabase 대시보드).
# 2. 이미지를 빌드해서 올린다 (Artifact Registry).
gcloud builds submit --tag REGION-docker.pkg.dev/PROJECT/longterm7/app
# 3. 배포한다.
gcloud run deploy longterm7 \
  --image REGION-docker.pkg.dev/PROJECT/longterm7/app \
  --region REGION --allow-unauthenticated \
  --set-env-vars Database__Provider=Postgres,Auth__Google__ClientId=... \
  --set-secrets ConnectionStrings__Default=lt7-db:latest,Auth__Google__ClientSecret=lt7-google-secret:latest
```

- 컨테이너가 0개로 줄었다가 다시 뜨면 첫 요청이 몇 초 걸린다 (cold start).
- 무료 등급의 범위와 수치는 배포 전에 각 서비스 문서에서 확인한다.

### VM 하나 + SQLite

Oracle Cloud Always Free, 집 서버, 작은 VPS처럼 디스크가 남는 곳이면 된다.

```bash
docker build --platform linux/amd64 -t longterm7 .
docker run -d --name longterm7 -p 8080:8080 \
  -v longterm7-data:/data \
  -e Auth__Google__ClientId=... -e Auth__Google__ClientSecret=... \
  longterm7
```

앞단에 HTTPS를 붙인다 (Caddy, Cloudflare Tunnel 등). 백업은 볼륨 안의 `longterm7.db` 파일을 복사하면 된다.

### Cloudflare Containers

Workers Paid 플랜이 필요하다. 이 경우 Worker 하나가 요청을 컨테이너로 넘긴다. DB는 외부 Postgres를 쓴다. D1은 EF Core provider가 없어서 지원하지 않는다.

## Postgres 마이그레이션

SQLite와 Postgres는 마이그레이션을 따로 둔다 (`Data/Migrations/Sqlite`, `Data/Migrations/Postgres`). 모델을 바꾸면 둘 다 만든다.

```bash
dotnet ef migrations add <이름> -p src/LongTerm7.Server --context SqliteAppDbContext -o Data/Migrations/Sqlite
dotnet ef migrations add <이름> -p src/LongTerm7.Server --context PostgresAppDbContext -o Data/Migrations/Postgres
```

Postgres 경로는 `compose.yaml`의 Postgres 17 컨테이너로 확인했다. 확인한 것은 다음과 같다.

- 시작할 때 마이그레이션이 적용된다.
- 브라우저 E2E(`tests/e2e/run.mjs`, `E2E_EMAIL`로 새 사용자)가 모두 통과한다.
- 앱 컨테이너를 재시작하거나 `down`/`up`으로 다시 만들어도 데이터와 로그인이 남는다.
- 이름을 바꾸는 `CourseDayCard` 마이그레이션을 기존 데이터(코스 6개, 카드 41장, 제출 68개)에 적용해도 행 수와 연결이 그대로다. 적용한 DB의 스키마는 새 DB와 같다(`pg_dump -s` 비교). Down으로 되돌렸다가 다시 올려도 된다.

새 DB에 처음 뜰 때 `__EFMigrationsHistory` 조회 실패 로그가 한 번 나온다. 테이블이 아직 없어서 나는 EF Core의 정상 동작이다.

# 배포

운영은 집 서버(항상 켜 둔 Mac)에서 Podman으로 서버와 Postgres를 돌리고 Cloudflare Tunnel로 공개한다 (2026-10-19 결정, docs/design.md D6). 앱은 다음 두 가지만 있으면 어디서나 돈다.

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
- Google 로그인을 쓰려면 `scripts/setup-wizard.sh`로 `.env`를 만든다. compose가 같은 폴더의 `.env`에서 `Auth__Google__ClientId`와 `Auth__Google__ClientSecret`을 읽는다. Google 클라이언트의 redirect URI에 `http://localhost:8080/signin-oidc`를 추가한다.
- DB 비밀번호는 `LT7_DB_PASSWORD`로 바꾼다 (기본 `longterm7`, 로컬 전용).
- 백업: `podman compose exec db pg_dump -U longterm7 longterm7 > backup.sql`

## 운영: 집 서버(Mac) + Cloudflare Tunnel

2026-10-19에 정했다 (docs/design.md D6). 항상 켜 둔 Mac에서 `compose.yaml`의 컨테이너를 그대로 돌리고, Cloudflare Tunnel로 `https://<내 도메인>`에 공개한다. 누구나 Google 계정으로 가입할 수 있다.

```
브라우저 ──HTTPS──▶ Cloudflare ◀──터널── cloudflared ──http──▶ app:8080 ──▶ db
                                        └────── Mac의 Podman (compose) ──────┘
```

- 공유기 포트를 열지 않고 고정 IP도 필요 없다. cloudflared가 Cloudflare 쪽으로 먼저 연결한다.
- HTTPS 인증서는 Cloudflare가 맡는다. 앱까지는 compose 네트워크 안의 http다.
- 비용: 터널은 무료다. DNS가 Cloudflare에 있는 도메인만 있으면 된다.
- DB는 같은 Mac의 Postgres 컨테이너다. Cloudflare D1은 EF Core provider가 없어서 쓰지 않는다 (D7).

### 처음 설정

```bash
./scripts/home-server-wizard.sh
```

wizard가 8단계로 안내한다.

1. podman, Podman VM, Docker Compose 2.24 이상을 확인한다.
2. Google OAuth Client ID와 secret을 `.env`에 넣는다.
3. Cloudflare 대시보드(Networking → Tunnels)에서 터널을 만들고 토큰을 `.env`에 넣는다.
4. `.env`에 `COMPOSE_FILE=compose.yaml:compose.home.yaml`을 쓰고 컨테이너를 다시 만든다.
5. 터널에 공개 주소(Published application, Service URL `http://app:8080`)를 붙이고 Always Use HTTPS를 켠다 (SSL/TLS 암호화 모드가 Off면 이 설정이 보이지 않는다). `https://<주소>/healthz`를 확인한다.
6. Google 클라이언트에 `https://<주소>/signin-oidc`를 넣고, 앱을 Testing에서 In production으로 게시한다.
7. Google로 한 번 로그인한 뒤 개발용 로그인 사용자의 데이터를 옮긴다 (아래 "기존 데이터").
8. LaunchAgent(자동 시작, 매일 백업)를 설치하고 잠자기와 재시동 설정을 안내한다.

`.env`는 git에 올리지 않는다 (`.gitignore`). 터널 토큰과 Google secret이 들어 있다.

### compose.home.yaml이 바꾸는 것

`compose.yaml` 위에 겹쳐 쓰는 파일이다. 프로젝트 이름이 같아서 `pgdata` 볼륨을 그대로 쓴다.

- 개발용 로그인을 `.env` 값과 상관없이 끈다.
- Google Client ID, secret, 터널 토큰이 없으면 compose가 시작하지 않는다.
- 앱 포트(`127.0.0.1:8080`)를 열지 않는다 (`ports: !reset []`, Docker Compose 2.24 이상). 서버가 `X-Forwarded-*`를 믿으므로 cloudflared를 거치지 않는 입구를 두지 않는다.
- `cloudflared` 컨테이너를 더한다. 토큰은 명령줄이 아니라 `TUNNEL_TOKEN` 환경 변수로 넘긴다.

`.env`의 `COMPOSE_FILE` 덕분에 그 뒤로는 `podman compose up -d`, `podman compose logs -f`만 쓰면 된다.

### 기존 데이터

- 이 Mac에서 쓰던 데이터는 그대로 쓴다. 같은 `pgdata` 볼륨이다.
- 다른 Mac으로 옮길 때는 원래 Mac에서 `scripts/backup-db.sh`로 백업하고, 새 Mac에서 wizard 4단계까지 마친 뒤 되돌린다.

  ```bash
  podman compose exec -T db pg_restore -U longterm7 -d longterm7 --clean --if-exists < longterm7-….dump
  ```

- 개발용 로그인으로 쌓은 데이터를 Google 계정으로 옮긴다. Google로 로그인하면 새 사용자가 생기고, 그동안의 코스와 제출 기록은 개발용 로그인 사용자(`dev:`)에 남아 있다. Google로 한 번 로그인한 뒤 실행한다.

  ```bash
  scripts/move-user-data.sh --list                          # 사용자와 데이터 수
  scripts/move-user-data.sh dev@example.com me@gmail.com    # 무엇이 옮겨질지 보기만 한다
  scripts/move-user-data.sh dev@example.com me@gmail.com --apply
  ```

  - `--apply`는 먼저 백업하고 한 트랜잭션으로 옮긴다. 시간대와 하루 시작 시각 설정도 복사한다.
  - 받는 사용자에게 같은 이름의 코스가 있으면 아무것도 바꾸지 않고 멈춘다.

### 백업

- `scripts/backup-db.sh`가 `pg_dump`(custom 형식) 파일을 `~/LongTerm7-backups`에 만든다. 최근 14개만 남긴다 (`LT7_BACKUP_DIR`, `LT7_BACKUP_KEEP`로 바꾼다).
- LaunchAgent가 매일 04:30에 부른다. 그 시각에 잠들어 있었으면 깨어날 때 돈다.
- 백업 폴더는 다른 디스크나 클라우드 동기화 폴더에 두는 편이 안전하다.

### 상시 실행

- `scripts/home-launch-agents.sh install`이 LaunchAgent 두 개를 설치한다 (`uninstall`로 지운다). 로그는 `~/Library/Logs/com.longterm7.*.log`에 남는다.
  - `com.longterm7.up`: 로그인할 때 `scripts/home-up.sh`를 부른다 (Podman VM 시작 → `podman compose up -d`).
  - `com.longterm7.backup`: 매일 04:30에 `scripts/backup-db.sh`를 부른다.
- 시스템 설정
  - Energy에서 "Prevent automatic sleeping when the display is off"와 "Start up automatically after a power failure"를 켠다.
  - Users & Groups에서 "Automatically log in as"를 정해야 재시동 뒤에도 LaunchAgent가 돈다. FileVault가 켜져 있으면 자동 로그인이 안 되므로 정전 뒤에는 직접 로그인해야 한다.

### 운영 명령

```bash
git pull && podman compose up -d --build   # 새 버전 배포 (시작할 때 마이그레이션 적용)
podman compose logs -f app cloudflared      # 로그
podman compose ps                           # 상태
```

로컬 모드로 되돌리기: `.env`에서 `COMPOSE_FILE` 줄을 지우고 `podman compose up -d --remove-orphans`를 실행한다. cloudflared가 빠지고 `http://localhost:8080`과 개발용 로그인이 돌아온다. 데이터는 그대로다.

누구나 가입할 수 있다. 악용이 보이면 Cloudflare의 WAF나 Rate limiting 규칙을 그 주소에 건다.

### 확인한 것

- `.env`의 `COMPOSE_FILE`로 override가 적용된다. 개발용 로그인이 꺼지고, 앱 포트가 열리지 않고, 필요한 값이 없으면 시작하지 않는다.
- 따로 띄운 시험용 스택에서 cloudflared와 같은 요청(`Host: <공개 주소>`, `X-Forwarded-Proto: https`)을 compose 네트워크 안에서 앱에 보냈다.
  - Google 로그인만 켜져 있고 개발용 로그인은 404다.
  - Google로 보내는 `redirect_uri`가 `https://<공개 주소>/signin-oidc`다. 서버 테스트(`GoogleOidcTests`)도 같은 것을 확인한다.
- `move-user-data.sh`: 목록, 미리 보기, 없는 사용자, 이메일이 겹치는 사용자, 같은 사용자, 코스 이름 충돌(전체 취소), 실제 이동. `backup-db.sh`로 만든 파일을 `pg_restore`로 되돌렸다.
- LaunchAgent plist가 `plutil -lint`를 통과한다.
- 아직 안 한 것: 실제 터널 연결과 실제 Google 로그인. 사용자의 Cloudflare와 Google 계정이 필요해서 wizard를 실행할 때 확인한다.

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

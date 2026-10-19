#!/usr/bin/env bash
# 집 서버(Mac)용 LaunchAgent 두 개를 설치하거나 지운다.
#   com.longterm7.up      로그인할 때 scripts/home-up.sh (Podman VM과 컨테이너 시작)
#   com.longterm7.backup  매일 04:30에 scripts/backup-db.sh (그 시각에 잠들어 있었으면 깨어날 때)
#   scripts/home-launch-agents.sh install
#   scripts/home-launch-agents.sh uninstall
# 로그는 ~/Library/Logs/com.longterm7.*.log에 남는다.
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
agents="$HOME/Library/LaunchAgents"
domain="gui/$(id -u)"
labels=(com.longterm7.up com.longterm7.backup)

# LaunchAgent는 셸의 PATH를 물려받지 않는다. podman과 compose 도구가 있는 폴더를 넣는다.
path="$(dirname "$(command -v podman)")"
if command -v docker-compose >/dev/null 2>&1; then path+=":$(dirname "$(command -v docker-compose)")"; fi
path+=":/usr/bin:/bin:/usr/sbin:/sbin"

plist() {
  local label="$1" script="$2" when="$3"
  cat <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>$label</string>
  <key>ProgramArguments</key>
  <array><string>/bin/bash</string><string>$repo/scripts/$script</string></array>
  <key>EnvironmentVariables</key>
  <dict><key>PATH</key><string>$path</string></dict>
  $when
  <key>StandardOutPath</key><string>$HOME/Library/Logs/$label.log</string>
  <key>StandardErrorPath</key><string>$HOME/Library/Logs/$label.log</string>
</dict>
</plist>
EOF
}

uninstall() {
  for label in "${labels[@]}"; do
    launchctl bootout "$domain/$label" 2>/dev/null || true
    rm -f "$agents/$label.plist"
  done
}

case "${1:-}" in
  install)
    uninstall
    mkdir -p "$agents"
    plist com.longterm7.up home-up.sh '<key>RunAtLoad</key><true/>' > "$agents/com.longterm7.up.plist"
    plist com.longterm7.backup backup-db.sh \
      '<key>StartCalendarInterval</key><dict><key>Hour</key><integer>4</integer><key>Minute</key><integer>30</integer></dict>' \
      > "$agents/com.longterm7.backup.plist"
    for label in "${labels[@]}"; do
      plutil -lint -s "$agents/$label.plist"
      launchctl bootstrap "$domain" "$agents/$label.plist"
      echo "설치: $agents/$label.plist"
    done
    ;;
  uninstall)
    uninstall
    echo "지웠습니다: ${labels[*]}"
    ;;
  *)
    sed -n '2,7p' "$0" | sed 's/^# \{0,1\}//'
    exit 2
    ;;
esac

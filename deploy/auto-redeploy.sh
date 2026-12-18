#!/usr/bin/env bash
set -euo pipefail

if [[ "${ANIMALDATABASE_AUTO_REDEPLOY_SELF_COPY:-0}" != 1 ]]; then
  self_copy=$(mktemp /tmp/adb-auto-redeploy.XXXXXX.sh)
  trap 'rm -f -- "$self_copy"' EXIT
  cp -- "$0" "$self_copy"
  if ANIMALDATABASE_AUTO_REDEPLOY_SELF_COPY=1 bash "$self_copy" "$@"; then
    exit 0
  else
    result=$?
    exit "$result"
  fi
fi

deploy_root=${ANIMALDATABASE_DEPLOY_ROOT:-/opt/animaldatabase}
state_dir=${ANIMALDATABASE_AUTO_REDEPLOY_DIR:-/opt/animaldatabase/auto-redeploy}
server_repo=AnimalDatabase_Server
ui_repo=AnimalDatabase_UI
dino_repo=AnimalDatabaseDinosaurSection
game_repo=AnimalDatabase_Game_UI
last_attempted="$state_dir/last-attempted-shas"
last_deployed="$state_dir/last-deployed-shas"
log_file="$state_dir/auto-redeploy.log"

mkdir -p -- "$state_dir"
work_dir=$(mktemp -d)
trap 'rm -rf -- "$work_dir"' EXIT

trim_log() {
  local count
  count=$(wc -l < "$log_file")
  if ((count > 2000)); then
    tail -n 2000 "$log_file" > "$work_dir/auto-redeploy.log"
    mv "$work_dir/auto-redeploy.log" "$log_file"
  fi
}

log_line() {
  local line message
  message=${*//$'\n'/ }
  message=${message//$'\r'/ }
  line="$(date -u '+%Y-%m-%dT%H:%M:%SZ') $message"
  printf '%s\n' "$line" | tee -a "$log_file"
  trim_log
}

log_quiet() {
  printf '%s %s\n' "$(date -u '+%Y-%m-%dT%H:%M:%SZ')" "$*" >> "$log_file"
  trim_log
}

snapshot="$work_dir/last-attempted-shas"
failed=0
for repo in "$server_repo" "$ui_repo" "$dino_repo" "$game_repo"; do
  output=
  if ! output=$(GIT_TERMINAL_PROMPT=0 timeout 60 git ls-remote \
    "https://github.com/Hypnos20011/$repo.git" refs/heads/master 2>&1); then
    log_line "AUTO-DEPLOY CHECK FAILED: git ls-remote for $repo failed: $output"
    failed=1
    continue
  fi
  sha=$(awk '$2 == "refs/heads/master" { print $1; exit }' <<< "$output")
  if [[ ! "$sha" =~ ^[[:xdigit:]]{40,64}$ ]]; then
    log_line "AUTO-DEPLOY CHECK FAILED: no master SHA returned for $repo"
    failed=1
    continue
  fi
  printf '%s %s\n' "$repo" "$sha" >> "$snapshot"
done

if ((failed)); then
  exit 1
fi

if [[ -f "$last_attempted" ]] && cmp -s "$snapshot" "$last_attempted"; then
  log_quiet 'No master changes; no deployment needed.'
  exit 0
fi

previous_exists=0
if [[ -f "$last_attempted" ]]; then
  previous_exists=1
  cp -- "$last_attempted" "$work_dir/previous-last-attempted-shas"
fi

write_state() {
  local source=$1 destination=$2 temporary
  temporary=$(mktemp "$state_dir/.${destination##*/}.XXXXXX")
  cp -- "$source" "$temporary"
  mv -f -- "$temporary" "$destination"
}

write_state "$snapshot" "$last_attempted"
shas=$(paste -sd ' ' "$snapshot")
log_line "AUTO-DEPLOY starting: $shas"
deployment_output="$work_dir/redeploy-output"
if bash "$deploy_root/$server_repo/deploy/redeploy.sh" --dir "$deploy_root" --no-wait > "$deployment_output" 2>&1; then
  result=0
else
  result=$?
fi
while IFS= read -r line || [[ -n "$line" ]]; do
  log_line "$line"
done < "$deployment_output"

if ((result == 75)); then
  if ((previous_exists)); then
    write_state "$work_dir/previous-last-attempted-shas" "$last_attempted"
  else
    rm -f -- "$last_attempted"
  fi
  log_line 'AUTO-DEPLOY deferred: another deployment holds the lock; the next timer tick will try again.'
  exit 0
fi

if ((result == 0)); then
  write_state "$snapshot" "$last_deployed"
  log_line "AUTO-DEPLOY succeeded: $shas"
  exit 0
fi

log_line "AUTO-DEPLOY FAILED (exit $result): $shas; it will try again only when master changes in one of the repos or when a manual retry is done."
exit "$result"
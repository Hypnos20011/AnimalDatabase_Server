#!/usr/bin/env bash
set -euo pipefail

usage() {
  printf '%s\n' \
    'Usage: redeploy.sh [options]' \
    '  --ref <ref>          Use this ref for all four repositories (default: master)' \
    '  --server-ref <ref>   Override the server repository ref' \
    '  --ui-ref <ref>       Override the UI repository ref' \
    '  --dino-ref <ref>     Override the dinosaur UI repository ref' \
    '  --game-ref <ref>     Override the game UI repository ref' \
    '  --skip-backup        Do not take a backup before swapping folders' \
    '  --schema <path>      Copy this server-side schema file into the new server repo' \
    '  --dir <path>         Deploy root (default: /opt/animaldatabase)' \
    '  --no-wait            Exit 75 if another redeploy holds the lock' \
    '  --help               Show this help'
}

fail_usage() {
  printf 'redeploy: %s\n' "$1" >&2
  usage >&2
  exit 2
}

ref=master
server_ref=
ui_ref=
dino_ref=
game_ref=
schema=
deploy_dir=/opt/animaldatabase
skip_backup=0
no_wait=0
original_args=("$@")

while (($#)); do
  case "$1" in
    --ref|--server-ref|--ui-ref|--dino-ref|--game-ref|--schema|--dir)
      (($# >= 2)) && [[ -n "$2" && "$2" != --* ]] || fail_usage "missing value for $1"
      option=$1
      value=$2
      case "$option" in
        --ref) ref=$value ;;
        --server-ref) server_ref=$value ;;
        --ui-ref) ui_ref=$value ;;
        --dino-ref) dino_ref=$value ;;
        --game-ref) game_ref=$value ;;
        --schema) schema=$value ;;
        --dir) deploy_dir=$value ;;
      esac
      shift 2
      ;;
    --skip-backup) skip_backup=1; shift ;;
    --no-wait) no_wait=1; shift ;;
    --help) usage; exit 0 ;;
    *) fail_usage "unknown option: $1" ;;
  esac
done

server_ref=${server_ref:-$ref}
ui_ref=${ui_ref:-$ref}
dino_ref=${dino_ref:-$ref}
game_ref=${game_ref:-$ref}

validate_ref() {
  local value=$1 part
  local -a parts
  if [[ ! "$value" =~ ^[A-Za-z0-9._/-]+$ || "$value" == -* || "$value" == */ || "$value" == *//* ]]; then
    fail_usage "ref contains characters unsafe for a URL path: $value"
  fi
  IFS=/ read -r -a parts <<< "$value"
  for part in "${parts[@]}"; do
    [[ "$part" != . && "$part" != .. ]] || fail_usage "invalid ref path: $value"
  done
}

validate_ref "$server_ref"
validate_ref "$ui_ref"
validate_ref "$dino_ref"
validate_ref "$game_ref"

if [[ -n "$schema" && ! -f "$schema" ]]; then
  printf 'redeploy: schema file not found: %s\n' "$schema" >&2
  exit 2
fi

lock_dir=${ANIMALDATABASE_AUTO_REDEPLOY_DIR:-/opt/animaldatabase/auto-redeploy}
mkdir -p -- "$lock_dir"
exec 9>"$lock_dir/redeploy.lock"
if ((no_wait)); then
  if ! flock -n 9; then
    printf 'redeploy: another deployment holds the lock\n' >&2
    exit 75
  fi
else
  flock 9
fi

if [[ "${ANIMALDATABASE_REDEPLOY_SELF_COPY:-0}" != 1 ]]; then
  self_copy=$(mktemp /tmp/adb-redeploy.XXXXXX.sh)
  trap 'rm -f -- "$self_copy"' EXIT
  cp -- "$0" "$self_copy"
  if ANIMALDATABASE_REDEPLOY_SELF_COPY=1 bash "$self_copy" "${original_args[@]}" 9>&9; then
    exit 0
  else
    result=$?
    exit "$result"
  fi
fi

work_dir=$(mktemp -d)
trap 'rm -rf -- "$work_dir"' EXIT

download_repo() {
  local repo=$1 archive=$2 destination=$3 ref_value=$4 url commit output candidate
  url="https://github.com/Hypnos20011/$repo/archive/$ref_value.tar.gz"
  commit=$ref_value
  if [[ ! "$ref_value" =~ ^[[:xdigit:]]{40}([[:xdigit:]]{24})?$ ]]; then
    if output=$(GIT_TERMINAL_PROMPT=0 timeout 30 git ls-remote \
      "https://github.com/Hypnos20011/$repo.git" \
      "refs/heads/$ref_value" "refs/tags/$ref_value" "refs/tags/$ref_value^{}" 2>/dev/null); then
      candidate=$(awk -v branch="refs/heads/$ref_value" -v tag="refs/tags/$ref_value" \
        -v peeled="refs/tags/$ref_value^{}" '$2 == peeled { print $1; found = 1; exit } $2 == branch || $2 == tag { candidate = $1 } END { if (!found && candidate != "") print candidate }' <<< "$output")
      [[ -z "$candidate" ]] || commit=$candidate
    else
      commit=unavailable
    fi
  fi
  printf 'Fetching %s ref=%s commit=%s\n' "$repo" "$ref_value" "$commit"
  curl -fsSL --connect-timeout 15 --max-time 300 "$url" -o "$work_dir/$archive"
  tar -tzf "$work_dir/$archive" >/dev/null
  mkdir -- "$work_dir/$destination"
  tar -xzf "$work_dir/$archive" --strip-components=1 -C "$work_dir/$destination"
  [[ -n "$(find "$work_dir/$destination" -mindepth 1 -maxdepth 1 -print -quit)" ]] || {
    printf 'redeploy: archive for %s is empty\n' "$repo" >&2
    return 1
  }
}

download_repo AnimalDatabase_Server server.tar.gz AnimalDatabase_Server "$server_ref"
download_repo AnimalDatabase_UI ui.tar.gz AnimalDatabase_UI "$ui_ref"
download_repo AnimalDatabaseDinosaurSection dino.tar.gz AnimalDatabaseDinosaurSection "$dino_ref"
download_repo AnimalDatabase_Game_UI game.tar.gz AnimalDatabase_Game_UI "$game_ref"

if [[ ! -f "$deploy_dir/AnimalDatabase_Server/deploy/.env" ]]; then
  printf 'Missing %s/AnimalDatabase_Server/deploy/.env\n' "$deploy_dir" >&2
  exit 1
fi

if ((!skip_backup)) && docker compose -f "$deploy_dir/AnimalDatabase_Server/deploy/docker-compose.yml" \
  ps --status running --services 2>/dev/null | grep -qx backup; then
  (cd "$deploy_dir/AnimalDatabase_Server/deploy" && docker compose exec -T backup bash /usr/local/bin/backup.sh now)
fi

rm -rf -- "$deploy_dir/AnimalDatabase_Server.new" "$deploy_dir/AnimalDatabase_UI.new" \
  "$deploy_dir/AnimalDatabaseDinosaurSection.new" "$deploy_dir/AnimalDatabase_Game_UI.new"
mkdir -- "$deploy_dir/AnimalDatabase_Server.new" "$deploy_dir/AnimalDatabase_UI.new" \
  "$deploy_dir/AnimalDatabaseDinosaurSection.new" "$deploy_dir/AnimalDatabase_Game_UI.new"
cp -a "$work_dir/AnimalDatabase_Server/." "$deploy_dir/AnimalDatabase_Server.new/"
cp -a "$work_dir/AnimalDatabase_UI/." "$deploy_dir/AnimalDatabase_UI.new/"
cp -a "$work_dir/AnimalDatabaseDinosaurSection/." "$deploy_dir/AnimalDatabaseDinosaurSection.new/"
cp -a "$work_dir/AnimalDatabase_Game_UI/." "$deploy_dir/AnimalDatabase_Game_UI.new/"
cp -p "$deploy_dir/AnimalDatabase_Server/deploy/.env" "$deploy_dir/AnimalDatabase_Server.new/deploy/.env"
if [[ -n "$schema" ]]; then
  cp -- "$schema" "$deploy_dir/AnimalDatabase_Server.new/deploy/schema.sql"
fi

rm -rf -- "$deploy_dir/AnimalDatabase_Server.old" "$deploy_dir/AnimalDatabase_UI.old" \
  "$deploy_dir/AnimalDatabaseDinosaurSection.old" "$deploy_dir/AnimalDatabase_Game_UI.old"
mv "$deploy_dir/AnimalDatabase_Server" "$deploy_dir/AnimalDatabase_Server.old"
if [[ -d "$deploy_dir/AnimalDatabase_UI" ]]; then
  mv "$deploy_dir/AnimalDatabase_UI" "$deploy_dir/AnimalDatabase_UI.old"
fi
if [[ -d "$deploy_dir/AnimalDatabaseDinosaurSection" ]]; then
  mv "$deploy_dir/AnimalDatabaseDinosaurSection" "$deploy_dir/AnimalDatabaseDinosaurSection.old"
fi
if [[ -d "$deploy_dir/AnimalDatabase_Game_UI" ]]; then
  mv "$deploy_dir/AnimalDatabase_Game_UI" "$deploy_dir/AnimalDatabase_Game_UI.old"
fi
mv "$deploy_dir/AnimalDatabase_Server.new" "$deploy_dir/AnimalDatabase_Server"
mv "$deploy_dir/AnimalDatabase_UI.new" "$deploy_dir/AnimalDatabase_UI"
mv "$deploy_dir/AnimalDatabaseDinosaurSection.new" "$deploy_dir/AnimalDatabaseDinosaurSection"
mv "$deploy_dir/AnimalDatabase_Game_UI.new" "$deploy_dir/AnimalDatabase_Game_UI"

cd "$deploy_dir/AnimalDatabase_Server/deploy"
docker compose up -d --build
docker compose up -d --no-deps --force-recreate api
docker image prune -f >/dev/null
docker compose ps
domain=$(grep -m1 '^DOMAIN=' .env | cut -d= -f2-)

check_url() {
  local path=$1 attempt code
  for attempt in 1 2 3 4 5 6 7 8 9 10 11 12; do
    code=$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 \
      --resolve "$domain:443:127.0.0.1" "https://$domain$path" || true)
    if [[ "$code" == 200 ]]; then
      if [[ "$path" == /api/extinct || "$path" == /extinct/ || "$path" == /game/ ]]; then
        printf 'Deploy check OK: %s answered HTTP %s (lock off)\n' "$path" "$code"
      else
        printf 'Deploy check OK: %s\n' "$path"
      fi
      return 0
    fi
    if [[ "$code" == 401 && ( "$path" == /api/extinct || "$path" == /extinct/ || "$path" == /game/ ) ]]; then
      printf 'Deploy check OK: %s answered HTTP %s (admin-only lock enabled)\n' "$path" "$code"
      return 0
    fi
    sleep 5
  done
  printf 'DEPLOY CHECK FAILED: %s answered HTTP %s\n' "$path" "$code" >&2
  return 1
}

check_url /
check_url /api/animals
check_url /extinct/
check_url /game/
check_url /api/extinct
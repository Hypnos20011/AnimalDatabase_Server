param(
    [string]$Server = 'deploy@49.12.226.169',
    [string]$RemoteDir = '/opt/animaldatabase',
    [string]$ApiRepo = (Split-Path $PSScriptRoot -Parent),
    [string]$UiRepo = 'D:\AnimalDatabaseProject',
    [string]$DinoRepo = 'D:\AnimalDatabaseDinosaur',
    [string]$Ref = 'master',
    [string]$Schema,
    [switch]$SkipBackup
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $DinoRepo -PathType Container)) {
    throw "Dinosaur UI folder was not found: $DinoRepo"
}

function Invoke-Native([string]$File, [string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File failed with exit code $LASTEXITCODE" }
}

$work = Join-Path $env:TEMP ('adb-redeploy-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $apiTar = Join-Path $work 'server.tar.gz'
    $uiTar = Join-Path $work 'ui.tar.gz'
    $dinoTar = Join-Path $work 'dino.tar.gz'
    Invoke-Native git @('-c', "safe.directory=$($ApiRepo -replace '\\', '/')", '-C', $ApiRepo, 'archive', '--format=tar.gz', '-o', $apiTar, $Ref)
    Invoke-Native git @('-c', "safe.directory=$($UiRepo -replace '\\', '/')", '-C', $UiRepo, 'archive', '--format=tar.gz', '-o', $uiTar, $Ref)
    Invoke-Native git @('-c', "safe.directory=$($DinoRepo -replace '\\', '/')", '-C', $DinoRepo, 'archive', '--format=tar.gz', '-o', $dinoTar, $Ref)

    $uploads = @($apiTar, $uiTar, $dinoTar)
    if ($Schema) {
        $schemaCopy = Join-Path $work 'schema.sql'
        Copy-Item $Schema $schemaCopy
        $uploads += $schemaCopy
    }
    Invoke-Native scp (@('-q', '-o', 'BatchMode=yes') + $uploads + "${Server}:/tmp/")

    $backup = if ($SkipBackup) { '0' } else { '1' }
    $schemaFlag = if ($Schema) { '1' } else { '0' }
    $remote = @"
set -euo pipefail
cd '$RemoteDir'
test -f AnimalDatabase_Server/deploy/.env || { echo 'Missing AnimalDatabase_Server/deploy/.env on the server' >&2; exit 1; }
if [ '$backup' = '1' ] && docker compose -f AnimalDatabase_Server/deploy/docker-compose.yml ps --status running --services 2>/dev/null | grep -qx backup; then
  (cd AnimalDatabase_Server/deploy && docker compose exec -T backup bash /usr/local/bin/backup.sh now)
fi
rm -rf AnimalDatabase_Server.new AnimalDatabase_UI.new AnimalDatabaseDinosaurSection.new
mkdir AnimalDatabase_Server.new AnimalDatabase_UI.new AnimalDatabaseDinosaurSection.new
tar -xzf /tmp/server.tar.gz -C AnimalDatabase_Server.new
tar -xzf /tmp/ui.tar.gz -C AnimalDatabase_UI.new
tar -xzf /tmp/dino.tar.gz -C AnimalDatabaseDinosaurSection.new
cp -p AnimalDatabase_Server/deploy/.env AnimalDatabase_Server.new/deploy/.env
if [ '$schemaFlag' = '1' ]; then cp /tmp/schema.sql AnimalDatabase_Server.new/deploy/schema.sql; fi
rm -rf AnimalDatabase_Server.old AnimalDatabase_UI.old AnimalDatabaseDinosaurSection.old
mv AnimalDatabase_Server AnimalDatabase_Server.old
if [ -d AnimalDatabase_UI ]; then mv AnimalDatabase_UI AnimalDatabase_UI.old; fi
if [ -d AnimalDatabaseDinosaurSection ]; then mv AnimalDatabaseDinosaurSection AnimalDatabaseDinosaurSection.old; fi
mv AnimalDatabase_Server.new AnimalDatabase_Server
mv AnimalDatabase_UI.new AnimalDatabase_UI
mv AnimalDatabaseDinosaurSection.new AnimalDatabaseDinosaurSection
rm -f /tmp/server.tar.gz /tmp/ui.tar.gz /tmp/dino.tar.gz /tmp/schema.sql
cd AnimalDatabase_Server/deploy
docker compose up -d --build
docker compose up -d --no-deps --force-recreate api
docker image prune -f >/dev/null
docker compose ps
domain=`$(grep -m1 '^DOMAIN=' .env | cut -d= -f2-)
check_url() {
  for attempt in 1 2 3 4 5 6 7 8 9 10 11 12; do
    code=`$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 --resolve "`$domain:443:127.0.0.1" "https://`$domain`$1" || true)
    if [ "`$code" = 200 ]; then
      if [ "`$1" = /api/extinct ]; then
        echo "Deploy check OK: `$1 answered HTTP `$code (lock off)"
      else
        echo "Deploy check OK: `$1"
      fi
      return 0
    fi
    if [ "`$1" = /api/extinct ] && [ "`$code" = 401 ]; then
      echo "Deploy check OK: `$1 answered HTTP `$code (admin-only lock enabled)"
      return 0
    fi
    sleep 5
  done
  echo "DEPLOY CHECK FAILED: `$1 answered HTTP `$code" >&2
  return 1
}
check_url /
check_url /api/animals
check_url /extinct/
check_url /api/extinct
"@
    $remoteScript = Join-Path $work 'redeploy.sh'
    [IO.File]::WriteAllText($remoteScript, ($remote -replace "`r`n", "`n"))
    Invoke-Native scp @('-q', '-o', 'BatchMode=yes', $remoteScript, "${Server}:/tmp/adb-redeploy.sh")
    Invoke-Native ssh @('-o', 'BatchMode=yes', $Server, 'bash /tmp/adb-redeploy.sh; rc=$?; rm -f /tmp/adb-redeploy.sh; exit $rc')
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
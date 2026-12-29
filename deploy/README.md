# Deploying Animal Database to a Hetzner VPS

One Docker Compose stack runs the whole site on a single small server:

| Service   | Image                          | Job                                                                 |
|-----------|--------------------------------|---------------------------------------------------------------------|
| `caddy`   | `caddy:2`                      | Public entry point on ports 80/443, automatic HTTPS (Let's Encrypt) |
| `api`     | built from `deploy/Dockerfile` | ASP.NET Core API plus Angular apps from `wwwroot`, port 8080        |
| `mariadb` | `mariadb:11.8`                 | Database, only reachable from the `api` and `backup` containers     |
| `backup`  | `mariadb:11.8`                 | Nightly `mariadb-dump`, gzipped, kept for 14 days                   |

The browser only ever talks to one origin (`https://<your domain>`): Angular calls `/api/...`, which is the
same server, so no CORS is needed in production. `/api/*` and `/swagger/*` are never answered with the
site's `index.html`; unknown API paths return a 404 JSON problem response. Swagger is only available when
`ASPNETCORE_ENVIRONMENT=Development`, so it is off on the server.

## Files

```
deploy/
  Dockerfile               multi-stage build: Node 22 (Angular), .NET 10 SDK (API), aspnet:10.0 runtime, non-root
  Dockerfile.dockerignore  keeps bin/obj/tests/.git out of the build context
  docker-compose.yml       caddy + api + mariadb + backup, named volumes
  Caddyfile                site address comes from DOMAIN in .env
  .env.example             copy to .env and fill in (placeholders only, .env is git-ignored)
  schema.sql               schema + data of the local animaldatabase (no users, no grants)
  init/02-app-user.sh      first start only: creates the limited app user from .env
  backup/backup.sh         nightly dump loop used by the backup service
  redeploy.sh              server-side deploy from GitHub
  auto-redeploy.sh         checks master of the four repos and redeploys when it changes
  systemd/                 the automatic-deploy service and timer
  watchdog/                health check every 5 minutes that posts to a webhook on down/recovered (see "Watchdog")
```

### How the Angular source gets into the image

The site lives in a separate repository, so the build uses a Docker **named build context** called
`ui-src`. `docker-compose.yml` points it at `UI_SOURCE` (default `../../AnimalDatabase_UI`, i.e. the UI
repo cloned next to this one). The Dockerfile copies only `package.json`, `package-lock.json`,
`angular.json`, the `tsconfig*.json` files, `src/` and `public/` from it, runs `npm ci` and
`ng build --configuration production`, and puts `dist/AnimalDatabaseProject/browser` into `/app/wwwroot`.

The dinosaur section is a second Angular app. Compose passes it as the `dino-src` context from
`DINO_SOURCE` (default `../../AnimalDatabaseDinosaurSection`). The same files are copied, then
`ng build --configuration production --base-href /extinct/` puts
`dist/AnimalDatabaseDinosaur/browser` into `/app/wwwroot/extinct`.

Research Expeditions is built in the `game` stage from the `game-src` named context, which Compose points
at `GAME_SOURCE` (default `../../AnimalDatabase_Game_UI`). It runs
`ng build --configuration production --base-href /game/` and copies
`dist/AnimalDatabaseGameUI/browser` to `/app/wwwroot/game`. The game build must use same-origin scripts and
API calls: Caddy's CSP allows `script-src 'self'` and `connect-src 'self'`, so it must not load external
scripts or call other origins.

Expected layout on the server:

```
~/apps/AnimalDatabase_Server              (this repo; run compose from its deploy/ folder)
~/apps/AnimalDatabase_UI                  (the Angular repo)
~/apps/AnimalDatabaseDinosaurSection      (the dinosaur Angular repo)
~/apps/AnimalDatabase_Game_UI             (Research Expeditions Angular repo)
```

On a Windows PC with the repos on `D:` set `UI_SOURCE=D:/AnimalDatabaseProject` and
`DINO_SOURCE=D:/AnimalDatabaseDinosaur` instead. Set `GAME_SOURCE` to the game checkout if it is not at
`../../AnimalDatabase_Game_UI`.

### ARM64 and amd64

The Node and .NET SDK stages run on the build machine's own platform (`--platform=$BUILDPLATFORM`) and
the API is published for `$TARGETARCH`, so the same Dockerfile builds natively on a Hetzner **CAX** (ARM64)
server and on x86 machines. To build an ARM64 image on an x86 PC:
`docker buildx build --platform linux/arm64 -f deploy/Dockerfile --build-context ui-src=<ui folder> --build-context dino-src=<dino folder> --build-context game-src=<game folder> .`

### Settings the API reads

| Setting (env var form)                       | Default                                     | Meaning                                                             |
|----------------------------------------------|---------------------------------------------|---------------------------------------------------------------------|
| `ConnectionStrings__AnimalDatabase`          | (none)                                      | Built by compose from `.env`                                        |
| `Admin__ApiKey`                              | (none)                                      | `ADMIN_API_KEY` from `.env`; without it editing is disabled         |
| `Admin__TesterKey`                           | (none)                                      | Optional `TESTER_API_KEY` from `.env`; blank disables tester access |
| `Game__AdminOnly`                            | `true`                                      | `GAME_ADMIN_ONLY`; keep game files locked unless set to `false`     |
| `Extinct__AdminOnly`                         | `true`                                      | `EXTINCT_ADMIN_ONLY`; keep extinct files locked unless set to `false`|
| `Spa__Enabled` / `Spa__RootPath`             | `true` / `wwwroot`                          | Serve the Angular build if `index.html` exists there                |
| `Cors__AllowedOrigins__0`, `__1`, ...        | none (Development: `http://localhost:4200`) | Extra origins allowed to call the API                               |
| `ForwardedHeaders__KnownProxies__0`          | none (loopback is always trusted)           | Proxy IPs whose `X-Forwarded-For` is trusted                        |
| `ForwardedHeaders__KnownNetworks__0`         | none                                        | Same, as CIDR ranges                                                |
| `RateLimiting__*`                            | see appsettings                             | Per-IP limits                                                       |
| `Iucn__ApiToken` / `IUCN_API_TOKEN`          | empty                                       | Optional IUCN Red List API token; blank disables lookups            |
| `Iucn__AuthScheme` / `IUCN_AUTH_SCHEME`      | empty                                       | Set to `Bearer` only if the IUCN token check requires it            |
| `Range__Enabled`                             | `true`                                      | Enables optional range suggestions in the Wikipedia import          |
| `Range__GbifMinRecordsPerCountry`            | `5`                                         | Minimum GBIF observations for an occurrence-based country           |
| `Range__GbifMinShare`                        | `0.005`                                     | Minimum share of all counted GBIF records                           |
| `Range__*TimeoutSeconds`                     | `8` / `8` / `6`                             | GBIF / IUCN / WoRMS lookup budgets                                  |
| `Range__CacheHours`                          | `12`                                        | In-memory cache duration for live range-source data                 |
| `Anthropic__ApiKey` / `ANTHROPIC_API_KEY`    | empty                                       | Optional Claude API key; blank disables AI text drafts              |
| `Media__WorkerEnabled`                       | `false`                                     | Compose enables the single background conversion worker             |
| `Media__Provider`                            | `Local`                                     | `Local` files or S3-compatible object storage                       |
| `Media__PublicBaseUrl`                       | `/media/`                                   | Prefix used to build every returned media URL                       |
| `Media__Local__Root`                         | `/app/media`                                | Local provider object root                                          |
| `Media__S3__*`                               | empty / `true`                              | Endpoint, bucket, region, credentials, and path-style mode          |
| `Media__AllowedHosts__0` / `__1`             | Wikimedia hosts                             | Exact host allowlist for downloads                                  |
| `Media__Widths__0` .. `__3`                  | `480,960,1600,2400`                         | WebP output widths                                                  |
| `Media__Quality` / `Media__MaxDownloadBytes` | `80` / `31457280`                           | WebP quality and download cap                                       |
| `Media__MaxPixels` / `Media__MaxSide`        | `40000000` / `12000`                        | Header dimension limits                                             |
| `Media__DownloadTimeoutSeconds`              | `30`                                        | Per-download timeout                                                |
| `Media__DelayBetweenDownloadsSeconds`        | `2`                                         | Pause between Wikimedia requests                                    |
| `Media__MaxAttempts`                         | `3`                                         | Transient failure retry limit                                       |

### Admin-only game and extinct files

`Game:AdminOnly` and `Extinct:AdminOnly` both default to `true`, including when the setting is missing, so
the corresponding `/game/` and `/extinct/` files start locked. Compose maps `GAME_ADMIN_ONLY` to
`Game__AdminOnly` and `EXTINCT_ADMIN_ONLY` to `Extinct__AdminOnly`; both environment values default to
`true`. Set one to `false` in the server's `deploy/.env` and recreate the API container to make only that
section public. The existing `ExtinctAdminOnlyMiddleware` still protects `/api/extinct*` data separately.

The file gate runs before static-file serving and applies only to `/game` and `/game/*` or `/extinct` and
`/extinct/*`. While a lock is on, a valid section cookie or the admin key in `X-Admin-Key` is required;
tester keys, missing keys and invalid cookies do not grant access. Locked requests receive `401` with
`private, no-store`; a GET browser navigation accepting `text/html` to an extensionless path or directory
receives a small plain HTML message and a link to `/admin?returnUrl=%2Fgame%2F` or
`/admin?returnUrl=%2Fextinct%2F`. Other requests, including assets and HEAD, receive a short or empty
`401` response. Allowed responses while locked also use `private, no-store`; when a lock is off, normal
static-file cache headers apply. `/api`, `/media` and the main site are not gated.

The admin UI can open each section through its own access endpoint. `GET /api/game-access` and
`GET /api/extinct-access` are public, use `Cache-Control: no-store`, and report `{ "adminOnly": bool,
"allowed": bool }`; `allowed` depends only on the lock and `X-Admin-Key`, never on cookies. An admin-key
`POST` to either endpoint returns `204` and sets a signed, 30-day cookie: `animaldatabase.game-access`
with `Path=/game`, or `animaldatabase.extinct-access` with `Path=/extinct`. Both cookies are `HttpOnly`,
`Secure`, and `SameSite=Strict`; their value is an expiry and section-bound HMAC, not the key. A POST with
no or wrong key returns `401`, a tester key returns `403`, and a missing configured admin key returns
`503`. `DELETE` on either endpoint is public, returns `204`, and expires only that section's cookie.
All access-endpoint responses use `no-store`.

Caddy gets the fixed address `172.30.0.10` (`PROXY_IP`) on the `web` network, and that is the only
address the API trusts for `X-Forwarded-For`. Caddy replaces any `X-Forwarded-For` sent by the visitor,
so the rate limiter sees the real visitor IP and cannot be fooled by a forged header.

## AI text drafts

The admin-only `POST /api/ai/text-draft` endpoint uses Claude and web search to return a draft profile, a fun fact, and
cited sources. It never saves the draft or changes animal records. Set a monthly spend limit in the Claude Console
before configuring `ANTHROPIC_API_KEY`; a draft typically costs a few cents. The API key is optional and is supplied to
the container through `ANTHROPIC_API_KEY` in the server `.env`.

Cache headers for the site: `index.html` is `no-cache`; hashed Angular files (`main-XXXXXXXX.js`,
`styles-XXXXXXXX.css`, `chunk-...`) are `public, max-age=31536000, immutable`; anything else gets one hour.

## Self-hosted photos

The API keeps the original photo URL and credits unchanged. A single background worker downloads allowed HTTPS
sources, converts them to WebP variants at 480, 960, 1600 and 2400 pixels without upscaling, and stores them by
content hash. The UI can use the returned `media` and `thumbnail` fields when ready; until then the original URL
continues to work. File upload is not part of this API and was not added.

The default `Local` provider writes under `/app/media`. Compose shares `${MEDIA_HOST_PATH:-media_data}` between the
API (read-write) and Caddy (read-only at `/srv/media`); leave `MEDIA_HOST_PATH` unset to use the named volume, or
point it at a mounted host folder later. The separate `media_tmp` volume holds only download temp files. Caddy
serves `/media/*` with immutable cache headers. The `S3` provider uses the official AWS S3 SDK against a compatible
endpoint; set `MEDIA_PROVIDER=S3`, the `MEDIA_S3_*` values, and an HTTPS `MEDIA_PUBLIC_BASE_URL` for the public bucket
or CDN. Credentials are environment-only and never belong in the repository.

The worker synchronizes photo URLs from `animal_images`, handles one photo at a time, retries transient failures,
and checks ready files on later passes. If local files are removed, the next pass requeues missing variants; the
admin retry endpoint can also reset failed rows. Admins can inspect status and failures with:

```bash
curl -H "X-Admin-Key: $ADMIN_API_KEY" https://<domain>/api/admin/media
curl -X POST -H "X-Admin-Key: $ADMIN_API_KEY" https://<domain>/api/admin/media/retry-failed
```

### Moving storage later

For a Hetzner Volume, attach and mount it, stop the API and Caddy containers, copy the existing
`<h2>/<h32>-<width>.webp` files while preserving the directory layout, and chown the copy to the API container's
user. Set `MEDIA_HOST_PATH` to the mounted folder in the live `.env`, leave `MEDIA_PUBLIC_BASE_URL=/media/`, and
restart the containers. Confirm a media URL still returns 200 and `/api/admin/media` reports ready rows.

For S3-compatible storage, create a publicly readable bucket or CDN, copy all files with their current keys and
immutable WebP cache headers, then set `MEDIA_PROVIDER`, `MEDIA_S3_*`, and an HTTPS `MEDIA_PUBLIC_BASE_URL`. Restart
the API and confirm returned URLs load before deleting local files. The metadata remains keyed by source URL and
content hash, so copying the same keys does not require re-conversion or a UI change.

### Rollout checklist

Run `Database/image_media.sql` locally first and inspect `SHOW CREATE TABLE image_media;`. On the live server, take a
database backup and obtain Leo's explicit approval before applying the script; the existing API ignores this table.
Check free space with `df -h /` and `docker system df` before deploying. Leave `MEDIA_HOST_PATH` unset for the first
deployment so Compose creates the `media_data` named volume; the Caddy container is recreated to mount it read-only.
The worker backfills the existing 579 photos by itself, at a polite two-second interval, and resumes after restarts.
Watch the API logs, container memory, and `GET /api/admin/media` until pending reaches zero, then confirm the shared
volume size and a ready image URL. The current UI continues using original URLs; merge the matching 21b UI and redeploy
afterward. Rollback is the prior API image; the metadata table and volume can remain in place.

## Server setup (Ubuntu 24.04, Hetzner Cloud)

### 1. Create the server

In the Hetzner Cloud console: **Add server**

- Location: Falkenstein, Nuremberg or Helsinki (EU)
- Image: **Ubuntu 24.04**
- Type: **Shared vCPU, Arm64 (Ampere), CAX11** (2 vCPU, 4 GB RAM, 40 GB disk)
- Networking: public IPv4 and IPv6
- SSH keys: add your public key (see below). Do not use a root password.
- Optional: enable Backups (+20%) for whole-server snapshots

Create an SSH key on your PC first if you do not have one (PowerShell):

```powershell
ssh-keygen -t ed25519 -C "hetzner-animaldatabase"
Get-Content $env:USERPROFILE\.ssh\id_ed25519.pub
```

Paste the printed line into Hetzner's **SSH keys** box. Note the server's IPv4 address, e.g. `203.0.113.10`.

### 2. First login, a normal user, SSH keys only

```bash
ssh root@203.0.113.10

apt update && apt -y full-upgrade
adduser --disabled-password --gecos "" deploy
usermod -aG sudo deploy
echo "deploy ALL=(ALL) NOPASSWD:ALL" > /etc/sudoers.d/deploy
rsync --archive --chown=deploy:deploy ~/.ssh /home/deploy

cat > /etc/ssh/sshd_config.d/10-hardening.conf <<'CONF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin no
CONF
systemctl restart ssh
```

Open a **second** terminal and check `ssh deploy@203.0.113.10` works before closing the root session.

### 3. Firewall: only 22, 80 and 443

```bash
sudo ufw default deny incoming
sudo ufw default allow outgoing
sudo ufw allow 22/tcp
sudo ufw allow 80/tcp
sudo ufw allow 443/tcp
sudo ufw allow 443/udp
sudo ufw --force enable
sudo ufw status verbose
```

Docker publishes ports past ufw, which is why only Caddy publishes any; MariaDB and the API have no
published ports. Optionally also add a Hetzner Cloud Firewall with the same rules (Firewalls -> Create).

Automatic security updates:
`sudo apt -y install unattended-upgrades && sudo dpkg-reconfigure -plow unattended-upgrades`,
then allow reboots for kernel updates at a quiet hour (server clock is UTC):

```bash
printf '%s\n' 'Unattended-Upgrade::Automatic-Reboot "true";' 'Unattended-Upgrade::Automatic-Reboot-WithUsers "true";' \
  'Unattended-Upgrade::Automatic-Reboot-Time "03:30";' | sudo tee /etc/apt/apt.conf.d/52unattended-upgrades-reboot
sudo unattended-upgrade --dry-run --debug
```

Only the Ubuntu origins in `50unattended-upgrades` (release, `-security`, ESM security) are upgraded; Docker's own
repository is not in that list, so docker is never restarted by it (update it by hand). After a reboot every
compose service comes back (`restart: unless-stopped`, docker enabled at boot), and so does the watchdog timer.

### 4. Install Docker

```bash
sudo apt -y install ca-certificates curl git
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
sudo chmod a+r /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  | sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
sudo apt update
sudo apt -y install docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo usermod -aG docker deploy
```

Log out and back in, then `docker run --rm hello-world`.

### 5. Clone both repositories

Both repositories are private, so give the server read-only **deploy keys** (one per repository; GitHub
does not allow the same deploy key on two repositories):

```bash
ssh-keygen -t ed25519 -N "" -f ~/.ssh/adb_server -C "server deploy key"
ssh-keygen -t ed25519 -N "" -f ~/.ssh/adb_ui -C "ui deploy key"
cat >> ~/.ssh/config <<'CONF'
Host github-adb-server
  HostName github.com
  User git
  IdentityFile ~/.ssh/adb_server
  IdentitiesOnly yes
Host github-adb-ui
  HostName github.com
  User git
  IdentityFile ~/.ssh/adb_ui
  IdentitiesOnly yes
CONF
cat ~/.ssh/adb_server.pub
cat ~/.ssh/adb_ui.pub
```

On GitHub add each public key under the matching repository -> Settings -> Deploy keys -> Add deploy key (leave "Allow
write access" off). Then, with `<github-user>` replaced by the account name:

```bash
mkdir -p ~/apps && cd ~/apps
git clone git@github-adb-server:<github-user>/AnimalDatabase_Server.git
git clone git@github-adb-ui:<github-user>/AnimalDatabase_UI.git
```

### 6. Fill in .env

```bash
cd ~/apps/AnimalDatabase_Server/deploy
cp .env.example .env
chmod 600 .env
openssl rand -hex 24
nano .env
```

Use a fresh `openssl rand -hex 24` value for `MARIADB_ROOT_PASSWORD`, `APP_DB_PASSWORD` and
`ADMIN_API_KEY` (hex only: no quotes, `$`, `;` or backslashes). Copy the admin key into your password
manager; it is what you type on the site's admin page.

`DOMAIN`:

- No domain: use `<ip-with-dashes>.sslip.io`, e.g. `203-0-113-10.sslip.io` for `203.0.113.10`.
  sslip.io is a free DNS service that resolves that name to the IP inside it, so Caddy can get a real
  Let's Encrypt certificate for it with no DNS setup.
- Own domain: create an `A` record (and `AAAA` for the IPv6) pointing at the server first, then put the
  name here, e.g. `animals.example.org`.

`OLD_DOMAIN` (optional): a previous address that should permanently redirect (308) to `DOMAIN`, e.g.
the sslip.io name after switching to your own domain. Leave it empty if there is none.

### 7. Start it

```bash
cd ~/apps/AnimalDatabase_Server/deploy
docker compose up -d --build
docker compose ps
docker compose logs -f api caddy
```

The first build takes a few minutes (npm ci, dotnet restore). On the first start MariaDB loads
`schema.sql` and runs `init/02-app-user.sh`; both only run while the `mariadb_data` volume is empty.

### 8. Check it

```bash
curl -sI https://$DOMAIN/ | head -n 5
curl -s https://$DOMAIN/api/animals | head -c 200; echo
curl -s -o /dev/null -w "%{http_code} %{content_type}\n" https://$DOMAIN/api/does-not-exist
curl -s -o /dev/null -w "%{http_code}\n" https://$DOMAIN/swagger
curl -s -o /dev/null -w "%{http_code}\n" -H "X-Admin-Key: <your key>" https://$DOMAIN/api/admin/check
```

(`DOMAIN` here is the value from `.env`; run `set -a; . ./.env; set +a` first.) Expected: `200`, a JSON
array, `404 application/problem+json`, `404`, `204`. Then open `https://<DOMAIN>/animals/1` in a browser
and reload it: deep links must load the site, not a 404.

## Updating

Merge a pull request to `master` in any of the four repositories. The server checks GitHub every two minutes and
redeploys automatically; see "Deploying (current setup): automatic from the server" below.

### Deploying (current setup): automatic from the server

The server downloads the latest `master` archives of the four public GitHub repositories over HTTPS. No GitHub key
or token is needed. After a pull request is merged, the next poll (within about two minutes) backs up the database,
swaps the repository folders while keeping `.env`, rebuilds Docker, and checks the public URLs. Only pushed and merged
changes are deployed; no laptop command is needed.

```
/opt/animaldatabase/
  AnimalDatabase_Server/            API repo, deploy/.env lives here (mode 600, never in git)
  AnimalDatabase_UI/                UI repo, picked up through UI_SOURCE=../../AnimalDatabase_UI
  AnimalDatabaseDinosaurSection/    dinosaur UI, picked up through DINO_SOURCE=../../AnimalDatabaseDinosaurSection
  AnimalDatabase_Game_UI/           game repo, picked up through GAME_SOURCE=../../AnimalDatabase_Game_UI
  backups/                          database dumps; kept across redeploys
  auto-redeploy/                    poller state, lock and log; kept across redeploys
```

Manual use of `redeploy.sh` is for the server itself, in the Hetzner Cloud Console or from a personal device, not from
the work laptop. It accepts `--ref <ref>` (default `master`, for example `--ref <sha>` to roll back all four repos),
`--server-ref <ref>`, `--ui-ref <ref>`, `--dino-ref <ref>`, `--game-ref <ref>`, `--skip-backup`, `--schema <path>`,
`--dir <path>` (default `/opt/animaldatabase`) and `--no-wait`. Per-repository refs override `--ref`. `--schema` must
name a file already on the server and replaces the schema file in the new server checkout.

Check the timer, last run and recent service output on the server with:

```bash
systemctl list-timers animaldatabase-auto-redeploy.timer
systemctl status animaldatabase-auto-redeploy.service
journalctl -u animaldatabase-auto-redeploy.service -n 50
tail -n 50 /opt/animaldatabase/auto-redeploy/auto-redeploy.log
```

`last-attempted-shas` records the four-commit set most recently tried; `last-deployed-shas` records the last successful
deployment. The poller logs each attempt to `auto-redeploy.log` and the system journal; the log is trimmed to the latest
2,000 lines. A network check failure changes no state, and a failed deploy is not retried until a master commit changes.
The poller uses `--no-wait`; when another deploy holds the shared lock, it restores the prior attempted state and tries
again on the next timer tick. To retry a failed set manually, remove
`/opt/animaldatabase/auto-redeploy/last-attempted-shas`; the next timer tick will try the current master again.

#### One-time setup after this change is merged

Paste these commands into the Hetzner Cloud Console in the browser (the server's Console button in the Hetzner panel),
or run them from a personal device, not from the work laptop. This console is a local login, not SSH, so the SSH
settings do not apply. The setup created `deploy` without a password and did not set a root password, so console login
may not be possible. If the console asks for a password Leo does not have, stop and ask before changing any password;
do not weaken the SSH settings.

Check required tools first:

```bash
command -v git curl tar flock docker
```

If `git` is missing, install it as root with `apt update && apt install -y git`, or as `deploy` with
`sudo apt update && sudo apt install -y git`. Ubuntu installs `flock` with `util-linux` by default.

Download and run the first deploy as `deploy`, so files under `/opt/animaldatabase` keep the correct ownership:

```bash
curl -fsSL -o /tmp/redeploy.sh https://raw.githubusercontent.com/Hypnos20011/AnimalDatabase_Server/master/deploy/redeploy.sh
bash /tmp/redeploy.sh
rm -f /tmp/redeploy.sh
```

If logged in as root, run the same first deploy through the `deploy` account:

```bash
sudo -u deploy -H bash -c 'curl -fsSL -o /tmp/redeploy.sh https://raw.githubusercontent.com/Hypnos20011/AnimalDatabase_Server/master/deploy/redeploy.sh && bash /tmp/redeploy.sh && rm -f /tmp/redeploy.sh'
```

Install and start the timer:

```bash
sudo install -o root -g root -m 644 /opt/animaldatabase/AnimalDatabase_Server/deploy/systemd/animaldatabase-auto-redeploy.service /opt/animaldatabase/AnimalDatabase_Server/deploy/systemd/animaldatabase-auto-redeploy.timer /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now animaldatabase-auto-redeploy.timer
```

Verify the timer and its first run:

```bash
systemctl status animaldatabase-auto-redeploy.timer
systemctl list-timers animaldatabase-auto-redeploy.timer
journalctl -u animaldatabase-auto-redeploy.service -n 50
```

Because there is no `last-attempted-shas` initially, the first tick deploys the current master once and records it; this
is expected. No GitHub key or token is needed because all four repositories are public.

`schema.sql` is not re-applied to an existing database. Schema changes need an `ALTER TABLE` run by hand (see "Database
shell" below).

### Before you deploy: database scripts

The API needs the prerequisite scripts on the live database **before** the new code starts, or `/api/animals` fails.
Run each prerequisite once, in this order. The domestication drop and
`Database/remove_search_query_text.sql` are separate final steps after the new API is healthy.
Check first with `SHOW COLUMNS FROM animals; SHOW TABLES;` and skip what is already there:

| Script                                | What it does                                                          |
|---------------------------------------|-----------------------------------------------------------------------|
| `Database/habitat_type.sql`           | Adds `animals.habitat_type`                                           |
| `Database/animal_habitat_types.sql`   | Adds `animal_habitat_types` and copies `animals.habitat_type` into it |
| `Database/animal_translations.sql`    | Adds the `animal_translations` table                                  |
| `Database/animal_translations_de.sql` | Loads the German texts                                                |
| `Database/animal_units.sql`           | Converts animal measurements to canonical base units                  |
| `Database/weight_range.sql`           | Raises the weight limit to 9,999,999.99 kg                            |
| `Database/source_url.sql`             | Adds `animals.source_url`                                             |
| `Database/animal_status.sql`          | Adds `animals.status`, `submitted_by`, `reviewed_at`, `review_note`   |
| `Database/iucn_taxon_id.sql`          | Adds `animals.iucn_taxon_id`                                          |
| `Database/iucn_red_list.sql`          | Adds IUCN status source, assessment and version columns               |
| `Database/animal_wingspan.sql`        | Adds `animals.wingspan_mm_min` and `wingspan_mm_max`                  |
| `Database/animal_leg_span.sql`        | Adds `animals.leg_span_mm_min` and `leg_span_mm_max`                  |
| `Database/game_fields.sql`            | Adds nullable game facts and the public range kind                    |
| `Database/image_media.sql`            | Adds the URL-keyed image conversion and storage metadata table        |
| `Database/image_licenses.sql`         | Adds `animal_images.license_name` and `license_url`                   |
| `Database/image_openverse_id.sql`     | Adds `animal_images.openverse_id`                                     |
| `Database/animal_range.sql`           | Adds ordered range areas; animal country storage is not used          |
| `Database/image_focus.sql`            | Adds `animal_images.focus_x` and `focus_y`                            |
| `Database/animal_unknown_facts.sql`   | Adds `animals.unknown_facts` JSON                                     |
| `Database/trusted_datasets.sql`       | Creates trusted trait dataset and species tables                      |
| `Database/animal_fact_sources.sql`    | Creates per-animal, per-fact source attribution rows                  |
| `Database/range_datasets.sql`         | Creates imported-source country lookup rows                           |
| `Database/drop_is_domesticated.sql`   | Removes `animals.is_domesticated` after the API update and pre-check  |
| `Database/drop_range_countries.sql`   | Removes the legacy `animal_range_countries` table if it remains       |
| `Database/extinct_animals.sql`              | Creates `extinct_animals`, `extinct_animal_images`, `extinct_animal_fossil_areas`, `extinct_animal_fact_sources` |
| `Database/scientific_name_uniqueness.sql` | Preflights and uniquely indexes normalized scientific names in both animal tables |
| `Database/remove_search_query_text.sql` | After the API update: clears historical search terms and removes the unused `query_text` column |
| `Database/extinct_animals_seed.sql`          | Inserts Tyrannosaurus rex, Triceratops horridus and Stegosaurus stenops when missing |

Run `Database/animal_fact_sources.sql` locally first and confirm that it creates only the child table, with a cascading
foreign key to `animals` and no changes to existing columns. The trusted dataset tables from
`Database/trusted_datasets.sql` must also exist; if they do not, run that 44a migration after a backup. Apply
`Database/animal_fact_sources.sql` after a backup and before deploying this API. Existing animal records are not
backfilled, and the API remains functional when the trusted dataset tables are empty. After deployment, re-run the
offline importer for the corrected `amphibio` and `sealifebase` datasets with `--only`, review the report and generated
SQL, then apply those dataset rows. See `tools/TraitDatasetImporter/README.md` for commands and the manual import
procedure.

Run `Database/animal_units.sql` locally first. Back up the live database and obtain approval before applying it live and
deploying this API version.
Run the first two preflight queries in `Database/scientific_name_uniqueness.sql` before its `ALTER TABLE` statements.
If either query returns rows, resolve the duplicate scientific names without deleting records, then re-run the preflight;
the unique indexes intentionally fail rather than discard or merge duplicate rows. Apply the migration after a backup and
before deploying this API. Its index additions are repeatable when the normalized columns or indexes already exist.
Run `Database/remove_search_query_text.sql` on an existing database only after this API is live and checked, a fresh
backup and Leo's explicit approval. The previous API still writes `searches.query_text`, so dropping the column earlier
breaks search logging. Run the script once: it blanks stored terms before dropping the column, so a second run stops with
an unknown column error. Before the drop, rollback only needs the previous API; after it, first restore the column with
`ALTER TABLE searches ADD COLUMN query_text VARCHAR(255) NOT NULL DEFAULT '';`. `deploy/schema.sql` omits both the column
and copied search history for fresh installations.
Run `Database/image_media.sql` locally first and check `SHOW CREATE TABLE image_media;`. Apply it to the live database
only after a backup and Leo's explicit approval; the current API ignores the new table, but it must exist before this
API version starts.
Run `Database/image_licenses.sql` locally first and confirm both nullable columns exist on `animal_images`. After a live
backup and Leo's explicit approval, run it on the live database before this API starts; deploy this API before the
matching UI.
Run `Database/image_openverse_id.sql` locally first and check `SHOW COLUMNS FROM animal_images LIKE 'openverse_id';`.
After a live backup and Leo's explicit approval, run it on the live database before this API starts.
Run `Database/animal_range.sql` locally first and confirm the ordered `animal_range_areas` table and its cascading
foreign key. It does not create per-animal country storage. Run `Database/range_datasets.sql` after a backup and before
deploying range suggestions; it creates only the imported-source lookup table and does not alter animal records.
Run `Database/image_focus.sql` locally first and confirm both nullable `TINYINT UNSIGNED` columns exist on
`animal_images`. After a live backup and Leo's explicit approval, run it on the live database before this API starts.
Run `Database/animal_unknown_facts.sql` locally first and confirm the nullable `animals.unknown_facts` JSON column.
After a live backup and Leo's explicit approval, run it on the live database before this API starts.
Run the four new scripts on a throwaway database first. For the live rollout, read every status before any schema
change:

```sh
cd /opt/animaldatabase/AnimalDatabase_Server/deploy && docker compose exec mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD" "$MARIADB_DATABASE" -e "SELECT id, common_name, status FROM animals WHERE is_domesticated = 1; SELECT status, COUNT(*) AS animals, SUM(is_domesticated) AS domesticated FROM animals GROUP BY status;"'
```

The first result must be empty and every status in the second result must have a domesticated count of zero (or NULL for
an empty status group). If any animal is returned or any count is non-zero, stop and tell Leo; do not run the drop.
Run `Database/iucn_taxon_id.sql` locally first; apply it live only after a backup and explicit approval, and deploy this
API before the UI. Export missing IDs with
`SELECT id, common_name, scientific_name FROM animals WHERE iucn_taxon_id IS NULL;`, generate and review the backfill
SQL, then apply it manually.
Run `Database/iucn_red_list.sql` locally first and confirm all four `iucn_status_source`, `iucn_assessment_id`,
`iucn_assessment_year` and `iucn_red_list_version` columns exist. After a live backup and Leo's explicit approval, run
it on the live database before this API starts; the old API ignores these columns.
Run `Database/animal_wingspan.sql` locally first; apply it live only after a backup and Leo's explicit approval, then
deploy this API before the UI.
Run `Database/animal_leg_span.sql` locally first and confirm `SHOW COLUMNS FROM animals LIKE 'leg_span%'` shows both
nullable `DECIMAL(10,2)` columns. After a live backup and Leo's explicit approval, run it on the live database before
the API starts; the old API ignores the added columns. Deploy this API with `redeploy.sh` before the UI, then verify
`/api/animals/14` returns both fields as null and the old UI still works. Cached old UI edits after values are entered
clear them, so hard-refresh after the UI deploy. Rollback: before the UI, redeploy the previous API and leave the
columns; after the UI, roll back the UI then the API. Dropping columns is optional only after a fresh backup and Leo's
explicit approval, never as rollback. **Game fields:** Run `Database/game_fields.sql` locally first. Apply it to the
live database only after a backup and
Leo's explicit approval, and before the new API starts. Verify that `SHOW COLUMNS FROM animals LIKE 'danger_level'` and
the equivalent checks for `activity_pattern`, `skittishness`, `handling_ok` and `range_kind` show five nullable columns.
Verify
`SELECT range_kind, COUNT(*) FROM animals GROUP BY range_kind`; animals with a range should be `found_in`, animals
without a range should remain `NULL`, and there should not yet be any `endemic_to` rows. The migration leaves the four
game facts `NULL` and does not change range text. After deploying this API, confirm `/api/animals/{id}` returns the four
game facts as `null`, `rangeKind` as `foundIn`, and `isEndemic` and `endemicTo` as `null`. Deploy 24b and hard-refresh
before anyone edits an animal; a cached old UI save can clear game values after they are filled, but a PUT without
`rangeKind` keeps the stored kind. There is no backfill. For rollback, redeploy the previous API and leave the columns;
drops are optional only after a fresh backup and Leo's explicit approval, never as rollback.
Run `Database/animal_habitat_types.sql` locally first; on the live database, run it only after a backup and Leo's
explicit approval, and before deploying this API. The old `animals.habitat_type` column remains unused and will be
dropped later. Habitat-type edits made between running this script and deploying this API are not copied. Verify that
`SELECT COUNT(*) FROM animals WHERE habitat_type IS NOT NULL` equals
`SELECT COUNT(DISTINCT animal_id) FROM animal_habitat_types`, and that the following query returns no rows:

```sql
SELECT a.id
FROM animals a
LEFT JOIN animal_habitat_types h ON h.animal_id = a.id AND h.habitat_type = a.habitat_type
WHERE a.habitat_type IS NOT NULL AND h.animal_id IS NULL;
```

Merge the matching UI branch `feat/multiple-habitat-types` together with this API branch and deploy both together with
`redeploy.sh`, because the API now only speaks `habitatTypes`. Future data scripts must write to
`animal_habitat_types`, not `animals.habitat_type`.
After deploying this API and confirming `GET /api/animals` and `GET /api/stats` are healthy, take a second live backup
and run `Database/drop_is_domesticated.sql`. This column has no API read or write path. Do not run the drop before the
API update: an older API version still selects the column and will fail after it is removed. Rollback after the drop
requires restoring the column before redeploying the previous API:
`ALTER TABLE animals ADD COLUMN IF NOT EXISTS is_domesticated TINYINT(1) NOT NULL DEFAULT 0;`.

### Extinct animals

Extinct animals are stored apart from animals. `Database/extinct_animals.sql` creates `extinct_animals`, `extinct_animal_images`,
`extinct_animal_fossil_areas` and `extinct_animal_fact_sources`. It does not alter `animals` or `animal_images`.
`Database/extinct_animals_seed.sql` inserts Tyrannosaurus rex, Triceratops horridus and Stegosaurus stenops when those
scientific names are absent. Size and age numbers on those rows are left null. Their `source_url` values point at the
English Wikipedia genus articles.

Run both scripts on a throwaway database first and confirm `SHOW TABLES LIKE 'extinct_animal%';` lists the four tables and
`SELECT scientific_name, source_url FROM extinct_animals;` returns the three seed rows. On the live server, take a backup and
get Leo's explicit approval, then apply `extinct_animals.sql` and `extinct_animals_seed.sql` **before** this API starts. Animal
routes do not read the new tables. The photo worker does: it syncs `extinct_animal_images` into `image_media`, so a missing
`extinct_animal_images` table makes that worker's pass fail until the script has been applied. A brand-new database loaded
from `deploy/schema.sql` already contains the tables and the three rows; the seed skips scientific names that exist.

```powershell
scp D:\AnimalDatabase.Api\Database\extinct_animals.sql deploy@49.12.226.169:/tmp/
scp D:\AnimalDatabase.Api\Database\extinct_animals_seed.sql deploy@49.12.226.169:/tmp/
```

```bash
cd /opt/animaldatabase/AnimalDatabase_Server/deploy
docker compose exec -T mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD" "$MARIADB_DATABASE"' < /tmp/extinct_animals.sql
docker compose exec -T mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD" "$MARIADB_DATABASE"' < /tmp/extinct_animals_seed.sql
rm /tmp/extinct_animals.sql /tmp/extinct_animals_seed.sql
```

After deploy, `GET /api/extinct` should return the three approved rows (each `group` is `dinosaur`) and `GET /api/animals` should be unchanged.
`/api/stats` stays animal-only.

No animal-column schema change is needed for range suggestions; apply `Database/range_datasets.sql` before this API
deploy. After deploying this API, confirm `GET /api/animals`, `GET /api/stats` and `GET /api/form-options` are healthy
and that the form options no longer include countries. The old form still shows the Countries box during the gap, but it
loads empty and any selection is ignored on save, so deploy 29b promptly.
The legacy `animal_range_countries` table is not used by this API. If it still exists after the earlier range rollout,
take a backup and apply `Database/drop_range_countries.sql` as a separate approved operation; never recreate it from
`Database/animal_range.sql`.

### Strict animal form

Animal create and update requests require at least one `habitatTypes` entry, non-blank `habitat`, and non-blank
`rangeRegion`. The ids in `rangeAreas` are lowercase and come from the fixed list returned by `GET /api/form-options`;
`worldwide` cannot be combined with another area. Admin-created animals need at least one range area, but updates may
keep or clear the list. Tester submissions cannot set range areas; those values are ignored. Existing animals without
range areas remain valid and are counted by `/api/stats` as `animalsMissingRangeAreas`.

`GET /api/form-options` is public and cached for one hour. It returns pickable photo licences, range areas, habitat
types,
and the maximum counts for each list, including the 10-photo limit. The photo licence allowlist is CC0,
public domain, CC BY and CC BY-SA; ND, NC, GFDL, fair-use and unlisted licences are rejected. New photos must come from
Wikimedia Commons, a language-local Wikipedia, or a verified Openverse page/UUID; the API verifies and stores the
licence
itself. The image form must retain the focus coordinates and stored licence for unchanged photos. The UI reads and uses
the selected range areas in its range editor.

`unknownFacts` is an array containing only `length`, `wingspan`, `legSpan`, `height`, `weight` and `lifespan`. A fact
marked Unknown cannot also have either measurement endpoint set; for example, `weight` with a value is rejected as
`Weight can't have both a value and Unknown.` A null database value returns an empty array. Ranking and quiz behavior
remains in the UI and treats unknown measurements like empty values.

Images may include `focusX` and `focusY`, both whole percentages from 0 to 100. `null`/`null` means no focus point;
the pair appears as `thumbnailFocusX`/`thumbnailFocusY` on the animal and as `focusX`/`focusY` on each image. A new
photo must include both coordinates or the API returns `Tap the photo to set its focus point.` Existing photos without
a focus point remain saveable, and a client can clear an existing point with `null`/`null`.

Wikipedia imports are accepted when Wikidata ancestry contains `Animalia`. A confirmed non-animal kingdom or a taxon
with zero ancestors returns 422 with `That article isn't about an animal.` If the item has no `wikibase_item`, the
ancestry request fails, or a non-empty chain has no identifiable kingdom, the import remains available and adds a
warning instead. A failed claims request leaves those imported fields empty.

Between this API deployment and the matching 27b UI deployment, the old form cannot create animals because it has no
range-area picker; do not add animals during that interval. The old detail view will display every animal as Wild and
the old stats page will show an empty Domesticated line, while its Wild-only filter continues to work because the
pre-check must confirm there are no domesticated animals. Deploy 27c and 27b promptly with `redeploy.sh`; the UI is
built into the API image.

### IUCN Red List status

When `IUCN_API_TOKEN` is configured, the API can enrich imports and asynchronously refresh animal statuses from the
official IUCN Red List API v4. A blank token leaves the existing Wikipedia/Wikidata fallback in place and logs a single
startup warning; it does not prevent the API from starting. `IUCN_AUTH_SCHEME` is empty by default and sends the token
as the raw `Authorization` value; set it to `Bearer` only if Leo's token check confirms that form is required. Requests
use a shared delay gate, a short retry policy and an authorization breaker. The API stores only the mapped category,
assessment id/year, Red List version and assessment link; it does not retain or expose raw responses, criteria, scopes,
threats, ranges or other assessment content. `GET /api/iucn/citation` returns the citation for the highest stored
version and is cached publicly for one hour.

Before enabling the integration, Leo should verify the authorization form and response shape on his PC using the
encrypted-drive token without putting it in chat, source control or a log:

```powershell
$t = Read-Host "IUCN token" -MaskInput
curl.exe -s -H "Authorization: $t" -H "Accept: application/json" https://api.iucnredlist.org/api/v4/information/red_list_version
```

If the response says unauthorised, try `-H "Authorization: Bearer $t"` instead and set
`IUCN_AUTH_SCHEME=Bearer` only if that form succeeds. Then check the documented taxon response shape:

```powershell
curl.exe -s -H "Authorization: $t" -H "Accept: application/json" https://api.iucnredlist.org/api/v4/taxa/sis/15951
Remove-Variable t
```

Confirm it has `assessments` with `red_list_category_code`, `year_published`, `latest`, `scopes` and `assessment_id`.
The v4 response shape and accepted authorization forms were verified from the published documentation only; no
authenticated API response, token or live rate limit was tested here. After 401/403 the client pauses further lookups
for 60 minutes.

After the migration and API deployment, an admin can inspect or start the backfill:

```bash
curl -H "X-Admin-Key: <admin-key>" https://example.com/api/admin/iucn/backfill
curl -X POST -H "X-Admin-Key: <admin-key>" https://example.com/api/admin/iucn/backfill
curl -X POST -H "X-Admin-Key: <admin-key>" "https://example.com/api/admin/iucn/backfill?force=true"
```

The worker snapshots animals once and records bounded change/problem details in its status.
Take a fresh database backup before starting the pass. Review the changed statuses and unresolved/unmapped problems
before making any manual corrections. Run the backfill again after each Red List release; animals already tagged with
the current version are skipped unless `force=true` is used. It resolves only exact animal scientific-name matches and
never guesses synonyms. The existing `tools/IucnTaxonIdBackfill` remains available for IDs the automatic name lookup
cannot resolve.

The IUCN terms require non-commercial use; the site must remain free of ads, paid features and sponsorship. The terms
permit use of Red List categories but restrict redistribution of assessment data in its original format. Confirm with
IUCN at `redlist@iucn.org` that this limited storage and serving of category, assessment year, version and link is
acceptable, and ask about caching permission before relying on long-term cached data. The service displays possibly
extinct CR assessments as `critically endangered`.

For rollout, Leo verifies the token form and response shape first, runs the migration locally and checks
`SHOW COLUMNS FROM animals LIKE 'iucn%';`, then backs up the live database and obtains explicit approval before applying
it there. Add the token to the server's protected `.env`, merge and deploy this API, verify `tokenConfigured` in the
admin status, back up again and start the backfill; then merge and deploy the matching UI credit-line change. No server,
live database, live volume or UI repository is changed as part of this API work.

### Photo licences

`animal_images.license_name` and `license_url` hold the verified licence name and link separately from the artist
attribution. New photos can come only from Wikimedia Commons files, Wikipedia-local files, or an Openverse page/UUID.
Commons files use `commons.wikimedia.org`; a Wikipedia-local file such as `/wikipedia/de/` is checked against that
language's Wikipedia API. Openverse pages resolve to direct file URLs and their UUID is retained in
`animal_images.openverse_id` for later re-checks. Bare URLs on Openverse file hosts are not verifiable and are rejected.

The allowlist is CC0, Public domain, CC BY and CC BY-SA; ND, NC, GFDL, fair-use and unlisted licences are rejected. The
server looks up and stores its own canonical licence data for every new photo, ignoring client-supplied licence fields.
For unchanged photos during an update, the server keeps its stored licence and Openverse ID; the edit form may select
one of the 10 pickable licences, while legacy licences remain unchanged when their name is sent back. If a new photo's
licence cannot be checked because a source is unavailable, the save fails with HTTP 502 and no animal changes are
written. Existing photos are not re-checked, so legacy sources and licences remain saveable.

Openverse's long attribution sentence is not stored, and the UI formats the artist and licence separately.

The tester-only `GET /api/images/lookup?url=...` endpoint applies the same source and licence rules;
`?id=...` also accepts an Openverse UUID. It returns the canonical licence and a `licenseId` when the licence is one
of the 10 pickable entries. ND images are rejected because the site crops photos and overlays text. Wikimedia and
Openverse lookups use existing image-import rate limiting. Openverse pages are never stored as image URLs.

After deploying the API and before deploying the matching photo-licences UI, an admin can start or resume the one-time
Wikimedia metadata backfill. `POST /api/admin/image-licenses/backfill` starts it and returns `202`; a request while one
is already running returns `200`. Poll the same path with `GET` for `status`, `examined`, `filled`, `alreadyHadLicense`,
`notWikimedia`, `notFound`, `failed`, `ndExisting` and `remaining`. The worker processes one image at a time, fills only
empty licence fields, never changes image URLs or existing licence values, and cleans attribution only when stripping
HTML or a duplicate licence suffix. `remaining` counts queued records not yet examined in the current pass and reaches
zero when the pass completes; failed and not-found Wikimedia rows are counted separately and remain eligible if the
backfill is started again. A null licence URL is valid when Commons has no link (for example, some Public domain
entries).

```bash
curl -H "X-Admin-Key: <admin-key>" https://example.com/api/admin/image-licenses/backfill
curl -X POST -H "X-Admin-Key: <admin-key>" https://example.com/api/admin/image-licenses/backfill
```

`Media:AllowedHosts` is an exact-host allowlist for Openverse direct file URLs. Defaults are `upload.wikimedia.org`,
`thumb.wikimedia.org`, `live.staticflickr.com`, `inaturalist-open-data.s3.amazonaws.com`, `images.rawpixel.com`,
`cdn.stocksnap.io`, `collections.museumsvictoria.com.au` and `ids.si.edu`. The optional `MEDIA_ALLOWED_HOSTS` setting
replaces these defaults with comma-separated hostnames; do not use wildcards. Add a host only after reviewing its
ownership and confirming it is appropriate for image downloads. Redirects from Openverse are not followed.

```powershell
dotnet run --project tools/IucnTaxonIdBackfill -- --input animals-iucn-taxon-id.json --sql-out tools/iucn-taxon-id-backfill.sql [--check-urls]
```

The command writes the SQL and a `.report.json` sidecar; it never runs the generated SQL.

Copy a script to the server and run it from the live `deploy` folder:

```powershell
scp D:\AnimalDatabase.Api\Database\source_url.sql deploy@49.12.226.169:/tmp/
```

```bash
cd /opt/animaldatabase/AnimalDatabase_Server/deploy
docker compose exec -T mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD" "$MARIADB_DATABASE"' < /tmp/source_url.sql
rm /tmp/source_url.sql
```

### Logs and security headers

Every service keeps at most three 10 MB log files (`x-logging` in `docker-compose.yml`). The change applies when
containers are recreated, so the first deploy with it may restart Caddy, MariaDB and the backup service.

The Caddyfile sends an enforcing `Content-Security-Policy`. It allows no inline scripts, which is why `inlineCritical`
is turned off in the UI repo's `angular.json`. If it ever breaks the site, rename the header to
`Content-Security-Policy-Report-Only` so browsers only log violations.

`redeploy.sh` doesn't recreate Caddy, so after changing the Caddyfile run this in the live `deploy` folder:
`docker compose up -d --no-deps --force-recreate caddy`.

## Backups and restore

The `backup` service writes `animaldatabase-YYYY-MM-DD_HHMMSS.sql.gz` to the host folder `BACKUP_HOST_DIR`
(default `../../backups` next to the two repos, on the live server `/opt/animaldatabase/backups`; the files
are readable by `deploy` without sudo, and the folder survives `redeploy.sh`) every night at `BACKUP_TIME_UTC` (default
01:30 UTC) and deletes files older than `BACKUP_KEEP_DAYS`
(default 14).

```bash
docker compose exec backup bash /usr/local/bin/backup.sh now
docker compose exec backup ls -lh /backups
docker compose logs backup
```

Restore test (passed 2026-10-23): load the newest dump into a throwaway container with no network and a tmpfs
data dir, compare with live, then remove it. The live database is not touched.

```bash
PW=$(openssl rand -hex 16)
docker run -d --name adb-restore-test --network none --memory 300m --tmpfs /var/lib/mysql:rw,size=200m \
  -e MARIADB_ROOT_PASSWORD="$PW" mariadb:11.8 --innodb-buffer-pool-size=32M
F=$(ls -1t /opt/animaldatabase/backups/*.sql.gz | head -n1)
zcat "$F" | docker exec -i -e MYSQL_PWD="$PW" adb-restore-test mariadb -uroot
docker exec -e MYSQL_PWD="$PW" adb-restore-test mariadb -uroot animaldatabase \
  -e "SELECT COUNT(*) FROM animals; SELECT COUNT(*) FROM animal_images; SELECT COUNT(*) FROM searches"
docker rm -f -v adb-restore-test
```

Result on 2026-10-23: no errors; tables `animals`, `animal_images`, `searches` all present; 18 / 18 / 98 rows,
the same as live; Axolotl (11), Blobfish (22) and Greater blue-ringed octopus (27) match the live API, and an
MD5 over all `animals` and `animal_images` rows is identical to live.

This test is older than some schema additions. Repeat it after those reach the live database.

### Backup copies

Nightly backups remain on the server in `/opt/animaldatabase/backups` and are kept for `BACKUP_KEEP_DAYS` days.
The Windows Scheduled Task "AnimalDatabase pull backups" called the removed backup-download script; disable or delete
that task in Windows Task Scheduler. If an off-server copy is wanted, download the files from a personal device, not
from the work laptop; this task does not configure another backup destination.

To restore a dump, first copy the chosen file to `/tmp` on the server from a personal device, then load it into MariaDB:

```bash
cd /opt/animaldatabase/AnimalDatabase_Server/deploy
docker compose stop api
gunzip -c /tmp/animaldatabase-2026-10-24_013000.sql.gz \
  | docker compose exec -T mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD"'
docker compose start api
rm /tmp/animaldatabase-2026-10-24_013000.sql.gz
```

To load one into the local MariaDB on the PC instead, unpack it (for example with 7-Zip) and run
`mariadb -u <user> -p < animaldatabase-....sql`; it replaces the local `animaldatabase`.

Restore a backup (replaces the database contents):

```bash
cd ~/apps/AnimalDatabase_Server/deploy
docker compose stop api
gunzip -c ../../backups/animaldatabase-2026-10-24_013000.sql.gz \
  | docker compose exec -T mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD"'
docker compose start api
```

The dumps contain `CREATE DATABASE`/`USE`, so they restore into the right database; the app user and
its grants are kept because they live in the `mysql` system database, which is not dumped.

Restore a dump taken on the PC (plain `.sql`, no `USE` line):

```bash
docker compose exec -T mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD" "$MARIADB_DATABASE"' < schema.sql
```

Start completely fresh (deletes all server data, then reloads `schema.sql`):

```bash
docker compose down
docker volume rm animaldatabase_mariadb_data
docker compose up -d
```

## Watchdog

`watchdog/watchdog.sh` runs as root from a systemd timer every 5 minutes (`animaldatabase-watchdog.timer`).
It checks `https://<DOMAIN>/` and `/api/animals` through the local Caddy (`--resolve <DOMAIN>:443:127.0.0.1`)
and that the `caddy`, `api` and `mariadb` containers are running (and healthy where they have a
healthcheck). Two failed runs in a row count as down. It POSTs JSON (`status` = `down`, `recovered` or
`test`, `failed`, `detail`, `time` in UTC, `host`) only when the state changes, so at most one post per
outage and one on recovery; a failed post is retried on the next run. State: `/var/lib/animaldatabase-watchdog/state`.

The webhook URL and key live only in `/etc/animaldatabase-alert.env` (root, mode 600, format as in
`watchdog/alert.env.example`, never in git). The key is sent as `Authorization: Bearer <key>`.

Install or update on the server, from a folder holding the files:

```bash
sudo install -o root -g root -m 600 alert.env /etc/animaldatabase-alert.env
sudo install -o root -g root -m 755 watchdog.sh /usr/local/bin/animaldatabase-watchdog
sudo install -o root -g root -m 644 animaldatabase-watchdog.service animaldatabase-watchdog.timer /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now animaldatabase-watchdog.timer
sudo animaldatabase-watchdog --test "watchdog installed"
```

Check it: `systemctl list-timers animaldatabase-watchdog.timer` and
`journalctl -u animaldatabase-watchdog.service -n 20`.

## Database shell

```bash
docker compose exec mariadb sh -c 'mariadb -uroot -p"$MARIADB_ROOT_PASSWORD" "$MARIADB_DATABASE"'
```

## Refreshing schema.sql from the PC

Don't reformat `schema.sql` or the files in `Database/`: formatters can change the text inside SQL values. The
repository's `.editorconfig` turns Rider's formatter off for `*.sql`. A fresh dump replaces the hand-added section at
the end of the current `schema.sql`, so your local database needs all the scripts above first.

Run in PowerShell on the PC (the password is read from the prompt into an environment variable and
never shown):

```powershell
$env:MYSQL_PWD = Read-Host "MariaDB password" -MaskInput
& "C:\Program Files\MariaDB 11.8\bin\mariadb-dump.exe" -h 127.0.0.1 -u <db user> `
  --single-transaction --routines --triggers --events --hex-blob --skip-dump-date `
  --default-character-set=utf8mb4 --result-file=D:\AnimalDatabase.Api\deploy\schema.sql animaldatabase
Remove-Item Env:MYSQL_PWD
```

## Running the stack locally

With Docker Desktop, create an env file outside the repo, for example `%TEMP%\adb-docker\.env`, with
`DOMAIN=:80`, `HTTP_PORT=18088`, `HTTPS_PORT=18443`, `UI_SOURCE=D:/AnimalDatabaseProject` and test
passwords, then:

```powershell
cd D:\AnimalDatabase.Api\deploy
docker compose -p adbtest --env-file $env:TEMP\adb-docker\.env up -d --build
start http://localhost:18088
docker compose -p adbtest --env-file $env:TEMP\adb-docker\.env down -v
```

`DOMAIN=:80` makes Caddy serve plain HTTP without a certificate. To try Swagger, run the image directly in
Development: `docker run --rm -p 18090:8080 -e ASPNETCORE_ENVIRONMENT=Development animaldatabase-api`
and open `http://localhost:18090/swagger` (API calls fail there because it has no database).

#!/usr/bin/env bash
set -Eeuo pipefail
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/common.sh"
require_root
require_centos_stream10
ensure_app_user

# Use the Node/npm versions available from the configured CentOS repositories.
node --version
npm --version

if [[ ! -f "${APP_HOME}/frontend/package.json" ]]; then
  if find "${APP_HOME}/frontend" -mindepth 1 -maxdepth 1 -print -quit | grep -q .; then
    echo "${APP_HOME}/frontend contiene archivos, pero no package.json. No los sobrescribí; copia allí un proyecto Angular válido." >&2
    exit 1
  fi

  NODE_VERSION="$(node -p 'process.versions.node')"
  if ! NODE_VERSION="${NODE_VERSION}" node -e '
    const [major, minor] = process.env.NODE_VERSION.split(".").map(Number);
    const supported = (major === 20 && minor >= 19) || (major === 22 && minor >= 12) || major === 24;
    if (!supported) process.exit(1);
  '; then
    echo "Node.js ${NODE_VERSION} no es compatible con Angular 21. Se requiere Node 20.19+, 22.12+ o 24.x." >&2
    exit 1
  fi

  log "No había proyecto Angular; creando el esqueleto inicial con Angular CLI 21"
  runuser -u "${APP_USER}" -- bash -lc "cd '${APP_HOME}' && CI=1 npx --yes @angular/cli@21 new aegissoc --directory frontend --routing --style=scss --skip-git --skip-tests --package-manager=npm --ssr=false --skip-install --defaults"
fi

[[ -f "${APP_HOME}/frontend/package.json" ]] || {
  echo "No se generó ${APP_HOME}/frontend/package.json." >&2
  exit 1
}
# npm 10.9.x can crash in Arborist peer-dependency resolution with this error.
# Run the install through a pinned npm 11 release while leaving the system npm unchanged.
runuser -u "${APP_USER}" -- bash -lc "cd '${APP_HOME}/frontend' && npx --yes npm@11.19.1 install --no-audit --no-fund && npx ng build --configuration production"

DIST_DIR="$(find "${APP_HOME}/frontend/dist" -type f -name index.html -printf '%h\n' -quit 2>/dev/null || true)"
[[ -n "${DIST_DIR}" ]] || { echo "No se encontró index.html compilado bajo dist/." >&2; exit 1; }
install -d -o root -g root -m 0755 /usr/share/nginx/aegissoc
rsync -a --delete "${DIST_DIR}/" /usr/share/nginx/aegissoc/

# TLS files must exist before enabling this server block.
CERT=/etc/pki/tls/certs/aegissoc.test.crt
KEY=/etc/pki/tls/private/aegissoc.test.key
if [[ ! -s "${CERT}" || ! -s "${KEY}" ]]; then
  echo "Instala certificado y llave TLS en ${CERT} y ${KEY} antes de publicar HTTPS." >&2
  exit 1
fi

cat > /etc/nginx/conf.d/aegissoc.conf <<'NGINX'
server {
    listen 443 ssl;
    server_name aegissoc.test 192.168.254.5;
    root /usr/share/nginx/aegissoc;
    index index.html;
    ssl_certificate /etc/pki/tls/certs/aegissoc.test.crt;
    ssl_certificate_key /etc/pki/tls/private/aegissoc.test.key;
    ssl_protocols TLSv1.2 TLSv1.3;

    location / {
        try_files $uri $uri/ /index.html;
    }
    location = /health {
        proxy_pass http://127.0.0.1:8080/health;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
    location /api/ {
        proxy_pass http://127.0.0.1:8080;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
NGINX
nginx -t
restorecon -Rv /usr/share/nginx/aegissoc /etc/nginx/conf.d
systemctl reload nginx

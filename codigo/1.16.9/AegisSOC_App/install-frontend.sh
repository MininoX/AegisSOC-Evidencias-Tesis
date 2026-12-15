#!/usr/bin/env bash
set -Eeuo pipefail

APP_USER=aegissoc
APP_HOME=/home/aegissoc
WEB_ROOT=/usr/share/nginx/aegissoc
SRC_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/frontend"

if [[ ${EUID} -ne 0 ]]; then echo 'Ejecuta con sudo: sudo bash install-frontend.sh' >&2; exit 1; fi
[[ -r /etc/centos-release ]] && grep -q 'CentOS Stream release 10' /etc/centos-release || { echo 'Requiere CentOS Stream 10.' >&2; exit 1; }
id "$APP_USER" >/dev/null 2>&1 || { echo "No existe el usuario $APP_USER. Ejecuta primero 00-preparar-centos.sh." >&2; exit 1; }
[[ -f "$SRC_DIR/package.json" && -f "$SRC_DIR/angular.json" ]] || { echo "No encuentro el proyecto Angular en $SRC_DIR." >&2; exit 1; }
command -v node >/dev/null || { echo 'Node.js no está instalado.' >&2; exit 1; }
NODE_VERSION="$(node -p 'process.versions.node')"
NODE_VERSION="$NODE_VERSION" node -e 'const [a,b]=process.env.NODE_VERSION.split(".").map(Number);if(!((a===20&&b>=19)||(a===22&&b>=12)||a===24))process.exit(1)' || { echo "Node $NODE_VERSION no es compatible; Angular 21 requiere Node 20.19+, 22.12+ o 24.x." >&2; exit 1; }
[[ -s /etc/pki/tls/certs/aegissoc.test.crt && -s /etc/pki/tls/private/aegissoc.test.key ]] || { echo 'Falta el certificado TLS. Ejecuta primero 25-certificado-tls.sh.' >&2; exit 1; }
command -v nginx >/dev/null || { echo 'Nginx no está instalado; ejecuta primero 00-preparar-centos.sh.' >&2; exit 1; }

install -d -o "$APP_USER" -g "$APP_USER" -m 0750 "$APP_HOME/frontend"
rsync -a "$SRC_DIR/" "$APP_HOME/frontend/"
chown -R "$APP_USER:$APP_USER" "$APP_HOME/frontend"
if [[ "${AEGISSOC_FRONTEND_SKIP_BUILD:-false}" != true ]]; then
runuser -u "$APP_USER" -- bash -lc "cd '$APP_HOME/frontend' && npm ci --no-audit --no-fund && npx ng build --configuration production"
fi
DIST_DIR="$(find "$APP_HOME/frontend/dist" -type f -name index.html -printf '%h\n' -quit)"
[[ -n "$DIST_DIR" ]] || { echo 'El build no generó index.html.' >&2; exit 1; }
if [[ "${AEGISSOC_FRONTEND_BUILD_ONLY:-false}" == true ]]; then echo "Frontend preparado: $DIST_DIR"; exit 0; fi
WEB_RELEASES=/usr/share/nginx/aegissoc-releases
RELEASE_ID="$(date +%Y%m%d_%H%M%S)_$$"
WEB_RELEASE="$WEB_RELEASES/$RELEASE_ID"
install -d -o root -g root -m 0755 "$WEB_RELEASE"
rsync -a "$DIST_DIR/" "$WEB_RELEASE/"
chown -R root:root "$WEB_RELEASE"
if [[ -d "$WEB_ROOT" && ! -L "$WEB_ROOT" ]]; then mv "$WEB_ROOT" "$WEB_RELEASES/legacy_$RELEASE_ID"; ln -s "$WEB_RELEASES/legacy_$RELEASE_ID" "$WEB_ROOT"; fi
PREVIOUS_WEB="$(readlink -f "$WEB_ROOT" 2>/dev/null || true)"
rollback_web(){
 if [[ -n "$PREVIOUS_WEB" && -d "$PREVIOUS_WEB" ]]; then ln -sfn "$PREVIOUS_WEB" "$WEB_ROOT.rollback"; mv -Tf "$WEB_ROOT.rollback" "$WEB_ROOT"; systemctl reload nginx || true; fi
}
trap rollback_web ERR
cat > /etc/nginx/conf.d/aegissoc.conf <<'NGINX'
server {
    listen 443 ssl;
    server_name aegissoc.test 192.168.254.5;
    root /usr/share/nginx/aegissoc;
    index index.html;
    ssl_certificate /etc/pki/tls/certs/aegissoc.test.crt;
    ssl_certificate_key /etc/pki/tls/private/aegissoc.test.key;
    ssl_protocols TLSv1.2 TLSv1.3;
    location / { try_files $uri $uri/ /index.html; }
    location = /health { proxy_pass http://127.0.0.1:8080/health; proxy_set_header Host $host; proxy_set_header X-Forwarded-Proto $scheme; }
    location /api/ {
        proxy_pass http://127.0.0.1:8080;
        proxy_read_timeout 11m;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
NGINX
chmod 0644 /etc/nginx/conf.d/aegissoc.conf
restorecon -Rv /etc/nginx/conf.d/aegissoc.conf >/dev/null || true
restorecon -Rv "$WEB_RELEASES" >/dev/null
nginx -t
if [[ -n "$PREVIOUS_WEB" && -d "$PREVIOUS_WEB" ]]; then ln -sfn "$PREVIOUS_WEB" "$WEB_RELEASES/previous"; fi
ln -sfn "$WEB_RELEASE" "$WEB_ROOT.next"
mv -Tf "$WEB_ROOT.next" "$WEB_ROOT"
systemctl enable --now nginx
systemctl reload nginx
trap - ERR
echo 'Frontend compilado y publicado. URL: https://aegissoc.test/'
echo 'La sesión y los módulos requieren los endpoints autenticados definidos en docs/API_RBAC_CONTRACT.md.'

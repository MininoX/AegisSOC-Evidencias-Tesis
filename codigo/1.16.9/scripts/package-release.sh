#!/usr/bin/env bash
# Build outside the repository and produce a credential-free release archive.
set -Eeuo pipefail
ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
git diff --quiet && git diff --cached --quiet || { echo 'Confirma primero los cambios en Git.' >&2; exit 1; }
COMMIT="$(git rev-parse HEAD)"
TAG="$(git describe --tags --exact-match --match 'v[0-9]*' "$COMMIT" 2>/dev/null || true)"
ID="${TAG:-$(date -u +%Y%m%dT%H%M%SZ)-${COMMIT:0:12}}"
OUT="${1:-$HOME/.local/state/aegissoc/releases}"
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"
STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
PACKAGE="$STAGE/aegissoc-$ID"
mkdir -p "$PACKAGE/api" "$PACKAGE/web" "$PACKAGE/database"
dotnet publish AegisSOC_App/api/AegisSoc.Api.csproj --configuration Release --self-contained false -p:UseAppHost=false -p:RestoreLockedMode=true --output "$PACKAGE/api"
(cd AegisSOC_App/frontend && npm ci --no-audit --no-fund && npm run build && npm run test:refresh)
cp -a AegisSOC_App/frontend/dist/aegissoc-console/browser/. "$PACKAGE/web/"
cp AegisSOC_App/database/*.sql "$PACKAGE/database/"
cp AegisSOC_App/deployment/{activate.sh,rollback.sh} "$PACKAGE/"
cp AegisSOC_App/docs/DESPLIEGUE_2026-11-03.md "$PACKAGE/GUIA.md"
printf '%s\n' "$ID" > "$PACKAGE/VERSION"
printf '%s\n' "$COMMIT" > "$PACKAGE/COMMIT"
(cd "$PACKAGE" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS)
tar -C "$STAGE" -czf "$OUT/aegissoc-$ID.tar.gz" "aegissoc-$ID"
(cd "$OUT" && sha256sum "aegissoc-$ID.tar.gz" > "aegissoc-$ID.tar.gz.sha256")
printf 'PAQUETE: %s/aegissoc-%s.tar.gz\n' "$OUT" "$ID"

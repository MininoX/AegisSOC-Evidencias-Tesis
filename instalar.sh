#!/usr/bin/env bash
# Instalación por etapas: no modifica el sistema sin seleccionar una etapa.
set -Eeuo pipefail
ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
VERSION=1.16.9
ETAPA=verificar
while (( $# )); do
 case "$1" in
  --version) VERSION="${2:?Falta versión}";shift 2;;
  --etapa) ETAPA="${2:?Falta etapa}";shift 2;;
  -h|--help) printf '%s\n' 'Uso: bash instalar.sh --version 1.16.8|1.16.9 --etapa verificar|fuentes|base|app|herramientas|conectores|activar-paquete';exit 0;;
  *) echo "Opción desconocida: $1" >&2;exit 2;;
 esac
done
[[ "$VERSION" == 1.16.8 || "$VERSION" == 1.16.9 ]] || { echo 'Versión no incluida.' >&2;exit 2; }
python3 "$ROOT/verificar_entrega.py"
[[ "$ETAPA" != verificar ]] || { echo 'Entrega íntegra. Consulta MANUAL_INSTALACION.md para las etapas.';exit 0; }
[[ "$ETAPA" =~ ^(fuentes|base|app|herramientas|conectores|activar-paquete)$ ]] || { echo 'Etapa desconocida.' >&2;exit 2; }
STAGE="${AEGISSOC_INSTALL_STAGE:-$ROOT/.instalacion/$VERSION}"
mkdir -p "$STAGE"
python3 - "$ROOT/AegisSOC-v$VERSION-fuentes.tar.gz" "$STAGE" <<'PY'
import tarfile,sys
from pathlib import PurePosixPath
with tarfile.open(sys.argv[1]) as t:
 for m in t.getmembers():
  p=PurePosixPath(m.name)
  if p.is_absolute() or '..' in p.parts or m.issym() or m.islnk():raise ValueError('Ruta de paquete inválida')
 t.extractall(sys.argv[2])
PY
SRC="$STAGE/AegisSOC-v$VERSION"
[[ "$ETAPA" != fuentes ]] || { printf 'Fuentes: %s\n' "$SRC";exit 0; }
[[ $EUID -eq 0 ]] || { echo 'La etapa seleccionada requiere sudo en la VM CentOS de laboratorio.' >&2;exit 1; }
[[ -r /etc/centos-release ]] && grep -q 'CentOS Stream release 10' /etc/centos-release || { echo 'Requiere CentOS Stream 10.' >&2;exit 1; }
case "$ETAPA" in
 base)
  bash "$SRC/scripts/00-preparar-centos.sh"
  bash "$SRC/scripts/10-postgresql.sh"
  bash "$SRC/scripts/25-certificado-tls.sh";;
 app)
  id aegissoc >/dev/null
  [[ -s /home/aegissoc/app.env ]] || { echo 'Ejecuta primero la etapa base.' >&2;exit 1; }
  install -d -o aegissoc -g aegissoc -m 0750 /home/aegissoc/AegisSOC_App
  rsync -a "$SRC/AegisSOC_App/" /home/aegissoc/AegisSOC_App/
  chown -R aegissoc:aegissoc /home/aegissoc/AegisSOC_App
  # La API incluye el logo desde ../frontend/public durante la compilación.
  # Prepararlo antes del primer publish evita depender de una instalación previa.
  install -d -o aegissoc -g aegissoc -m 0750 /home/aegissoc/frontend
  rsync -a "$SRC/AegisSOC_App/frontend/" /home/aegissoc/frontend/
  chown -R aegissoc:aegissoc /home/aegissoc/frontend
  bash /home/aegissoc/AegisSOC_App/install-api.sh
  bash /home/aegissoc/AegisSOC_App/create-admin.sh
  bash /home/aegissoc/AegisSOC_App/install-frontend.sh;;
 herramientas)
  [[ -n "${CHECKMK_RPM:-}" && -s "${CHECKMK_RPM}" ]] || { echo 'Define CHECKMK_RPM con el RPM EL10 de Checkmk 2.5.0p17 obtenido del proveedor.' >&2;exit 1; }
  bash "$SRC/scripts/40-wazuh.sh"
  bash "$SRC/scripts/50-ollama.sh"
  bash "$SRC/scripts/60-checkmk.sh"
  bash "$SRC/scripts/70-suricata-rsyslog.sh";;
 conectores)
  bash /home/aegissoc/AegisSOC_App/configure-connectors.sh
  bash "$SRC/scripts/90-verificar.sh";;
 activar-paquete)
  [[ -s /home/aegissoc/app.env ]] || { echo 'Se requiere una instalación existente.' >&2;exit 1; }
  case "$VERSION" in
   1.16.8) NAME=aegissoc-20261108T175343Z-182409e7e17b;;
   1.16.9) NAME=aegissoc-20261108T230717Z-72ff2afb4c38;;
  esac
  tar -xzf "$ROOT/$NAME.tar.gz" -C "$STAGE"
  bash "$STAGE/$NAME/activate.sh";;
esac

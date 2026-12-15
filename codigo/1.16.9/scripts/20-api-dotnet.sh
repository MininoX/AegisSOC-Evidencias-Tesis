#!/usr/bin/env bash
set -Eeuo pipefail
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/common.sh"
require_root
if [[ -x /home/aegissoc/AegisSOC_App/install-api.sh ]]; then
  exec bash /home/aegissoc/AegisSOC_App/install-api.sh
fi
echo "Falta /home/aegissoc/AegisSOC_App/install-api.sh. Copia primero el paquete AegisSOC_App y luego ejecuta este script." >&2
exit 1

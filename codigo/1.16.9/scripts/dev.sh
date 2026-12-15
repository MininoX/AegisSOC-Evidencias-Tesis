#!/usr/bin/env bash
set -Eeuo pipefail
ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
STATE="${XDG_STATE_HOME:-$HOME/.local/state}/aegissoc"
ENV_FILE="${AEGISSOC_DEV_ENV:-$HOME/.config/aegissoc/dev.env}"
mkdir -p "$STATE"
chmod 700 "$STATE"
load_env(){
 [[ -r "$ENV_FILE" ]] || { echo "Falta $ENV_FILE" >&2; exit 1; }
 set -a; source "$ENV_FILE"; set +a
 case "${POSTGRES_HOST:-127.0.0.1}" in 127.0.0.1|localhost|::1) ;; *) echo 'Desarrollo requiere PostgreSQL local.' >&2; exit 1;; esac
 export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:8080 AEGISSOC_DATABASE_LOCATION=local
 export AEGISSOC_RUN_COLLECTORS="${AEGISSOC_RUN_COLLECTORS:-true}"
}
stop(){
 for name in api frontend; do
  if [[ -s "$STATE/$name.pid" ]]; then
   task_pid="$(cat "$STATE/$name.pid")"
   if [[ "$task_pid" =~ ^[0-9]+$ ]] && kill -0 "$task_pid" 2>/dev/null; then
    actual_cwd="$(readlink "/proc/$task_pid/cwd" 2>/dev/null || true)"
    if [[ "$actual_cwd" == "$ROOT"* ]]; then
     kill -TERM -- "-$task_pid" 2>/dev/null || true
     for _ in {1..30}; do if ! kill -0 "$task_pid" 2>/dev/null; then break; fi; sleep 0.1; done
    fi
   fi
   rm -f "$STATE/$name.pid"
  fi
 done
}
case "${1:-start}" in
 start)
  load_env
  for port in 8080 4200; do
   if ss -ltnH | awk '{print $4}' | grep -Eq ":${port}$"; then echo "El puerto $port está ocupado. Usa $0 stop si lo inició este script." >&2; exit 1; fi
  done
  dotnet build "$ROOT/AegisSOC_App/api/AegisSoc.Api.csproj" --nologo
  (cd "$ROOT/AegisSOC_App/api"; nohup setsid dotnet bin/Debug/net10.0/AegisSoc.Api.dll > "$STATE/api.log" 2>&1 & echo $! > "$STATE/api.pid")
  (cd "$ROOT/AegisSOC_App/frontend"; nohup setsid npm start -- --host 127.0.0.1 > "$STATE/frontend.log" 2>&1 & echo $! > "$STATE/frontend.pid")
  for _ in {1..30}; do
   if curl -fsS http://127.0.0.1:8080/health >/dev/null 2>&1 && curl -fsS http://127.0.0.1:4200/ >/dev/null 2>&1; then echo 'AegisSOC: http://localhost:4200'; echo "Logs: $STATE"; exit 0; fi
   sleep 1
  done
  echo "No se completó el arranque. Revisa $STATE/api.log y frontend.log" >&2; exit 1;;
 stop) stop;;
 restart) stop; exec "$0" start;;
 status) for name in api frontend; do if [[ -s "$STATE/$name.pid" ]] && kill -0 "$(cat "$STATE/$name.pid")" 2>/dev/null; then echo "$name: activo"; else echo "$name: detenido"; fi; done;;
 *) echo "Uso: $0 {start|stop|restart|status}" >&2; exit 1;;
esac

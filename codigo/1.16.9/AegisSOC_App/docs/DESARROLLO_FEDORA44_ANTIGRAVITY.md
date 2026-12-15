# Entorno de desarrollo AegisSOC en Fedora 44 con Antigravity IDE

Esta guía prepara una copia de desarrollo en el notebook. La API y Angular corren en Fedora; PostgreSQL usa una base local `aegissoc_dev`. El trabajador de integraciones está activo también en `Development`: consulta las mismas fuentes del laboratorio y escribe solo en PostgreSQL local. Wazuh/Suricata se leen en CentOS mediante SSH; Checkmk, VMware y Ollama se consultan con sus conectores habituales.

```text
Antigravity IDE
  └── ~/Proyectos/AegisSOC-dev
      ├── scripts/                 SQL inicial y recursos de despliegue
      └── AegisSOC_App/
          ├── api/                 ASP.NET Core 10 → PostgreSQL local
          ├── database/            migraciones versionadas
          └── frontend/            Angular 21 → proxy /api → API local
```

## 1. Instalar herramientas de Fedora

Actualiza Fedora e instala utilidades, PostgreSQL y .NET 10 SDK:

```bash
sudo dnf upgrade --refresh
sudo dnf install -y git curl wget tar unzip zip gcc-c++ make jq \
  postgresql-server postgresql-contrib dotnet-sdk-10.0
```

Comprueba .NET:

```bash
dotnet --info
dotnet --list-sdks
```

Microsoft lista Fedora 44 como compatible con .NET 10 y documenta la instalación del SDK con `dnf install dotnet-sdk-10.0`.

## 2. Instalar Node.js para Angular 21

El proyecto usa Angular 21. Sus versiones compatibles de Node son `20.19+`, `22.12+` o `24.x`; se recomienda Node 22 LTS. Instálalo solo para tu usuario con nvm, para no afectar los Node del sistema:

```bash
curl -o- https://raw.githubusercontent.com/nvm-sh/nvm/v0.40.3/install.sh | bash
source ~/.bashrc
nvm install 22
nvm alias default 22
node --version
npm --version
```

Asegúrate de que `node --version` muestre `v22.12.0` o posterior dentro de la serie 22. Angular 21 necesita TypeScript 5.9; el `package.json` ya fija una versión compatible. No instales Angular CLI global: el proyecto incluye su CLI local.

## 3. Instalar Antigravity IDE

1. Abre [la descarga oficial de Antigravity](https://antigravity.google/download/linux) y elige **Antigravity IDE → Linux x64** para un notebook x86_64. Fedora 44 supera los requisitos Linux publicados por Google (`glibc >= 2.28` y `glibcxx >= 3.4.25`).
2. Guarda el `.tar.gz` descargado en `~/Downloads` y extráelo en tu carpeta de aplicaciones:

   ```bash
   mkdir -p ~/.local/opt/antigravity
   tar -xzf ~/Downloads/Antigravity.tar.gz -C ~/.local/opt/antigravity
   find ~/.local/opt/antigravity -type f -name Antigravity -perm -111 -print
   ```

3. Ejecuta el archivo `Antigravity` que muestra `find`. El primer inicio puede pedir autenticación y configuración del IDE.

Google también publica un RPM/repositorio para versiones anteriores; para una instalación nueva usa el paquete Linux de la página oficial de descarga y no agregues repositorios antiguos.

## 4. Preparar el código de desarrollo

Copia el paquete completo v16 al notebook (por USB o transferencia segura). Extrae los directorios de fuentes, no trabajes desde dentro del ZIP:

```bash
mkdir -p ~/Proyectos/AegisSOC-dev
unzip -o ~/Downloads/AegisSOC_Deploy_CentOS_Stream10_v16.zip \
  -d ~/Proyectos/AegisSOC-dev
cd ~/Proyectos/AegisSOC-dev
```

La carpeta debe contener `scripts/` y `AegisSOC_App/`. Abre esa carpeta raíz en Antigravity usando **Open Folder**. Inicializa Git para revisar y revertir cambios:

```bash
git init
cat > .gitignore <<'EOF'
**/node_modules/
**/dist/
**/bin/
**/obj/
**/.angular/
**/.keys/
.env
.env.*
app.env
secrets/
backups/
*.dump
EOF
git add .gitignore scripts AegisSOC_App
git -c user.name="AegisSOC local" -c user.email="aegissoc@localhost" commit -m "Base local de desarrollo AegisSOC"
```

No guardes contraseñas, secretos VMware/Checkmk ni archivos de entorno en Git.

## 5. Crear PostgreSQL local de desarrollo

Instala e inicia PostgreSQL:

```bash
sudo postgresql-setup --initdb
sudo systemctl enable --now postgresql
sudo systemctl status postgresql --no-pager
```

Crea el rol y una base separada para desarrollo. En `\password` PostgreSQL te pedirá la contraseña sin mostrarla:

```bash
sudo -u postgres psql
```

Dentro de `psql`:

```sql
CREATE ROLE aegissoc LOGIN;
\password aegissoc
CREATE DATABASE aegissoc_dev OWNER aegissoc;
\q
```

Aplica el esquema y las migraciones desde la raíz `~/Proyectos/AegisSOC-dev`:

```bash
sudo -u postgres psql -d aegissoc_dev -v ON_ERROR_STOP=1 \
  -f scripts/001_init.sql
for migration in AegisSOC_App/database/*.sql; do
  sudo -u postgres psql -d aegissoc_dev -v ON_ERROR_STOP=1 -f "$migration"
done
```

El archivo inicial instala `pgcrypto`; `postgresql-contrib` proporciona sus archivos de extensión. La migración 003 carga reglas e integraciones de laboratorio. Las plantillas iniciales se cargan según cada migración. Habilita las integraciones en la base local después de configurar sus direcciones y secretos locales. El trabajador sí se ejecuta en desarrollo.

## 6. Crear configuración local de la API

Crea un archivo de entorno fuera del proyecto y limita su lectura:

```bash
mkdir -p ~/.config/aegissoc
chmod 700 ~/.config/aegissoc
nano ~/.config/aegissoc/dev.env
chmod 600 ~/.config/aegissoc/dev.env
```

Agrega estas variables y reemplaza `PON_AQUI_LA_MISMA_CLAVE_DE_POSTGRES` por la contraseña creada con `\password`:

```bash
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS=http://127.0.0.1:8080
export POSTGRES_HOST=127.0.0.1
export POSTGRES_DB=aegissoc_dev
export POSTGRES_USER=aegissoc
export POSTGRES_PASSWORD='PON_AQUI_LA_MISMA_CLAVE_DE_POSTGRES'
export AEGISSOC_RUN_COLLECTORS=true
export AEGISSOC_REMOTE_LOG_SSH=minino@192.168.254.5
export AEGISSOC_DATABASE_LOCATION=local
export OLLAMA_BASE_URL=http://192.168.254.5:11434
export OLLAMA_MODEL=qwen3:4b-instruct-2507-q4_K_M
export OLLAMA_TIMEOUT_SECONDS=600
```

Si tu servidor Ollama usa otro modelo, cámbialo por el nombre exacto que devuelve `ollama list` en CentOS. `OLLAMA_TIMEOUT_SECONDS` es opcional, acepta de 60 a 1800 segundos y por defecto es 600. Para desarrollo sin acceso al laboratorio, instala Ollama localmente y cambia `OLLAMA_BASE_URL` a `http://127.0.0.1:11434`.

El modo `Development` guarda las claves Data Protection en `api/.keys`, usa cookies aptas para `localhost` por HTTP y arranca `IntegrationWorker`, salvo que se indique explícitamente `AEGISSOC_RUN_COLLECTORS=false` para pruebas aisladas. Fuera de Development, la API mantiene HTTPS obligatorio para las cookies y arranca el trabajador como antes.

## 7. Crear el administrador y ejecutar la API

Desde la raíz del proyecto:

```bash
source ~/.config/aegissoc/dev.env
cd AegisSOC_App/api
dotnet restore
dotnet run --project AegisSoc.Api.csproj -- bootstrap-admin
```

El bootstrap pide usuario, nombre y contraseña de administrador (14 caracteres o más). Luego inicia la API en esa misma terminal:

```bash
dotnet run --project AegisSoc.Api.csproj
```

Comprueba en otra terminal:

```bash
curl -i http://127.0.0.1:8080/health
```

Debe responder HTTP 200 y `{"status":"ok","database":"ok"}`.

## 8. Ejecutar Angular con proxy local

En otra terminal:

```bash
cd ~/Proyectos/AegisSOC-dev/AegisSOC_App/frontend
npm ci --no-audit --no-fund
npm start -- --proxy-config proxy.conf.json --host 127.0.0.1
```

Abre `http://localhost:4200` e inicia sesión con el administrador que creaste. `proxy.conf.json` reenvía `/api` a `http://127.0.0.1:8080`; el navegador conserva cookies de sesión en el mismo origen local. Cada POST/PUT/DELETE obtiene un token CSRF nuevo y lo envía junto con la cookie. Mantén la URL del navegador siempre como `http://localhost:4200`; no alternes entre `localhost` y `127.0.0.1` porque el navegador los trata como sitios distintos.

## 9. Conectar IA y generar evidencia de desarrollo

Desde el notebook, comprueba que Ollama de CentOS es accesible por LAN:

```bash
curl -fsS http://192.168.254.5:11434/api/tags
```

En CentOS confirma que el modelo esté instalado:

```bash
ollama list
```

El valor de `OLLAMA_MODEL` en `~/.config/aegissoc/dev.env` debe coincidir exactamente. Para probar el asistente, crea un evento de prueba en la base local o recibe uno mediante un conector configurado para desarrollo, abre **Análisis IA**, elige **Evento individual** y ejecuta el análisis. Con `AEGISSOC_RUN_COLLECTORS=true`, el proceso local consulta las fuentes del laboratorio y actualiza su propia base. No escribe en la base de CentOS. No uses la base productiva como POSTGRES_DB/HOST de desarrollo; API y lanzador rechazan hosts PostgreSQL no locales en Development.

## 10. Ciclo de trabajo en Antigravity

- Abre el directorio raíz del proyecto para que el agente vea API, frontend, migraciones y scripts.
- Usa el panel Agent para pedir cambios concretos, por ejemplo: “agrega un filtro de categoría en Eventos y conserva las reglas RBAC actuales”.
- Revisa el diff de cada archivo antes de aceptarlo; mantén los secretos fuera del workspace.
- API: ejecuta `dotnet build AegisSOC_App/api/AegisSoc.Api.csproj` desde la raíz.
- Angular: ejecuta `npx ng build --configuration production` desde `AegisSOC_App/frontend`.
- Antes de publicar a CentOS, genera un ZIP de despliegue después de revisar cambios y migraciones. Despliega allí con `update.sh`; no conectes el backend local a la base productiva.

## 11. Problemas comunes

| Síntoma | Revisión |
|---|---|
| `dotnet-sdk-10.0` no aparece | Ejecuta `sudo dnf upgrade --refresh`; verifica repositorios habilitados de Fedora y `dnf info dotnet-sdk-10.0`. Microsoft lista Fedora 44 como soportado. |
| Angular dice que Node no es compatible | `nvm use 22` y verifica Node `22.12+`; abre una terminal nueva si `nvm` no carga. |
| `pgcrypto.control` no existe | Instala `postgresql-contrib`; confirma `CREATE EXTENSION pgcrypto` ejecutado con privilegios de postgres en el esquema inicial. |
| `/health` devuelve 503 | Revisa `systemctl status postgresql`, `POSTGRES_PASSWORD` y que ejecutaste todas las migraciones 001–010. |
| La API no crea `.keys` | Ejecuta desde tu usuario y verifica permisos de escritura en `AegisSOC_App/api`; no uses `sudo dotnet run`. |
| CSRF falla en localhost | Confirma `ASPNETCORE_ENVIRONMENT=Development`, abre la aplicación como `http://localhost:4200` (no mezcles `localhost` con `127.0.0.1`) y vuelve a iniciar sesión. |
| Análisis IA dice que Ollama no responde | Desde Fedora prueba `/api/tags`, revisa IP/ruta/firewalld de CentOS y que `OLLAMA_MODEL` exista en `ollama list`. |
| Análisis IA excede el tiempo máximo | Revisa que el modelo termine una generación en Ollama y configura `OLLAMA_TIMEOUT_SECONDS` (60–1800; predeterminado 600) en `~/.config/aegissoc/dev.env`. En el servidor, vuelve a ejecutar `install-frontend.sh` para aplicar también el timeout ampliado de Nginx. |
| Incidentes/datos faltantes en el entorno nuevo | Es normal: PostgreSQL local está vacío. Copia solo datos anonimizados de desarrollo o crea fixtures; no conectes colecciones productivas al DB dev. |

## Referencias oficiales

- [Google Antigravity: descarga para Linux](https://antigravity.google/download/linux)
- [Google Antigravity: guía de inicio e instalación](https://antigravity.google/docs/getting-started?tab=cli)
- [Microsoft: instalar .NET en Fedora](https://learn.microsoft.com/en-us/dotnet/core/install/linux-fedora)
- [Angular: compatibilidad Node.js / TypeScript / RxJS](https://angular.dev/reference/versions)
- [Angular: instalación local](https://angular.dev/installation)
- [nvm-sh/nvm: instalador y documentación](https://github.com/nvm-sh/nvm)

## Arranque conectado con un solo comando

Carga los secretos de PostgreSQL en `~/.config/aegissoc/dev.env` y configura `AEGISSOC_REMOTE_LOG_SSH=minino@192.168.254.5`. La cuenta SSH debe poder ejecutar `sudo -n python3` para leer los dos archivos de logs. La clave y la entrada de `known_hosts` deben estar configuradas previamente: el lector utiliza BatchMode y StrictHostKeyChecking y no acepta hosts nuevos de forma automática.

Desde la raíz:

```bash
scripts/dev.sh start
scripts/dev.sh status
# Cuando necesites reiniciar:
scripts/dev.sh restart
# Para detener ambos procesos:
scripts/dev.sh stop
```

Los logs y PID se guardan en `~/.local/state/aegissoc/`. La base permanece en el equipo local. Los archivos de credenciales de Checkmk/VMware permanecen fuera de Git; los colectores no los obtienen desde la base de producción.

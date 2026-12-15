# AegisSOC · Consola Angular

Consola web en español para observar el laboratorio AegisSOC y administrar sus componentes según rol. Está preparada para Angular 21, Node compatible y publicación estática con el Nginx HTTPS del laboratorio.

## Módulos de la interfaz

- Inicio de sesión, sesión de servidor y validación del rol.
- Dashboard con resumen de incidentes, eventos críticos, activos y estado de fuentes.
- Eventos, incidentes, activos, integraciones, reglas de correlación y análisis IA.
- Reportes operacionales CSV/JSON/PDF con periodo.
- Administración exclusiva: usuarios/roles, auditoría y configuración.
- Formularios de altas, cambios y bajas para módulos administrables; filtros, búsqueda y exportación CSV.

El prototipo incorpora tres roles: `admin`, `operator` y `viewer`. El administrador gestiona configuración; Operador SOC atiende casos y genera reportes dentro de su alcance; Consulta accede a la información autorizada en modo de lectura. La interfaz no sustituye autorización de servidor.

## Componentes de esta entrega

Este paquete añade la API ASP.NET Core que faltaba: autenticación de cookie `HttpOnly`, roles autorizados en servidor, bloqueo temporal tras intentos fallidos, rotación y validación de sesión, token anti-CSRF, auditoría de operaciones y comando local de bootstrap. La primera cuenta administradora se crea interactivamente en la consola de la VM; no hay contraseña fija ni endpoint web de bootstrap.

La API sirve dashboard, eventos, incidentes, activos, reglas, integraciones, usuarios, configuración, auditoría y reportes. El administrador puede pedir a Ollama un análisis de un incidente correlacionado o de eventos seleccionados, incluso antes de que exista un incidente; el resultado y la evidencia usada quedan registrados para revisión humana. Los colectores nativos consultan cada tipo de fuente de forma independiente: red, Wazuh, Checkmk y VMware cada 2 segundos por defecto; salud de Ollama cada 30 segundos. El motor evalúa catorce plantillas de correlación cada segundo. VMware vCenter/ESXi es opcional. Las plantillas nacen deshabilitadas: tras actualizar hay que ejecutar `configure-connectors.sh` con permisos de root y completar el secreto de automatización Checkmk. Revisa [`docs/INTEGRATIONS_AND_CORRELATION.md`](docs/INTEGRATIONS_AND_CORRELATION.md) para precondiciones, comandos, fuentes, reglas y límites.

El panel diferencia `Deshabilitada`, `Sin verificar`, `Degradada`, `Sin conexión` y `Operativa`. “Operativa” significa que el colector pudo consultar el endpoint/archivo. La hora del último evento se muestra aparte: una fuente conectada sin alertas recientes puede estar operativa y no tener eventos nuevos.

Dashboard y módulos de registros consultan la API automáticamente cada 2 segundos mientras la pestaña está visible y al volver a enfocar la ventana. Los intervalos del servidor son configurables. Es actualización periódica: la latencia depende también de los chequeos de la herramienta, la red y la carga, y no tiene un máximo garantizado. El encabezado de cada vista muestra la hora de su última respuesta, y las fuentes muestran última revisión y último evento.

## Despliegue en la VM CentOS Stream 10

Valores del laboratorio actual: `aegissoc.test`, `192.168.254.5`, cuenta de aplicación `aegissoc`, home `/home/aegissoc`; Nginx TLS por 443 y API local mediante `/api/` hacia `127.0.0.1:8080`. La interfaz no necesita exponer un puerto nuevo.

### 1. Preparar y verificar el host

Ejecuta `00-preparar-centos.sh` y `10-postgresql.sh` como root vía `sudo bash`. No uses la cuenta `aegissoc` para administrar el host. No instales la API anterior con `20-api-dotnet.sh`: el instalador de este paquete la reemplaza por la versión con autenticación y RBAC. Antes de compilar Angular debe estar instalado Node compatible con Angular 21: Node `20.19+`, `22.12+` o `24.x`; la referencia probada en la guía es Node 22.23.2.

### 2. Resolver el nombre desde el computador de prueba

Configura el DNS de laboratorio o agrega en el archivo hosts del cliente:

```text
192.168.254.5  aegissoc.test
```

Comprueba que `https://aegissoc.test/health` resuelva y que el certificado sea confiable. La URL por IP funciona para una prueba, pero el certificado debe incluir la IP o el navegador mostrará una advertencia.

### 3. Copiar el paquete al home de servicio

Descomprime el ZIP en la VM o copia el directorio `AegisSOC_App` completo. Por ejemplo, si quedó temporalmente en `/tmp`:

```bash
sudo install -d -o aegissoc -g aegissoc -m 0750 /home/aegissoc/AegisSOC_App
sudo rsync -a /tmp/AegisSOC_App/ /home/aegissoc/AegisSOC_App/
sudo chown -R aegissoc:aegissoc /home/aegissoc/AegisSOC_App
```

Los instaladores requieren privilegios de root. Los procesos de compilación y servicio se ejecutan con el usuario `aegissoc`. No copies `node_modules` desde otro sistema operativo.

### 4. Crear el certificado TLS

El sitio Angular usa HTTPS y el instalador verifica que este certificado exista. Ejecuta primero:

```bash
sudo bash /ruta/al/paquete/scripts/25-certificado-tls.sh
```

El certificado es autofirmado para el laboratorio; instala su certificado público como confiable en el equipo cliente.

### 5. Instalar y arrancar la API

```bash
sudo bash /home/aegissoc/AegisSOC_App/install-api.sh
sudo systemctl status aegissoc-api --no-pager
curl http://127.0.0.1:8080/health
```

El instalador aplica las migraciones `002` a `010`, publica .NET 10, crea el almacenamiento persistente de claves de sesión bajo `/home/aegissoc/secrets/dpkeys` y actualiza `aegissoc-api.service`. El trabajador corre dentro de este servicio. La API solo escucha en loopback por `ASPNETCORE_URLS`; no abras el puerto 8080 en firewalld. Las migraciones requieren `001_init.sql` aplicado previamente con `10-postgresql.sh`.

### 6. Crear el primer administrador

```bash
sudo bash /home/aegissoc/AegisSOC_App/create-admin.sh
```

Escribe el nombre de usuario, nombre visible y una contraseña de al menos 14 caracteres cuando el asistente lo solicite. La contraseña no se muestra en pantalla y se guarda como hash PBKDF2 con salt. Anótala en un gestor de contraseñas; no se puede recuperar desde la base.

### 7. Compilar y publicar Angular

El instalador de este paquete se ejecuta como root mediante `sudo`, compila Angular con `runuser` como `aegissoc` y publica el build en `/usr/share/nginx/aegissoc`. También escribe el bloque Nginx para HTTPS, health y el proxy de `/api/` a localhost:8080:

```bash
sudo bash /home/aegissoc/AegisSOC_App/install-frontend.sh
sudo nginx -t
sudo systemctl reload nginx
```

El script usa `npm ci` con el lockfile, compila en modo producción y configura la ruta `/api/` como proxy a localhost:8080. No ejecutes simultáneamente el script anterior `30-angular-nginx.sh`; el instalador del paquete ya configura el mismo sitio. No hace falta iniciar el `httpd` del sistema para publicar Angular.

### Activar conectores y correlación

Cuando la API, Angular, Wazuh, Checkmk, Ollama y el receptor rsyslog estén activos, configura la cuenta de automatización de Checkmk y ejecuta:

```bash
sudo bash /home/aegissoc/AegisSOC_App/configure-connectors.sh
```

Este asistente revisa archivos, permisos, servicios y endpoints; pide el secreto de Checkmk sin mostrarlo, habilita los cuatro conectores locales y las reglas iniciales. VMware se configura solo si existe un vCenter compatible. La guía detallada está en [`docs/INTEGRATIONS_AND_CORRELATION.md`](docs/INTEGRATIONS_AND_CORRELATION.md).

### Actualizar una instalación existente

No vuelvas a ejecutar la preparación de CentOS ni los instaladores de PostgreSQL, Wazuh, Checkmk, Ollama o Suricata. Copia el nuevo `AegisSOC_App/` del ZIP a la carpeta actual de la aplicación **sin borrar los secretos ni `app.env`**, y luego ejecuta el actualizador:

```bash
sudo rsync -a /ruta/al/paquete/AegisSOC_App/ /home/aegissoc/AegisSOC_App/
sudo chown -R aegissoc:aegissoc /home/aegissoc/AegisSOC_App
sudo bash /home/aegissoc/AegisSOC_App/update.sh
```

`update.sh` genera un respaldo PostgreSQL en `/home/aegissoc/backups/`, aplica migraciones idempotentes, agrega las plantillas que no existan, publica la API y Angular y recarga los servicios de AegisSOC/Nginx. Los registros existentes no se sobrescriben por la migración de plantillas. Requiere .NET SDK y Node ya instalados y genera una copia previa de la base; no actualiza paquetes del sistema ni reinicia las herramientas externas. Tras el cambio, abre `https://aegissoc.test/` y comprueba `/health`, inicio de sesión, Integraciones y Reglas.

### 8. Comprobar acceso y permisos

Abre [`https://aegissoc.test/`](https://aegissoc.test/) desde un equipo de la LAN. Comprueba `/health`, inicio y cierre de sesión, caducidad de sesión, respuesta 401 sin sesión, 403 al intentar una acción admin con rol viewer, consulta de cada módulo, filtros, exportación y registro de auditoría. Repite después de reiniciar Nginx y la API. No uses datos reales hasta verificar retención, redacción de secretos y control de acceso del servidor.

## Desarrollo local

En un entorno Node compatible con Angular 21:

```bash
cd AegisSOC_App/frontend
npm ci
npm start
```

Para desarrollar desde Fedora 44 con Antigravity IDE, sigue [`docs/DESARROLLO_FEDORA44_ANTIGRAVITY.md`](docs/DESARROLLO_FEDORA44_ANTIGRAVITY.md). La guía incluye API y Angular locales, PostgreSQL separado, proxy de mismo origen, Ollama remoto y protección CSRF. No desactives la autenticación para solucionar errores de CORS; en el despliegue CentOS Angular y API comparten origen HTTPS.

## Archivos

- `frontend/`: aplicación Angular standalone.
- `api/`: ASP.NET Core 10 API con autenticación, autorización y endpoints del prototipo.
- `database/002_security_and_admin.sql`: tablas para usuarios, integraciones y ajustes.
- `database/003_seed_integrations_rules.sql`: plantillas de integraciones y reglas iniciales.
- `database/004_collectors_and_correlation.sql`: checkpoints de lectura, estados de hosts/servicios y control de deduplicación de reglas.
- `database/005_integration_diagnostics.sql`: último error de cada conector, visible para facilitar el diagnóstico.
- `database/006_asset_provenance.sql`: fuente de descubrimiento de cada activo, aunque no exista un evento de cambio.
- `database/007_inventory_and_checkmk_severity.sql`: conteo de hosts/VMs e interpretación de alertas CRIT de Checkmk.
- `database/008_ai_ad_hoc_analysis.sql`: permite guardar análisis IA de eventos que aún no pertenecen a un incidente.
- `database/009_expanded_incident_rules.sql`: agrega incidentes automáticos de Wazuh, Checkmk y VMware; la vista Correlación muestra también la condición de cada regla.
- `database/010_operator_experience.sql`: comentarios de casos, evidencia consumida, diagnóstico de recepción y cola persistente de IA.
- `api/IntegrationWorker.cs`: recolectores nativos y motor de correlación, ejecutados por `aegissoc-api`.
- `configure-connectors.sh`: preconfigura y habilita conectores locales y reglas; guarda el secreto Checkmk fuera de PostgreSQL.
- `docs/INTEGRATIONS_AND_CORRELATION.md`: parámetros y semántica de las integraciones/reglas iniciales.
- `install-api.sh`, `install-frontend.sh`, `update.sh`, `create-admin.sh`: instalación, actualización incremental y bootstrap local.
- `docs/API_RBAC_CONTRACT.md`: endpoints, roles, controles y objetos requeridos.

## Alcance de esta entrega

La consola permite consultar análisis registrados; el administrador puede analizar un evento individual o un incidente con Ollama tras instalar el modelo configurado en `OLLAMA_MODEL`. El filtro de Eventos permite limitar la tabla por fuente de integración. El sistema guarda sugerencias, no ejecuta recomendaciones. Los colectores no hacen respuesta activa ni notificaciones. La correlación crea incidentes y enlaza evidencia, pero cada regla debe calibrarse con los logs reales del laboratorio antes de usar sus resultados como conclusiones.

## Experiencia de operación y desarrollo conectado

La consola incorpora formularios guiados, fichas con evidencia relacionada y bitácora de incidentes, búsqueda/paginación en servidor, simulación de reglas compatibles, revisión de IA y exportación CSV/JSON/PDF. El análisis IA se ejecuta como trabajo persistente; POST generate devuelve 202 con un ID de trabajo.

La copia de desarrollo consulta las mismas fuentes del laboratorio y guarda los resultados exclusivamente en PostgreSQL local. `scripts/dev.sh start` carga el entorno privado, inicia API y Angular y publica `http://localhost:4200`. Usa `scripts/dev.sh stop`, `restart` o `status` para controlarlos. La lectura remota de Wazuh/Suricata usa SSH con verificación estricta de host; no modifica CentOS. Consulta [cambios y validación](docs/CAMBIOS_OPERACION_2026-11-01.md).

Los parámetros efectivos se muestran en Configuración y se administran mediante el archivo de entorno, con explicación de su efecto. La retención está desactivada de forma predeterminada (`AEGISSOC_RETENTION_DAYS=0`); un valor positivo elimina por lotes únicamente eventos antiguos sin incidentes ni análisis relacionados.

Pruebas locales (con variables PostgreSQL cargadas y acceso administrativo a PostgreSQL local):

```bash
dotnet run --project AegisSOC_App/tests/Checks.csproj
python3 AegisSOC_App/tests/integration.py
```

Las pruebas de integración crean y destruyen bases con prefijo `aegissoc_check_`; no usan la base de desarrollo para sus fixtures. La actualización de CentOS prepara builds antes de activar, usa directorios versionados y restaura enlaces anteriores si falla la comprobación. Estas rutas de despliegue requieren ensayo en CentOS antes de publicar; los cambios de esta revisión se aplicaron solo a desarrollo.

## Correcciones frente a los objetivos de la tesis

La versión 1.16.8 incorpora filtros de consulta que aprovechan índices, adquisición y refresco cada segundo, y conserva los ciclos independientes y alias de 1.16.5 y delimita la correlación de seguridad con Checkmk al periodo anterior a la recuperación del mismo host/servicio. Incluye 30 ejecuciones simuladas y diez ciclos reales de disponibilidad, diez de conectividad de un endpoint y diez de seguridad diagnóstica con contexto conservado, con evidencia y límites de medición. Consulta [trazabilidad, resultados y pendientes](docs/OBJETIVOS_TESIS_2026-11-08.md). La [validación real en Chrome](docs/validation/VISIBILIDAD_NAVEGADOR_2026-11-08.md) mide diez repeticiones nuevas de seguridad y diez de disponibilidad; sus medianas refinadas quedan bajo cinco segundos, con máximos y límites explícitos. Faltan resolver el corte de segmento y SUS con participantes reales; los resultados previos desfavorables se conservan. El [kit SUS](docs/usability/LEEME.md) ya incluye cuestionario y procedimiento.

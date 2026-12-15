# AegisSOC · instalación del laboratorio CentOS Stream 10

Configuración objetivo: pfSense `192.168.254.1` con Suricata; VM CentOS Stream 10 `192.168.254.5`, nombre `aegissoc.test`, usuario de servicio `aegissoc`, home `/home/aegissoc`. Instalación nativa; sin Docker ni Podman.

## Orden de instalación

1. Copia/descomprime en la VM los directorios `scripts/` y `AegisSOC_App/`. Conserva la estructura completa del paquete.
2. Ejecuta preparación y base de datos desde la carpeta `scripts/`:

   ```bash
   sudo bash 00-preparar-centos.sh
   sudo bash 10-postgresql.sh
   sudo bash 25-certificado-tls.sh
   ```

3. Copia la app a la ruta prevista y crea la primera cuenta de administrador:

   ```bash
   sudo install -d -o aegissoc -g aegissoc -m 0750 /home/aegissoc/AegisSOC_App
   sudo rsync -a AegisSOC_App/ /home/aegissoc/AegisSOC_App/
   sudo chown -R aegissoc:aegissoc /home/aegissoc/AegisSOC_App
   sudo bash /home/aegissoc/AegisSOC_App/install-api.sh
   sudo bash /home/aegissoc/AegisSOC_App/create-admin.sh
   sudo bash /home/aegissoc/AegisSOC_App/install-frontend.sh
   ```

   `install-api.sh` aplica la migración de seguridad, publica .NET 10 y crea el servicio systemd. `install-frontend.sh` instala dependencias Angular, compila y configura Nginx HTTPS. No ejecutes `20-api-dotnet.sh` ni `30-angular-nginx.sh` para esta app: son scripts de compatibilidad con la estructura anterior.

4. Instala las herramientas del laboratorio si corresponde: Wazuh `40-wazuh.sh`, Ollama `50-ollama.sh`, Checkmk `60-checkmk.sh`, recepción syslog `70-suricata-rsyslog.sh`. Wazuh publica su dashboard en TCP/5601 para dejar TCP/443 a Nginx/AegisSOC; su script abre TCP/1514 y TCP/1515 para agentes, limitados a la LAN. Para Checkmk, importa el RPM EL10 x86_64 incluido por separado. Después de `update.sh`, ejecuta `AegisSOC_App/configure-connectors.sh` con el usuario root, con credencial de automatización Checkmk disponible. El script verifica que estén listas las dependencias antes de activar conectores.
5. Comprueba estado y puertos con `sudo bash 90-verificar.sh`. Los puertos externos que habilita `00-preparar-centos.sh` quedan limitados a la LAN: TCP 22, 443, 5000, 5601 y 11434; UDP/514 solo desde pfSense `.1`. La API 8080 y PostgreSQL 5432 escuchan únicamente en loopback.

## Usuarios y permisos

- `admin`: administración de usuarios, activos, incidentes, reglas, integraciones y configuración; consulta auditoría y genera reportes.
- `viewer`: lectura de operación y exportación de reportes operacionales; sin cambios administrativos ni auditoría.
- La API verifica roles en cada endpoint. El guard de Angular solo cambia la interfaz y no es el mecanismo de seguridad.
- La sesión usa cookie segura HttpOnly, SameSite Strict, expiración limitada, claves Data Protection persistentes y token CSRF para operaciones mutables. Las claves quedan en `/home/aegissoc/secrets/dpkeys` con acceso del usuario `aegissoc`.
- Cambia credenciales desde la administración. La API bloquea temporalmente cuentas tras intentos incorrectos; un administrador puede reactivar/resetear una cuenta.

## Direcciones de prueba

Agrega en el equipo cliente `192.168.254.5 aegissoc.test` si no hay DNS local. Confía el certificado TLS de laboratorio.

| Componente | URL |
|---|---|
| AegisSOC | `https://aegissoc.test/` |
| AegisSOC por IP | `https://192.168.254.5/` |
| Estado API/PostgreSQL | `https://aegissoc.test/health` |
| Wazuh Dashboard | `https://192.168.254.5:5601/` |
| Checkmk | `http://192.168.254.5:5000/aegissoc_monitor/` |
| Ollama tags (LAN) | `http://192.168.254.5:11434/api/tags` |

El endpoint de ingesta `POST /api/v1/events` ahora exige sesión admin y protección CSRF. Inicia sesión en la consola antes de probarlo con un cliente HTTP. No uses el curl anónimo que aparecía en la versión anterior de esta guía.

## Alcance funcional actual

La API implementa usuarios/roles, inicio/cierre de sesión, dashboard, lectura/ingesta, gestión de incidentes y activos, reglas, integraciones, auditoría y reportes. Incluye un trabajador nativo que revisa pfSense/Suricata, alertas JSON Wazuh, API REST Checkmk y salud/modelos Ollama; además evalúa reglas cada 15 segundos. Angular consulta cada 10 segundos. VMware es opcional y requiere vCenter/ESXi y credenciales locales. El análisis IA requiere un modelo Ollama instalado; sus recomendaciones no ejecutan acciones.

`AegisSOC_App/database/003_seed_integrations_rules.sql` agrega cinco plantillas de integración y cinco reglas deshabilitadas. Las migraciones 004–009 crean checkpoints, diagnósticos, atribución de activos, conteo de inventario, severidad correcta de Checkmk, análisis IA ad hoc y nueve reglas adicionales de incidentes Wazuh/Checkmk/VMware, para un total de catorce reglas. Las reglas nuevas se activan al aplicar la migración. Tras instalar o actualizar, aplica `40-wazuh.sh`, `70-suricata-rsyslog.sh` y `AegisSOC_App/configure-connectors.sh` según la guía. El configurador comprueba Checkmk con usuario/secreto y que existan las catorce reglas antes de activar los cuatro conectores locales; deja VMware deshabilitado si no hay vCenter configurado. Para actualizar una instalación, copia el directorio nuevo sobre `/home/aegissoc/AegisSOC_App/` sin eliminar `app.env`/secretos y ejecuta `sudo bash /home/aegissoc/AegisSOC_App/update.sh`; luego ejecuta el configurador.

`20-api-dotnet.sh` y `30-angular-nginx.sh` quedan por compatibilidad; el paquete `AegisSOC_App` trae sus instaladores actuales. No publiques la API directamente ni abras 8080/5432 en firewalld.

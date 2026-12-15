# Conectores nativos y correlación de AegisSOC

Esta versión incorpora un trabajador dentro de la API .NET (sin Docker ni Podman). Al iniciar `aegissoc-api`, cada tipo de fuente tiene un ciclo independiente: logs, Checkmk y VMware cada 1 segundo por defecto; salud de Ollama cada 30 segundos. El motor de correlación evalúa cada segundo. Los intervalos son configurables y los ciclos no se solapan. Angular consulta cada 1 segundo mientras la vista está activa. La latencia también depende de la frecuencia de chequeo upstream, la carga y la red; no existe un máximo garantizado. Consulta [correcciones y protocolo de validación](OBJETIVOS_TESIS_2026-11-08.md).

## Fuentes implementadas

| Fuente | Método | Datos recibidos | Requisitos y límites |
|---|---|---|---|
| pfSense + Suricata | Syslog UDP/514 a rsyslog; lee `/var/log/pfsense-remote.log` | EVE JSON de Suricata `alert`/`drop` y `filterlog` de firewall | Origen permitido `192.168.254.1`; EVE debe enviarse como syslog. UDP no cifra y puede truncar mensajes largos. |
| Wazuh local | Lee `/var/ossec/logs/alerts/alerts.json` | Alertas JSON con nivel mínimo 3 | El script Wazuh da ACL de lectura al usuario `aegissoc`; solo alertas, no todos los eventos. |
| Checkmk local | REST API 2.5 cada 1 s por defecto | Inventario de hosts, estado de servicios y cambios a WARN/CRIT | Cuenta de automatización con lectura de monitorización; usuario/secreto en archivo 0600. CRIT y host DOWN se normalizan como críticos; WARN como severidad media. |
| Ollama local | `GET /api/tags` cada 30 s por defecto | Salud del servidor y modelos disponibles | El análisis IA de incidentes usa la configuración `OLLAMA_BASE_URL`/`OLLAMA_MODEL` de la API. No requiere publicar el puerto 11434 a la LAN. |
| VMware vCenter/ESXi | REST API HTTPS | Inventario de VMs visibles y cambios de encendido/apagado | Requiere endpoint, certificado confiable y usuario con lectura del inventario propagada a las carpetas/datacenters. Un listado vacío queda como degradado y muestra diagnóstico, no como conector operativo. |

La generación del análisis puede tardar varios minutos según el modelo y el equipo. La API espera hasta 600 segundos por defecto; `OLLAMA_TIMEOUT_SECONDS` permite configurarlo entre 60 y 1800 segundos. Nginx permite hasta 11 minutos para las respuestas API para que no cierre la conexión antes que el timeout predeterminado. Si se cambia el límite de la API por encima de 660 segundos, ajusta también `proxy_read_timeout` en Nginx.

“Operativa” significa que el colector pudo revisar el archivo o servicio. La columna `lastEventAt` cambia solo cuando se ingiere evidencia; por eso una fuente puede estar operativa y decir “sin eventos recibidos”. `lastSync`/“Revisión” es la consulta reciente del colector, no la hora del último evento. Los colectores no inventan eventos por el hecho de que el servicio esté arriba.

## Instalar/actualizar los conectores

1. Copia el paquete actualizado a `/home/aegissoc/AegisSOC_App/` sin borrar `/home/aegissoc/app.env`, `/home/aegissoc/secrets/` ni respaldos.
2. Ejecuta `sudo bash /home/aegissoc/AegisSOC_App/update.sh`. El actualizador respalda PostgreSQL, aplica las migraciones idempotentes, compila/publica API y Angular y reinicia la API.
3. Aplica una sola vez los permisos de lectura de Wazuh y configura rsyslog:

   ```bash
   sudo bash /ruta/al/paquete/scripts/40-wazuh.sh
   sudo bash /ruta/al/paquete/scripts/70-suricata-rsyslog.sh
   ```

   Si las herramientas ya están instaladas, esos scripts deben conservarlas y aplicar la configuración/permisos. Comprueba que `aegissoc` puede leer ambos archivos:

   ```bash
   sudo -u aegissoc test -r /var/ossec/logs/alerts/alerts.json && echo Wazuh-OK
   sudo -u aegissoc test -r /var/log/pfsense-remote.log && echo pfSense-OK
   sudo ss -lunp | grep ':514'
   ```

4. En Checkmk crea un usuario de automatización con permiso de lectura de monitorización y copia su automation secret. La guía oficial de la API indica autenticación `Bearer <usuario> <secreto>` y recomienda proteger el acceso por el alcance de los permisos de la cuenta.
5. Ejecuta el configurador. Primero comprueba la API REST; después valida el usuario y secreto antes de activar fuentes/reglas. El secreto no se muestra y se guarda como archivo 0600:

   ```bash
   sudo bash /home/aegissoc/AegisSOC_App/configure-connectors.sh
   ```

   Si la validación de Checkmk falla, el script informa el código HTTP y no habilita fuentes ni reglas. Si es correcta, habilita pfSense, Wazuh, Checkmk, Ollama y las catorce reglas de correlación. Al responder “No” para VMware, la plantilla queda deshabilitada y no se cuenta como fuente fallida. Configúralo solo si existe ese servidor. El secreto de Checkmk se guarda en `/home/aegissoc/secrets/integrations/checkmk-api`, propiedad `aegissoc`, sin incluirlo en la base de datos o el ZIP.

6. Comprueba colector y aplicación:

   ```bash
   sudo systemctl status aegissoc-api rsyslog --no-pager
   sudo journalctl -u aegissoc-api -n 100 --no-pager
   curl -fsS http://127.0.0.1:8080/health
   curl -fsS http://127.0.0.1:11434/api/tags
   ```

   Inicia sesión en AegisSOC, espera 30–45 segundos y revisa Dashboard → Estado de fuentes e Integraciones. Se muestra el detalle del último error de una fuente desconectada. Abre el navegador con recarga completa una vez después de publicar un nuevo build. La hora de revisión debe avanzar cada ciclo; la hora de evento solo avanza cuando entra evidencia.

## pfSense y Suricata

### 1. Remitir los logs del firewall

En **Status → System Logs → Settings → Remote Logging**, activa el envío remoto y agrega servidor `192.168.254.5:514`. Selecciona **Firewall Events** y **System Events**. La documentación de pfSense confirma que el syslog remoto nativo usa UDP y que los eventos seleccionados se envían en texto claro; úsalo solo en la LAN de laboratorio.

En el CentOS, valida la recepción mientras generas actividad:

```bash
sudo tcpdump -ni any 'host 192.168.254.1 and udp port 514'
sudo tail -f /var/log/pfsense-remote.log
```

El parser de `filterlog` crea eventos `firewall` para `block` y `pass`. El formato de filtro cambia entre IPv4 e IPv6; si los eventos contienen índices de campos distintos, conserva el mensaje y ajusta el parser antes de usar la regla de ráfaga.

### 2. Remitir EVE JSON de Suricata

En **Services → Suricata → Interfaces → (interfaz inspeccionada)**, habilita **EVE JSON Log**, configura **EVE Output Type = SYSLOG** si tu versión del paquete ofrece esa opción y activa EVE alerts (y drops si interesa). Guarda y reinicia la instancia de Suricata desde la pestaña Interfaces. Activa además **Send Alerts to System Log** si está disponible. Los nombres de campos varían según versión del paquete; valida primero en el `eve.json` local o en el syslog.

La guía de Suricata define EVE como JSON y admite syslog como tipo de salida. El parser de AegisSOC localiza el objeto JSON dentro del mensaje syslog y normaliza `timestamp`, `event_type`, `src_ip`, `dest_ip`, puertos, protocolo, firma y severidad. Algunos routers/pfSense truncarán mensajes grandes en UDP; si no llega JSON completo, usa EVE en archivo y configura un forwarder que preserve el JSON, o registra esta limitación en el laboratorio. No declares Suricata integrado solo porque llegan `filterlog`.

Verifica formato real:

```bash
sudo grep -E '"event_type":"(alert|drop)"' /var/log/pfsense-remote.log | tail
sudo journalctl -u aegissoc-api -f
```

Con alertas nuevas, Eventos debe mostrar `pfsense-suricata`; Dashboard debe cambiar “Evento” y aumentar métricas. El receptor syslog filtra origen `.1` y la regla firewalld limita UDP/514 a esa IP.

## Wazuh

El conector lee el archivo local de alertas porque Wazuh ya mantiene `/var/ossec/logs/alerts/alerts.json`; la documentación oficial señala que el umbral por defecto escribe alertas de nivel 3 o superior. El script `40-wazuh.sh` instala ACL de lectura limitada para la cuenta AegisSOC y un temporizador systemd que las reaplica después de rotación del archivo. Comprueba el acceso con `sudo -u aegissoc test -r /var/ossec/logs/alerts/alerts.json`. No agrega la clave/API de Wazuh a la app.

Verifica que el archivo JSON exista y que tenga alertas recientes. Si no tiene datos, revisa `jsonout_output` y `log_alert_level` en `/var/ossec/etc/ossec.conf`, y confirma que agentes/eventos activaron reglas. El conector conserva nivel, regla, grupos, agente, descripción, ubicación, IP y referencia. No consume los archivos comprimidos históricos.

## Checkmk

El endpoint por defecto es `http://192.168.254.5:5000/aegissoc_monitor/check_mk/api/1.0`, porque el script del sitio configura Apache para escuchar en la IP LAN de CentOS. `127.0.0.1` solo funcionará si Apache también está enlazado a loopback. Crea una cuenta de automatización con lectura de monitorización y un automation secret. AegisSOC valida la API, registra los hosts monitorizados en el inventario y consulta el estado de los servicios. Una primera observación WARN/CRIT genera evento; los cambios posteriores también. CRIT y DOWN se registran como severidad crítica, WARN como media. El tablero incluye eventos recientes; sus registros no dependen de que se active una regla de correlación. Si la prueba devuelve 401/403, revisa usuario, secreto y permisos. Si devuelve 404, consulta la ruta que muestra **Help → Developer resources → REST API**. El último inventario y el error quedan disponibles en Dashboard e Integraciones.

## Activos y atribución de fuentes

Una fila de activo representa un equipo, servidor, máquina virtual o dirección observada por los colectores. La tabla separa identificador, nombre de equipo e IP. **Fuentes / integraciones** muestra qué herramientas descubrieron o reportaron ese activo, aunque esté sano y no haya generado un evento de cambio. Los eventos asociados aparecen además en Eventos y muestran su integración. “Sin eventos asociados” significa que aún no hay evidencia de seguridad enlazada; no basta para afirmar que el activo esté caído.

La REST API y su OpenAPI están documentadas por la instancia de Checkmk; consulta la documentación del mismo sitio/versión para los nombres de propiedades admitidos. El conector guarda el secret en el host, nunca en la tabla ni en formularios de Angular.

## Ollama / IA

Comprueba `http://127.0.0.1:11434/api/tags` desde la VM. Para probar generación, verifica que el nombre configurado en `OLLAMA_MODEL` exista (`ollama list`) y abre Análisis IA y selecciona un evento individual o un incidente con eventos relacionados. Si no hay incidentes, el análisis individual sigue disponible; se necesita al menos un evento normalizado. Este conector marca disponibilidad/modelos; no ejecuta automáticamente el modelo en cada sondeo. Solo el operador inicia un análisis. Las sugerencias se guardan para revisión humana y no ejecutan contención.

Mantén la API de Ollama en localhost si Nginx/AegisSOC son los consumidores. Solo abre TCP/11434 a la LAN si realmente se necesita consultar desde otro equipo y se acepta que la API local no trae autenticación integrada.

## VMware opcional

En el asistente configura la URL base HTTPS de vCenter, usuario de solo lectura y contraseña. La URL debe ser base, por ejemplo `https://vcenter.lab`, sin `/api`. El certificado TLS debe ser confiable; no configures `verifyTls=false` en una instalación que contenga secretos reales. El conector conserva baseline sin crear cientos de eventos: genera evento cuando una VM cambia de estado tras la primera lectura. No se soporta conexión directa a un host ESXi sin verificar su compatibilidad REST con el endpoint elegido.

La API vSphere solo lista las VMs visibles para la cuenta. Asigna una función de lectura en el inventario raíz de vCenter con propagación a los datacenters/carpetas que contienen las máquinas. AegisSOC informa el número de VMs devuelto como “Inventario” en Dashboard e Integraciones. Si la lista está vacía, cambia a “Degradada” y señala que hay que revisar permisos y visibilidad del inventario.

## Reglas de correlación implementadas

El motor independiente evalúa reglas habilitadas cada segundo por defecto y crea o actualiza incidentes en PostgreSQL. Con la migración 009 quedan agregadas reglas automáticas para eventos de endpoint (Wazuh), disponibilidad (Checkmk) y virtualización (VMware), además de las reglas de red. Las reglas nuevas se habilitan al aplicar la migración; las reglas preexistentes conservan su configuración. `configure-connectors.sh` también puede habilitarlas al configurar las fuentes.

| Clave | Tipo de incidente | Condición que evalúa el código | Severidad / notas |
|---|---|---|---|
| `SURICATA_HIGH_ALERT` | Alerta IDS alta/crítica | Evento Suricata normalizado `alert`, severidad high/critical, agrupado por origen, destino y firma; umbral 1 en 300 s | Alta. Requiere EVE JSON de alerta válido. |
| `PFSENSE_BLOCK_BURST` | Ráfaga de tráfico bloqueado | 20 eventos firewall con acción `block`, mismo origen/destino, dentro de 120 s | Media. Confirma el parser de filterlog con datos reales. |
| `WAZUH_SURICATA_SAME_ASSET` | Señal combinada endpoint + red | Eventos Wazuh y Suricata del mismo `assetKey` dentro de 600 s | Alta. Depende de alias/IP que permitan vincular el equipo. |
| `WAZUH_INTEGRITY_AUTH_FAILURE` | Integridad + autenticación fallida | Para el mismo agente, al menos un grupo `syscheck` y un evento con `authFailure=true` en 300 s | Alta. Comprueba que los grupos de Wazuh reflejen realmente un fallo. |
| `CHECKMK_SECURITY_DOWNTIME` | Servicio caído con actividad de seguridad | Estado Checkmk CRIT/DOWN/UNREACH más una señal Wazuh/Suricata del mismo activo, desde el lookback configurado antes de la caída y hasta su primera recuperación UP/OK/WARN | Alta. La recuperación debe pertenecer al mismo activo y servicio. Se excluye actividad posterior y se conserva evidencia tardía cuyo momento pertenece al periodo válido. |
| `WAZUH_HIGH_SEVERITY` | Alerta endpoint de severidad alta | Un evento Wazuh high/critical, agrupado por agente y regla | Alta. Se crea desde nivel Wazuh 8 o superior según el mapeo del colector. |
| `WAZUH_AUTH_FAILURE_BURST` | Fuerza bruta o fallos repetidos de acceso | Cinco o más alertas `authFailure` del mismo agente, IP origen y usuario en 300 s | Alta. El colector reconoce grupos que contengan `auth` y `fail`, `invalid` o `denied`. |
| `WAZUH_FILE_INTEGRITY_CHANGE` | Cambio de integridad de archivos | Una alerta Wazuh cuyo grupo contiene `syscheck` en 300 s | Media. Revisa la evidencia original para distinguir cambios esperados. |
| `WAZUH_MALWARE_ROOTKIT` | Posible malware o rootkit | Una alerta con grupo que contenga malware, virus, trojan, rootkit o rootcheck; también descripción con “malware” | Crítica. Es una señal para investigar, no prueba por sí sola de infección. |
| `WAZUH_PRIVILEGE_ESCALATION` | Uso de sudo o privilegios | Grupo Wazuh que contenga `sudo`/`privilege` o descripción que indique “privilege escalation” | Alta. Depende de las reglas/grupos que reporte tu ruleset Wazuh. |
| `CHECKMK_HOST_DOWN` | Host monitorizado caído | Evento Checkmk de host en estado DOWN o UNREACH | Crítica. Se genera ante un cambio de estado recibido. |
| `CHECKMK_SERVICE_CRITICAL` | Servicio crítico | Evento Checkmk de servicio (no host) en estado CRIT | Alta. Se genera ante un cambio de estado recibido. |
| `CHECKMK_MULTI_SERVICE_DEGRADED` | Degradación de varios servicios | Tres servicios distintos del mismo host en WARN/CRIT dentro de 300 s | Alta. Reduce incidentes por una única alerta aislada. |
| `VMWARE_VM_POWERED_OFF` | Máquina virtual apagada | Transición observada `POWERED_ON` → `POWERED_OFF` | Media. Revisa mantenimiento planificado; la primera lectura solo establece baseline y no crea incidente. |

Los incidentes se generan solos únicamente si la regla está habilitada y llega evidencia que cumple su condición; tener un host inventariado o una integración “Operativa” no basta. Los conectores Checkmk y VMware emiten eventos de estado cuando cambia el estado; Wazuh necesita alertas en `alerts.json`. Cuando una regla agrupa nuevos eventos con un incidente activo, la evidencia se enlaza y se actualiza `last_seen`; el deduplicado evita crear un incidente nuevo en cada ciclo. Cerrar/resolver un incidente permite que una activación posterior genere otro.

Las categorías de malware, privilegios y autenticación dependen de los grupos/descripciones reales del ruleset Wazuh; calibra con los eventos de tu VM. La regla VMware considera un apagado observado, que puede corresponder a mantenimiento legítimo. Documenta falsos positivos y ajusta umbrales/severidades en **Correlación** después de validar evidencia controlada.

## Diagnóstico rápido

| Síntoma | Revisión |
|---|---|
| Todo dice “Deshabilitada” | No se ejecutó `configure-connectors.sh`, o los registros siguen `enabled=false`. |
| “Sin verificar” no cambia | API no inicia el worker, migración 004 ausente o `aegissoc-api` fallando. Revisa journal y `lastSync`. |
| “Sin conexión” | Endpoint/API/archivo/permisos incorrectos; el detalle de excepción está en journal. |
| VMware/Checkmk “Degradada” con inventario 0 | El endpoint responde, pero no devuelve VMs/hosts; revisa permisos de inventario VMware o agrega/activa hosts monitorizados en Checkmk. |
| Checkmk muestra CRIT pero el contador del dashboard está en 0 | Actualiza la aplicación para aplicar la migración 007; la migración reclasifica eventos CRIT/DOWN ya almacenados. |
| Checkmk 401/403 | Usuario/secret, sitio o permisos de lectura. |
| Wazuh degradado/sin conexión | `test -r` del archivo como `aegissoc`; reaplica ACL y activa el temporizador con `sudo bash scripts/40-wazuh.sh`; luego comprueba `sudo -u aegissoc test -r /var/ossec/logs/alerts/alerts.json` y revisa los eventos de auditoría de SELinux (`ausearch -m AVC -ts recent`) si sigue denegado. |
| pfSense Operativa, sin eventos | Confirma que hay datagramas y que el syslog contiene EVE JSON/filterlog compatible; la conectividad no prueba envío de alertas. |
| La hora de revisión avanza pero vista no | Cierra sesión, recarga completa el navegador y comprueba que `update.sh` terminó también la compilación Angular. |
| Dashboard no cambia automáticamente | Mantén la pestaña visible, confirma que la hora “última respuesta” avanza cada 10 s y revisa errores de `/api/v1/dashboard/summary` en journal/red del navegador. |

### Referencias técnicas

- [pfSense: Remote Logging with Syslog](https://docs.netgate.com/pfsense/en/latest/monitoring/logs/remote.html)
- [Suricata: EVE JSON output](https://docs.suricata.io/en/latest/output/eve/eve-json-output.html)
- [Wazuh: Alert management](https://documentation.wazuh.com/current/user-manual/manager/alert-management.html)
- [Checkmk: The REST API](https://docs.checkmk.com/latest/en/rest_api.html)
- [Ollama: API documentation](https://github.com/ollama/ollama/blob/main/docs/api.md)

# Protocolo previo: conectividad de la VM de laboratorio

Estado: piloto real y diez repeticiones completados y verificados. La prueba de navegador sigue pendiente.

## Resultado de las diez repeticiones

Se ejecutaron entre las **13:31:00 y 13:51:09 de America/Santiago**, con configuración constante y al menos 125 s entre ráfagas. Antes de cada intervención se comprobaron las ventanas vacías de bloqueos y señales de seguridad del activo, la respuesta ICMP, VMware ON y Checkmk UP/PING OK. Cada recuperación fue automática. No se apagó ninguna VM durante esta serie.

El [resumen verificado](connectivity-series-01-summary.json), generado por `scripts/summarize-lab-connectivity.py`, contrasta los informes con las instantáneas congeladas, sus hashes, los UUID sin duplicados, los vínculos observados y las líneas filterlog originales frente a cada puerto de origen generado. Se reconciliaron **250 envíos, 250 líneas originales y 250 bloqueos normalizados**, además de 20 eventos de caída y 20 de recuperación: **290 eventos únicos**. Los **270 vínculos previstos** estuvieron presentes; TP=270, FN=0, FP=0 dentro del oráculo y muestra. VMware permaneció ON en las diez repeticiones. No hubo errores de captura ni enlaces adicionales de seguridad justificados solo por firewall genérico.

| Señal | Muestras | Mediana hasta persistencia | Mediana hasta vínculo desde la pérdida de respuesta |
|---|---:|---:|---:|
| Checkmk host DOWN | 10 | 2,678–4,682 s | 3,411–5,415 s |
| Checkmk PING CRIT | 10 | 1,955–3,958 s | 2,304–4,307 s |
| Bloqueos UDP | 250 | 1,612 s desde envío, suponiendo relojes sincronizados | No se estima con el origen ICMP; mediana persistencia→vínculo 0,892 s |

Las ventanas son límites de muestreo, no intervalos de confianza. La mediana hasta vínculo del host cruza cinco segundos, por lo que ese criterio queda **indeterminado con esta resolución**, aunque la mediana hasta persistencia sea inferior. Los relojes del guest estaban sincronizados; una comparación instantánea durante la serie acotó guest−colector en −0,073 a +0,365 s, sin establecer un límite histórico para cada envío. No se midió renderizado en navegador y no se declara satisfecho el criterio temporal completo de la tesis.

El resultado prueba una combinación controlada de bloqueo UDP real y desconexión independiente de un endpoint; el bloqueo del puerto de diagnóstico no causó la pérdida total de conectividad. No equivale a un corte completo de segmento. La precisión/cobertura y ausencia de faltantes se restringen a la evidencia prevista de esta muestra, sin extrapolación a todo el tráfico.

El corte final es `connectivity-series-01-trial-10-snapshot.jsonl`, SHA-256 `658ffd7cd9f54236c641e01d305fcfd3c4141b524a78c20dd2b21b8bfce27853`, a las `16:51:09.941275Z`. La cola posterior del grabador queda fuera del análisis; la instalación de Wazuh comenzó después de ese corte. La regla temporal de firewall debe retirarse al finalizar los demás ensayos; no se ha eliminado todavía.

## Comprobación inicial

El usuario confirmó aplicada la regla temporal. El grabador de conectividad versión 4 completó una comprobación de tres segundos con VMware ON, Checkmk UP y sin errores; no es una repetición experimental.

Se emitió un único datagrama a las `2026-11-08T16:21:17.351889Z` (13:21:17, America/Santiago), desde `192.168.254.105:58993` hacia `192.168.254.1:45678`, 27 bytes. Durante los doce sondeos posteriores no apareció una línea filterlog coincidente ni un evento normalizado. El archivo remoto conservó el tamaño de 16.233.946 bytes durante esa comprobación. Rsyslog está activo y escucha UDP 514. Una lectura posterior confirmó registros recientes de cron y Suricata procedentes de pfSense, incluido cron a las 13:22:00; en las últimas 200 líneas había 41 registros Suricata y ninguno filterlog. Esto acredita recepción syslog de otras categorías, sin demostrar que el bloqueo se registrara o exportara. Se solicitó comprobar el registro local de pfSense para separar un problema de coincidencia de regla de uno de exportación/recepción. No se desconectó la VM ni se inició la serie de diez ciclos. Evidencia privada: `connectivity-probe-a8f9c4fa02f0.json`.

## Corrección del registro y resultado del piloto

El usuario constató que la regla estaba sin la opción Log y la activó. Un segundo datagrama, desde el puerto `52833` a las `16:25:24.108293Z`, produjo bloqueo real en `vmx1`. El evento normalizado `93e2c101-9ce4-420a-9182-024749dbf52c` se persistió a las `16:25:25.674305Z`, asociado a `CentOS10_BASE`. La primera búsqueda diagnóstica usó nombres de campos `destIp/destPort`; la normalización real usa `dstIp/dstPort`. La consulta corregida confirmó el evento sin cambiar el parser.

El piloto emitió 25 datagramas y armó la recuperación local antes de programar el corte. El journal confirma desconexión a las 13:27:13 y reconexión exitosa a las 13:27:44, America/Santiago. Se conservaron 25 líneas filterlog originales, 25 eventos normalizados de bloqueo, dos eventos de caída y dos de recuperación. Los 27 vínculos previstos se verificaron sin extras, y VMware permaneció ON. No hubo errores del grabador.

Hasta persistencia, host DOWN quedó en el intervalo de observación **2,846–4,849 s** y PING CRIT en **1,250–3,253 s**. Persistencia→vínculo: **0,709 s** y **0,282 s**, respectivamente. Es un solo piloto, no una mediana ni medición de navegador. Había un bloqueo diagnóstico anterior en la ventana de 120 s; se declara esta condición y el piloto se excluye de la serie.

La captura privada `connectivity-pilot-01.jsonl` tiene SHA-256 `5a986337992a38bd40f3cd9a84bfd845610ffdf7656112a4ac212694feb285c9`. `connectivity-pilot-01-summary.json` conserva UUID, relaciones, envíos, journal y líneas originales. El ayudante `scripts/lab-network-intervention.py` valida IP/perfil/reloj y exige un temporizador activo de recuperación antes del corte. `scripts/run-lab-connectivity-series.py` separa ráfagas por al menos 125 s y verifica que las ventanas previas estén vacías antes de cada intervención. Se detiene ante una repetición incompleta sin iniciar otra.

## Alcance y recuperación

Único endpoint intervenido: `CentOS10_BASE`, VM `vm-1007`, `192.168.254.105`, interfaz `ens33`. VMware debe permanecer ON. El servidor de AegisSOC `192.168.254.5` y pfSense `192.168.254.1` permanecen activos.

El 8 de noviembre se verificaron SSH con host conocido, sudo sin contraseña, NTP sincronizado, NetworkManager 1.58.0 y systemd 257. Perfil activo: UUID `e5b055cb-5d4a-3cc1-b6f5-0f12c663b090`. La dirección se obtiene por DHCP: comprobar nuevamente identidad e IP antes y después de cada intervención. La recuperación local debe armarse y verificarse antes del corte, independientemente de SSH. Respaldo de recuperación por consola de vCenter: `sudo nmcli connection up uuid e5b055cb-5d4a-3cc1-b6f5-0f12c663b090 ifname ens33`.

El ensayo reproducirá pérdida de conectividad de un endpoint. No representa un corte completo de segmento y debe conservarse esta distinción respecto de la formulación original de la tesis.

## Regla temporal de pfSense

Acceso indicado por el usuario: web, cuenta `minino`. El navegador automatizado no está disponible; el usuario aplica la regla desde su sesión. No se solicitan contraseñas.

En Firewall → Rules, interfaz conectada a `192.168.254.0/24`, colocar antes de las reglas permisivas:

| Campo | Valor |
|---|---|
| Acción | Block |
| Familia / protocolo | IPv4 / UDP |
| Origen | Host `192.168.254.105`, puerto cualquiera |
| Destino | Host `192.168.254.1`, puerto `45678` |
| Registro | Log habilitado |
| Descripción | `AEGISSOC_VALIDACION_UDP` |

Guardar y aplicar únicamente este cambio. La prueba usa direcciones del laboratorio. No bloquea SSH, ICMP, acceso web ni tráfico de otros equipos. Deshabilitar o eliminar esta regla y aplicar cambios al finalizar. El comportamiento de interfaz, puertos y registro se contrastó con la [documentación de Netgate](https://docs.netgate.com/pfsense/en/latest/firewall/configure.html).

## Piloto antes de iniciar la serie

1. Confirmar aplicación de la regla, identidad del endpoint, IP, reloj, estados ON/UP/PING OK e integración saludable. Conservar configuración efectiva: host y PING a 1 s; tres paquetes ICMP y timeout de 1 s; AegisSOC sondea a 2 s y correlaciona a 1 s.
2. Iniciar captura independiente de ICMP, VMware, Checkmk y persistencia/vínculos. La captura de disponibilidad tiene un oráculo de apagado y no debe reutilizarse sin declarar este nuevo oráculo.
3. Enviar un único datagrama UDP marcado desde la VM a `192.168.254.1:45678`, con puerto de origen registrado. Verificar la línea filterlog original y el evento normalizado. Si no hay evidencia de bloqueo y de asociación al activo, detener el piloto y corregir la configuración; no sustituirlo por un evento inyectado.
4. Armar un temporizador local de recuperación a 35 s, verificar que esté activo y que ejecute `nmcli connection up` sobre el UUID comprobado. Programar la desconexión a 3 s. Capturar los instantes reales en el journal local. No cortar si el temporizador no está armado.
5. Antes de la desconexión, enviar 25 datagramas UDP con puertos de origen distintos y conocidos, espaciados 0,1 s; conservar un manifiesto de cada envío. La regla real de ráfaga exige 20 eventos en 120 s, sin reducir el umbral.
6. Observar pérdida sostenida de ICMP, Checkmk DOWN/PING CRIT, VMware ON y recuperación automática hasta UP/PING OK. Verificar identidad/IP y acceso SSH al recuperar; detener si no se recupera.
7. Congelar instantánea y hashes del piloto. Fijar el oráculo de la serie antes de repetir; no mezclar el piloto ni configuraciones distintas con las diez repeticiones.

## Oráculo previo y medición

Los 25 eventos de firewall deben conservarse y vincularse a `PFSENSE_BLOCK_BURST` al alcanzar su umbral. Se esperan `CHECKMK_HOST_DOWN` y, si el servicio observa CRIT, `CHECKMK_SERVICE_CRITICAL`. Cada señal de caída debe conservar su vínculo; las recuperaciones son evidencia sin exigir nuevos incidentes. VMware debe seguir ON y no producir `VMWARE_VM_POWERED_OFF`.

Firewall genérico, por sí solo, no justifica `WAZUH_SURICATA_SAME_ASSET` ni `CHECKMK_SECURITY_DOWNTIME`. Revisar el contexto de señales Wazuh/Suricata en sus ventanas de 600 s antes de cada repetición: si hay señales reales del mismo activo, etiquetarlas y revisar el oráculo antes de intervenir. El agente Wazuh de la VM se instalará después de esta serie para evitar añadir actividad de arranque a este control negativo.

Contar eventos generados, líneas recibidas, eventos normalizados y relaciones por UUID/puerto/activo. No contar como repetición nueva un vínculo antiguo ni exigir un incidente nuevo cuando opera la deduplicación. Medir separadamente generación→persistencia y persistencia→vínculo; para la caída usar límites de observación independientes. La aparición renderizada en navegador requiere una captura adicional y no está medida por consultas SQL. Tras validar el piloto, ejecutar diez ciclos con configuración constante y fases variadas de sondeo, recuperando completamente entre ellos.

## Preparación del escenario de seguridad

Wazuh manager observado: `4.14.9`; solo está registrado el agente local `000`. El endpoint aún no tiene agente. Los puertos TCP 1514/1515 del manager son accesibles desde la VM. Instalar posteriormente un agente compatible, con firma verificada, nombre `CentOS10_BASE` y manager `192.168.254.5`, siguiendo la [guía oficial de instalación](https://documentation.wazuh.com/current/installation-guide/wazuh-agent/wazuh-agent-package-linux.html) y sus [variables de despliegue](https://documentation.wazuh.com/current/user-manual/agent/agent-enrollment/deployment-variables/deployment-variables-linux.html). No se ha instalado ni generado una alerta de seguridad en esta preparación. Se debe comprobar también la versión, interfaz y generación de alertas reales de Suricata antes de fijar su protocolo experimental.

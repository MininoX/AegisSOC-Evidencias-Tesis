# Piloto real de disponibilidad

El usuario reservó `CentOS10_BASE` y `Win11_uLite_Test` para las pruebas y realiza las maniobras desde vCenter. pfSense y el CentOS que ejecuta AegisSOC permanecen activos. Este piloto precede a las diez repeticiones por escenario exigidas por la tesis.

## Preparación de la primera VM

- VM: `CentOS10_BASE`, identificador VMware `vm-1007`.
- IP informada por el usuario y verificada mediante ICMP/SSH: `192.168.254.105`.
- VMware: `POWERED_ON`; el encendido quedó registrado en AegisSOC el 8 de noviembre a las 04:40:01, America/Santiago.
- Checkmk: se agregó exclusivamente el host `CentOS10_BASE` en `aegissoc_monitor`, con IP explícita y monitoreo sin agente/SNMP. La activación `6088c619-dfc8-406e-b40d-52c2c2925874` no incluyó cambios ajenos pendientes.
- Línea base: Checkmk UP, VMware ON. Checkmk Community 2.5.0p17 tiene un intervalo efectivo de chequeo de host de 1 minuto y un intento máximo. Se conserva esta configuración inicial para medir el comportamiento real del piloto, sin asumir que cumple cinco segundos.
- Ambas fuentes utilizan la misma clave de activo en AegisSOC. Las reglas `VMWARE_VM_POWERED_OFF` y `CHECKMK_HOST_DOWN` estaban habilitadas antes de la intervención.

## Captura

`scripts/capture-lab-validation.py` consulta el estado real de VMware, el socket Livestatus de Checkmk y PostgreSQL de AegisSOC. Todas sus operaciones son de lectura; la sesión VMware se cierra al terminar. Las credenciales permanecen en el servidor. Registra una muestra por segundo, UUID, fecha de persistencia, reglas y vínculos de incidentes. Incluye errores de muestreo explícitos.

La comprobación inicial de tres segundos terminó correctamente. La captura del primer piloto comenzó a las **04:45:27 del 8 de noviembre de 2026**, America/Santiago, con una duración máxima de 30 minutos:

`~/.local/state/aegissoc/validation/2026-11-08/availability-pilot-01.jsonl`

La hora de transición VMware queda acotada entre observaciones sucesivas; no se presenta como hora exacta de una tarea de vCenter. Las marcas de PostgreSQL prueban persistencia, no renderizado en navegador. El apagado esperado debe producir dos señales y vínculos a las dos reglas de disponibilidad, en sus respectivos incidentes. La recuperación debe conservar evidencia e incorporar los cambios de vuelta a UP/ON sin generar otro incidente de apagado.

## Secuencia coordinada

1. Confirmar línea base ON/UP y captura activa.
2. Pedir al usuario apagar únicamente `CentOS10_BASE` desde vCenter.
3. Esperar y registrar las transiciones VMware/Checkmk, los eventos y sus incidentes. No encender antes de observar ambas fuentes o documentar un timeout.
4. Pedir al usuario encender la misma VM y comprobar recuperación.
5. Conservar y resumir la evidencia. No convertir este piloto en treinta ejecuciones ni atribuirle resultados SUS.

## Primer apagado observado

El usuario confirmó el apagado. La última muestra ON y la primera OFF acotan la transición entre las **04:46:55,796 y 04:46:56,806**, America/Santiago. AegisSOC persistió el evento VMware a las **04:46:57,711** y creó el incidente **49**, regla `VMWARE_VM_POWERED_OFF`, a las **04:46:58,653**.

Checkmk pasó a DOWN alrededor de las **04:47:39**. Su evento de host se persistió a las **04:47:39,962** y el incidente **50**, regla `CHECKMK_HOST_DOWN`, se creó a las **04:47:40,675**. La consolidación de esa señal tardó aproximadamente **43,16–44,17 segundos desde el apagado**: supera el objetivo de cinco segundos en este intento. El intervalo Checkmk de 60 segundos se conservó durante el piloto; no se presenta su latencia como un fallo de ingesta de la API.

Se observaron los dos vínculos esperados, sin vínculos adicionales. También llegó un evento WARN de `Check_MK Discovery` sobre servicios VMware no descubiertos; es evidencia adicional, no una tercera correlación esperada. Una sola ejecución no permite concluir la mediana de diez repeticiones ni la cobertura global del experimento.

La instantánea y el resumen de la fase de apagado se conservaron en el directorio privado local de la captura como `availability-pilot-01-shutdown-snapshot.jsonl` y `availability-pilot-01-shutdown.json`, incluyendo UUID, marcas temporales, oráculo y checksum.

## Recuperación del primer piloto

Después del encendido realizado por el usuario se observó VMware ON a las **04:49:06,832**. AegisSOC persistió la transición a ON a las **04:49:07,877**. Checkmk volvió a UP a las **04:49:26** y AegisSOC persistió esa recuperación a las **04:49:27,958**. Se conservaron los incidentes 49/50 y sus vínculos; el encendido no creó otro incidente de apagado. Los incidentes permanecen en investigación para revisión del analista: recuperación técnica no equivale a cierre automático del caso.

Se guardaron `availability-pilot-01-complete-snapshot.jsonl` y `availability-pilot-01-recovery.json` antes de cualquier ajuste de intervalos. El checksum SHA-256 de la instantánea completa es `959d8f0561d589f197f4cf4b8a72bb2336ced52f45c61c730209895546fee7ee`.

## Iteración de configuración para el segundo piloto

El retraso observado motiva una nueva configuración únicamente para `CentOS10_BASE`: intervalo normal y de reintento de host de un segundo; tres paquetes ICMP y timeout total de un segundo. Se conserva el máximo de un intento. No se cambian la frecuencia ni los parámetros de los otros hosts. Esta configuración específica de laboratorio debe declararse al interpretar las siguientes mediciones; el resultado anterior no se modifica ni se agrega a una muestra homogénea con la nueva configuración.

Los IDs de las reglas REST creadas, los valores anteriores y la activación se guardan en `/home/minino/.local/state/aegissoc/validation/2026-11-08/checkmk-pilot-02-config.json` del CentOS. La reversión consiste en eliminar únicamente esos IDs y activar ese cambio, tras verificar que no hay cambios ajenos pendientes. Una frecuencia mayor no demuestra por sí sola que se alcance la meta: se requiere otra medición real.

La activación `496e3e51-a618-44ef-835f-6afe5d80bd33` se verificó mediante Livestatus y la configuración generada del núcleo. El host de prueba quedó UP, con intervalo normal/reintento de `0.016667` minutos (aproximadamente 1 s), y comando PING con `-n 3 -t 1`. Localhost y vCenter conservaron intervalos de 1 minuto. La regla WAN preexistente se conservó; no aplica al host de prueba, que está etiquetado LAN.

Reglas específicas de esta iteración:

- Intervalo normal: `ced05cf3-9dc4-4a2e-8d95-6f1da13cc65c`.
- Intervalo de reintento: `7f77b7f9-4c64-455c-9ad9-2a8138d9818d`.
- Parámetros PING: `d05c35aa-3837-47e8-bdb6-e4e3e387f8ac`.

El segundo piloto utiliza una captura nueva, `availability-pilot-02.jsonl`, en el mismo directorio privado local. Su oráculo requiere dos nuevos eventos de caída y sus vínculos a las reglas esperadas. Pueden actualizar los incidentes ya abiertos 49/50: no se exige crear casos duplicados para cada repetición. La recuperación del piloto anterior quedó conservada antes de iniciar esta iteración.

## Apagado del segundo piloto

Checkmk pasó a DOWN a las **04:54:10** y AegisSOC persistió la señal de host a las **04:54:11,947**, agregándola al incidente 50 a las **04:54:12,732**. La marca de fuente de Checkmk tiene precisión de segundos; el intervalo desde esa marca hasta persistencia queda aproximadamente entre **0,95 y 1,95 s**. No es la latencia total desde la pérdida física de conectividad, que no se midió con una sonda independiente.

VMware permaneció ON durante esa pérdida y pasó a OFF entre las **04:54:16,297 y 04:54:17,307**, según el muestreo. Su evento se persistió a las **04:54:17,748** y se agregó al incidente 49 a las **04:54:18,826**. La detección de disponibilidad anterior al apagado completo es compatible con un apagado del sistema invitado; no se afirma cuál maniobra exacta ejecutó el usuario ni se calcula una latencia negativa para Checkmk a partir de OFF.

También se recibió el cambio PING a CRIT a las **04:54:26,333**, que generó el incidente **51** mediante `CHECKMK_SERVICE_CRITICAL`. Este tercer vínculo no estaba incluido en el oráculo de dos reglas del piloto. Se conserva como detección adicional para revisión del oráculo; no se agrega retroactivamente como un acierto esperado ni se elimina de la evidencia para mejorar la precisión.

Los dos vínculos previstos están presentes. La instantánea y el resumen de apagado del segundo piloto se guardaron como `availability-pilot-02-shutdown-snapshot.jsonl` y `availability-pilot-02-shutdown.json`. Sigue pendiente comprobar el encendido y la vuelta a UP, además de medir en futuras repeticiones el inicio de pérdida de conectividad con una sonda independiente y la visibilidad en navegador.

## Recuperación del segundo piloto y preparación de la serie

El usuario encendió la VM. VMware volvió a ON a las **04:56:17**; AegisSOC persistió su recuperación a las **04:56:17,852**. Checkmk volvió a UP a las **04:56:24**; su evento llegó a las **04:56:25,948**, seguido del PING OK a las **04:56:26,340**. No aparecieron incidentes adicionales durante la recuperación. Los casos 49/50/51 permanecen en investigación con su evidencia conservada.

Se guardaron `availability-pilot-02-complete-snapshot.jsonl` y `availability-pilot-02-recovery.json`; SHA-256 de la instantánea: `f2ae19886862306d8fdaa4e04aad7efcf1c8da5f83ccf8d88d7e958b4dd3d067`.

La versión 3 del capturador añade una sonda ICMP independiente desde el servidor AegisSOC, con un paquete por muestra y timeout de un segundo, además del estado nativo del servicio PING en Livestatus. La sonda conserva inicio/fin/resultado de cada intento; las futuras caídas se acotan entre la última respuesta y el primer fallo sostenido, sin sustituir pérdida de red por apagado completo. El oráculo previo a las próximas maniobras incluye las dos reglas principales y, condicionalmente, `CHECKMK_SERVICE_CRITICAL` si el servicio PING cambia realmente a CRIT en la fuente. Los pilotos anteriores mantienen su oráculo y resultados originales.

El 8 de noviembre se intentó acceder al navegador para ampliar la medición visual, pero Computer Use devolvió `The browser access host is unavailable`. La serie registra persistencia y correlación; no acredita el tiempo de renderizado de la interfaz.

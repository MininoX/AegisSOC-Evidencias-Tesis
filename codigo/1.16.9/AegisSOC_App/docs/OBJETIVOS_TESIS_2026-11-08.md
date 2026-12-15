# Correcciones y verificación frente a los cinco objetivos de la tesis

Fecha: 8 de noviembre de 2026, America/Santiago.

Fuente de requisitos: `Tesis_AegisSOC_Formato_Final.docx`, capítulo 2.4 y capítulos 5 y 11, versión local del 5 de noviembre. Los cinco objetivos coinciden con `PROYECTO_DE_TITULO_ING_CIBERSEGURIDAD_GFP_2da_Entrega.docx`. Este informe documenta código y evidencia técnica; no declara concluida la evaluación experimental de la tesis.

## Trazabilidad

| Objetivo | Implementación y evidencia | Criterio y trabajo restante |
|---|---|---|
| 1. Analizar requisitos técnicos y operacionales de pfSense, Suricata, Wazuh, Checkmk y VMware | Matriz de interfaces siguiente; `INTEGRATIONS_AND_CORRELATION.md`; configuración e inventario consultados en CentOS | Documentación y conectividad observadas; conservar las versiones exactas, sincronización horaria y permisos efectivos al ejecutar el experimento |
| 2. Diseñar arquitectura e integración y flujo de información | Angular → Nginx → API ASP.NET Core → PostgreSQL; colectores y motor explicados abajo; migraciones versionadas | Diseño implementado y compilado; verificar carga y tiempos del despliegue candidato antes de extrapolar resultados |
| 3. Integrar y normalizar las cinco herramientas | Parsers de filterlog, Suricata fast/EVE y Wazuh; APIs Checkmk y VMware; evidencia original y normalizada, referencias y activos | CentOS contiene eventos de las cinco herramientas (pfSense/Suricata comparten conector). La recepción actual por sí sola no demuestra ausencia de pérdidas |
| 4. Correlación con al menos cinco reglas y gestión de incidentes | 14 plantillas habilitadas en CentOS; vínculos de evidencia, estado, responsable, comentarios, auditoría y deduplicación; pruebas positivas y negativas | La cantidad de reglas supera el mínimo. La corrección experimental debe contrastarse con un oráculo previo, sin usar el texto IA como verdad |
| 5. Tres escenarios, mediana ≤5 s, cobertura ≥90 %, precisión ≥85 %, pérdidas explicadas y usabilidad | Prevalidación simulada; diez ciclos reales por disponibilidad, conectividad de un endpoint y seguridad diagnóstica; cuestionario, procedimiento y calculadora SUS | Disponibilidad inicial: PING supera 5 s. Tras el ajuste, conectividad verifica 250 paquetes y 270 vínculos; la mediana hasta vínculo del host queda acotada en 3,411–5,415 s. Seguridad: 123 vínculos previstos, mediana 6,409 s desde el primer intento. Navegador: seguridad 4,603–4,875 s y disponibilidad 4,792–4,811 s con tiempo nativo refinado. Faltan un escenario de segmento elegible y SUS de 5–8 personas; los resultados previos se conservan |

## Interfaces y restricciones

| Herramienta | Entrada efectiva | Identidad, severidad y controles | Requisito de operación |
|---|---|---|---|
| pfSense | Syslog recibido por rsyslog, leído como filterlog | IP/puertos, acción, dirección y referencia SHA-256 de línea; categoría `firewall` | UDP 514 en la LAN, reloj y zona America/Santiago; permitir lectura del log al servicio |
| Suricata | Mismo archivo de red; fast/syslog y EVE JSON | Firma, prioridad, protocolo y extremos; categoría `alert`; evidencia original conservada | Confirmar alertas reales y formato configurado; no confundir bloqueos de firewall con alertas IDS |
| Wazuh | `alerts.json`, local en CentOS o SSH de lectura en desarrollo | ID de alerta, agente, IP, grupos, nivel y fecha; categoría `endpoint` | Lectura del archivo y rotaciones; SSH con host conocido y BatchMode en desarrollo |
| Checkmk | REST: hosts y servicios | Nombre/IP del host; transición de estado; categoría `availability` | Cuenta de automatización de lectura; URL del sitio; frecuencia de chequeos de Checkmk independiente de la frecuencia de lectura de AegisSOC |
| VMware | REST de sesión, inventario y guest identity | ID/nombre de VM y transición de energía; categoría `virtualization` | Cuenta de inventario; VMware Tools para IP; cierre de sesión; TLS según configuración existente |

Ollama es un servicio auxiliar de análisis, no una sexta herramienta de eventos ni un sustituto del motor de correlación. No se guardan credenciales en este informe ni en los resultados de prueba.

## Arquitectura corregida

Cada tipo de fuente tiene ahora un ciclo independiente y serial. Un vCenter o un Ollama lento no bloquea la lectura de logs ni el motor. Cada ciclo vuelve a consultar su configuración habilitada, conserva checkpoints y no inicia otra lectura del mismo tipo mientras sigue pendiente la anterior. Las fuentes del mismo tipo se procesan secuencialmente. El motor tiene su propio ciclo y consume únicamente evidencia confirmada en PostgreSQL.

```mermaid
flowchart LR
  F[pfSense y Suricata] --> L[Log de rsyslog]
  W[Wazuh] --> J[alerts.json]
  L --> N[Normalización y evidencia]
  J --> N
  C[Checkmk REST] --> N
  V[VMware REST] --> N
  N --> P[(PostgreSQL)]
  P --> R[Correlación independiente]
  R --> I[Incidente y vínculos]
  I --> P
  P --> A[API con roles y alcance]
  A --> U[Angular mediante Nginx]
```

Valores predeterminados nuevos, configurables en el entorno del servicio:

| Variable | Segundos | Aplicación |
|---|---:|---|
| `AEGISSOC_POLL_SECONDS` | 1 | Wazuh, red, Checkmk y VMware |
| `AEGISSOC_CORRELATION_SECONDS` | 1 | Motor de correlación |
| `AEGISSOC_OLLAMA_POLL_SECONDS` | 30 | Comprobación de conectividad IA |

Se aceptan enteros de 1 a 300. Configuración muestra los intervalos efectivos en modo de solo lectura. Desde 1.16.7, monitoreo y tablas visibles consultan cada 1 s, conservando la cancelación, los límites de espera y la protección frente a consultas superpuestas. Un ciclo puede tardar más que el intervalo y no existe garantía de cinco segundos ante atrasos, fallas o alta carga. La frecuencia de lectura no acelera los chequeos internos de Checkmk ni la disponibilidad de datos de VMware.

Correcciones de correlación: se excluyen eventos futuros; las reglas de coincidencia de seguridad requieren alertas Suricata o eventos de endpoint/alerta Wazuh, en lugar de tráfico genérico de firewall; disponibilidad admite la identidad canónica aunque difiera el nombre informado por Checkmk. El inventario Checkmk/VMware registra alias IP para asociar posteriores registros de red al host conocido. Si una dirección corresponde a varios activos según los alias, no se elige arbitrariamente uno. No se fusionan automáticamente registros históricos duplicados ni se deduce identidad sin datos de fuente.

## Prevalidación reproducible

Requiere PostgreSQL local, permisos locales para crear/eliminar bases desechables, .NET compilado, OpenSSL y directorios de prueba escribibles `/var/ossec/logs/alerts/` y `/home/aegissoc/secrets/`. El ejecutor crea archivos con nombres únicos, un directorio privado bajo `/var/log/`, servidores de simulación HTTP/HTTPS y una base `aegissoc_check_*`; los elimina al terminar. No toca los logs reales ni conecta a CentOS. Las credenciales de los simuladores son desechables.

```bash
dotnet build AegisSOC_App/tests/Checks.csproj
set -a
source ~/.config/aegissoc/dev.env
set +a
python3 -u AegisSOC_App/tests/validate_scenarios.py \
  --output /tmp/aegissoc-validation/scenarios.json
```

Diez repeticiones por escenario, con fase de generación variable y semilla registrada. Ejecuta parsers, colectores, API autenticada y motor reales frente a fuentes simuladas. El sondeo API cada 2 s aproxima la frecuencia de la interfaz, sin medir el renderizado del navegador. El origen temporal es la modificación del simulador. Seguridad espera el alias del endpoint antes de emitir la alerta de red: esta condición favorece una identidad conocida y debe declararse al interpretar el resultado.

| Escenario | Intervención simulada | Oráculo de vínculos por repetición |
|---|---|---|
| Indisponibilidad | VM inicialmente encendida pasa a apagada y host Checkmk UP pasa a DOWN | 1 vínculo VMware y 1 vínculo Checkmk, en incidentes propios; no se inventa una regla combinada VMware/Checkmk |
| Conectividad | Tres bloqueos filterlog del mismo origen/destino y host Checkmk DOWN | 3 vínculos a la regla de ráfaga y 1 a caída de host; no debe generar incidente de seguridad por tráfico de firewall |
| Seguridad repetitiva | Cinco fallos Wazuh y una alerta Suricata del mismo activo | 5 vínculos a ráfaga de autenticación, 1 a alerta IDS y 6 a coincidencia multifuente |

Los siete templates habilitados en esta prueba usan la configuración de migraciones, salvo el umbral de bloqueos reducido a 3 únicamente en la base desechable. `CHECKMK_SECURITY_DOWNTIME` queda habilitada para detectar falsos vínculos en conectividad. Se miden TP/FN/FP como multiconjuntos de relaciones por regla/fuente y activo, cantidad de eventos visibles, tiempo hasta consulta correcta y tiempo hasta correlación. El ejecutor también comprueba que una respuesta lenta de Ollama no retrasa el primer caso y que reevaluar evidencia no crea casos adicionales. Los casos negativos de fechas, ventana, identidad y categoría se prueban además en `CorrelationChecks.cs`.

Resultados locales del 8 de noviembre, conservados con UUID, oráculo, parámetros y hashes en [scenarios-2026-11-08.json](validation/scenarios-2026-11-08.json):

| Escenario simulado | Repeticiones | Mediana visible | Mínimo / máximo | Cobertura / precisión | Eventos faltantes |
|---|---:|---:|---:|---:|---:|
| Indisponibilidad | 10 | 2,0225 s | 2,0105 / 2,0657 s | 100 % / 100 % | 0 |
| Conectividad | 10 | 2,0164 s | 2,0094 / 2,0292 s | 100 % / 100 % | 0 |
| Seguridad | 10 | 3,2253 s | 2,0696 / 4,0212 s | 100 % / 100 % | 0 |

Se observaron 120 eventos y 180 relaciones esperadas en total. Son resultados de prevalidación con simuladores y muestreo API; no miden usabilidad ni tiempos de herramientas reales. La API compiló sin advertencias; pasaron las 240 comprobaciones de integración, los siete casos nuevos de semántica de correlación, 50 comprobaciones generales de backend, siete de actualización del frontend y las de IP pública. Angular compiló en producción. La calculadora SUS pasó ocho comprobaciones con entradas sintéticas que no se guardaron como resultados de personas.

## Disponibilidad real y experimentos restantes

Se completaron diez ciclos reales de apagado/encendido de `CentOS10_BASE` (`192.168.254.105`, VM `vm-1007`), ejecutados por el usuario desde vCenter. El servidor principal y pfSense permanecieron activos. El [informe de la serie](validation/SERIE_DISPONIBILIDAD_2026-11-08.md) conserva el protocolo, recuperaciones y referencias a instantáneas privadas verificadas por SHA-256; el [resumen reproducible](validation/availability-series-01-summary.json) contiene UUID y métricas.

Se capturaron 60 transiciones y los 30 vínculos previstos, sin FN/FP dentro de este oráculo ni errores de captura. Las medianas acotadas hasta persistencia fueron 0,106–1,350 s para VMware OFF, 2,297–4,300 s para host DOWN y 24,136–26,139 s para PING CRIT. PING excede cinco segundos; no se midió renderizado en navegador. Al cerrar los diez ciclos se redujo su intervalo de chequeo de 60 s a 1 s solo en esta VM. El cambio está verificado en configuración efectiva y su rendimiento aún no se ha medido. Los resultados de la serie conservan la configuración original.

Después del ajuste se completaron diez ciclos reales de conectividad de la misma VM, con ráfagas UDP bloqueadas por pfSense y una desconexión local independiente con recuperación automática. Se reconciliaron 250 envíos/líneas/bloqueos normalizados, 20 eventos de caída y 20 de recuperación: 290 eventos únicos y 270 vínculos previstos, sin FN/FP en este oráculo. VMware permaneció ON. El [protocolo e informe](validation/PROTOCOLO_CONECTIVIDAD_2026-11-08.md) y el [resumen verificado](validation/connectivity-series-01-summary.json) documentan hashes, UUID y límites. No equivale a un corte completo de segmento ni demuestra que bloquear el puerto de diagnóstico causara la desconexión.

PING alcanzó una mediana hasta persistencia de 1,955–3,958 s y hasta vínculo de 2,304–4,307 s, bajo la nueva configuración. Host DOWN quedó en 2,678–4,682 s hasta persistencia y 3,411–5,415 s hasta vínculo: el umbral de cinco segundos es indeterminado con esa resolución para el vínculo del host. Las consultas SQL no miden aparición en navegador. Los datos nuevos no reemplazan los resultados desfavorables de disponibilidad inicial.

La serie real de seguridad también se completó: 50 intentos SSH, diez marcadores IDS, 60 eventos únicos y 123 vínculos previstos, sin FN/FP en el oráculo limitado. La mediana hasta todos los vínculos fue 6,409143 s desde el primer intento y 5,148883 s desde el fin del último; ambas superan cinco segundos. Se conservaron las ventanas de correlación entre ensayos. Véanse [informe y límites](validation/PREPARACION_SEGURIDAD_2026-11-08.md) y [resumen verificado](validation/security-series-01-summary.json).

Para las mediciones restantes y cualquier repetición adicional:

1. Identificar una VM, endpoint y segmento de laboratorio que puedan intervenirse y recuperarse. Registrar versiones exactas, build, reglas/umbrales, relojes sincronizados y desfase. Separar los datos de prueba mediante un identificador de ejecución.
2. Elaborar antes de cada intervención el oráculo de relaciones evento–incidente, incluyendo negativos de otro activo, fuera de ventana y actividad benigna. Conservar las etiquetas de los revisores y su justificación.
3. Ejecutar diez veces cada escenario, variando la fase del sondeo. Capturar la hora del hecho en la fuente, la primera persistencia normalizada, la primera aparición en navegador y el incidente. Conservar registros de origen, UUID, parámetros, capturas y hashes. No reemplazar la hora del hecho por `occurred_at` de Checkmk/VMware: actualmente estos conectores fechaban la observación en AegisSOC, no el hecho upstream.
4. Reponer los servicios tras cada intervención y verificar que todas las fuentes recuperan su estado. Comparar evidencia generada, recibida y visible. Documentar pérdidas o rechazos.
5. Calcular mediana/mínimo/máximo de consolidación por escenario; cobertura TP/(TP+FN) y precisión TP/(TP+FP). Reportar también resultados desfavorables. Una prueba simulada o un simple HTTP 200 no satisface este experimento.

## Usabilidad con participantes reales

Aplicar a 5–8 operadores, administradores o estudiantes avanzados, con consentimiento y códigos pseudónimos. Las cuatro tareas de la tesis son localizar un incidente activo, identificar activo y fuentes, revisar historial y filtrar eventos. Registrar éxito, duración y ayuda requerida antes de aplicar las diez preguntas SUS en su orden original. Usar una versión española documentada, por ejemplo la del [estudio de desarrollo y validación de Sevilla-González et al.](https://pmc.ncbi.nlm.nih.gov/articles/PMC7773510/), conservando la referencia y versión aplicada.

El [kit de aplicación SUS](usability/LEEME.md) contiene el cuestionario publicado en español, el procedimiento, consentimiento y bitácora revisados visualmente. Entregar la página 3 del procedimiento y el cuestionario a cada persona; reservar las páginas 1, 2 y 4 para quien facilita. No hay respuestas humanas recogidas.

Copiar `usability/respuestas.template.json` fuera del repositorio y agregar cada registro real a `participants` siguiendo `participant_schema`. Completar `questionnaire_version`, consentimiento, diez respuestas enteras de 1 a 5 y resultados de las cuatro tareas. La plantilla vacía no se puntúa.

```bash
python3 AegisSOC_App/tests/summarize_usability.py respuestas-reales.json \
  --output resultado-usabilidad.json
```

La calculadora usa respuesta menos 1 en ítems impares y 5 menos respuesta en pares; multiplica la suma por 2,5. Informa puntuaciones individuales y mediana; 68 es el umbral fijado por esta tesis. Rechaza respuestas incompletas, IDs repetidos, ausencia de consentimiento y tiempos inválidos. Una puntuación SUS es una escala de 0–100 y no una tasa de correlación. No se han recogido respuestas humanas en esta revisión.

## Corte de CentOS consultado

El 8 de noviembre se verificó por SSH de lectura `minino@192.168.254.5`: CentOS Stream 10, API/Nginx/PostgreSQL activos, `/health` correcto y publicación `20261105T142215Z-9bc5f37b3c88`. Las cinco integraciones estaban habilitadas y `healthy`; había 14 reglas activas. La base tenía 772 eventos Checkmk, 2.686 alertas Suricata, 66.855 registros de firewall, 1 evento VMware y 306.777 eventos Wazuh en ese corte. Los totales cambian con la ingesta. Estas observaciones corresponden al código desplegado antes de esta corrección.

No se detuvieron VMs ni se interrumpió la red para obtener estos datos. Las nuevas comprobaciones se ejecutaron con bases locales desechables.

## Publicación y verificación posterior

Se activó AegisSOC **1.16.5** con el procedimiento versionado existente, sin migraciones nuevas (`AEGISSOC_MIGRATION_FROM=17`). El paquete se construyó desde una copia de trabajo separada, con el commit local `fc97ef573638cf22c4fffc90a655043230dedd8a`, en la rama `codex/tesis-objetivos-20261108`. El espacio de desarrollo conserva sus cambios para revisión.

- Identificador: `20261108T072632Z-fc97ef573638`.
- Paquete local: `~/.local/state/aegissoc/releases/aegissoc-20261108T072632Z-fc97ef573638.tar.gz`.
- SHA-256: `4890503b165add5434424c3b594905d20432bbee9813d4f82c99ee79b019c6c5`.
- API activa: `/home/aegissoc/releases/api/20261108T072632Z-fc97ef573638`.
- Interfaz activa: `/usr/share/nginx/aegissoc-releases/20261108T072632Z-fc97ef573638`.
- Respaldo privado de datos, configuración, claves y referencias previas: `/home/aegissoc/backups/deploy-20261108T072632Z-fc97ef573638`.

El activador verificó checksum, Nginx, salud API y HTTPS con el certificado del laboratorio. Después se verificaron API/Nginx/PostgreSQL activos, las cinco fuentes `healthy`, lecturas recientes de Wazuh/red/Checkmk/VMware con edades de 0,3–1,1 s en el corte y Ollama dentro de sus 30 s. Ambos lectores tenían cero bytes pendientes y cero errores de formato acumulados en esa instalación. Se observaron eventos nuevos Wazuh y Checkmk después de activar; no hubo advertencias en el journal del periodo inspeccionado. No había alias IP asignados a múltiples activos en el corte posterior.

Antes de activar, una consulta de la ventana de 600 s de correlación sobre los datos reales devolvió 195 filas con índice temporal en aproximadamente 0,55 ms. Esta observación justifica el ensayo de frecuencia en la carga actual; no certifica capacidad bajo volumen mayor. Las series reales de apagado y conectividad del endpoint quedaron completadas posteriormente, con los límites indicados arriba. La serie de seguridad se completó después con las limitaciones y tiempos desfavorables indicados arriba; la visibilidad en navegador se midió posteriormente con los resultados indicados al final; la evaluación humana sigue pendiente.

Reversión del código, si fuera necesaria:

```bash
ssh minino@192.168.254.5 \
  'sudo -n bash /home/aegissoc/backups/deploy-20261108T072632Z-fc97ef573638/rollback.sh /home/aegissoc/backups/deploy-20261108T072632Z-fc97ef573638'
```

El procedimiento de reversión conserva la evidencia posterior al respaldo; una restauración completa de datos es una operación distinta.

## Corrección posterior: recuperación y ventana de seguridad, versión 1.16.6

Después de cerrar conectividad se instaló el agente Wazuh en la VM de prueba. Su arranque produjo actividad posterior a caídas ya recuperadas, que el motor anterior aún asociaba por compartir activo y ventana de diez minutos. El corte de las 13:54:36 registró 440 relaciones `CHECKMK_SECURITY_DOWNTIME` en los incidentes 56 y 57 (220 cada uno). Se conservan como evidencia desfavorable para revisión; no pertenecen a los resultados de conectividad ni se cuentan como aciertos. No se cerraron ni se borraron automáticamente.

La revisión 1.16.6 delimita cada caída con la primera recuperación UP/OK/WARN del mismo activo y servicio, y excluye señales posteriores. Aplica además el lookback configurado de seguridad. Conserva evidencia recibida tarde si su momento real está dentro del intervalo válido. Pasaron cinco regresiones nuevas, 240 comprobaciones de integración, 50 generales de backend y siete de actualización del frontend; API y Angular compilaron correctamente.

Se activó el paquete `20261108T165935Z-8e6ec49b0551`, commit local `8e6ec49b0551b559ca7b8d132b1a679a91fe3231`, sin migraciones nuevas. SHA-256 del archivo: `07733f323187c0ff40594e08a877ec560b885af2db4485839e0f17a7b7f2c759`. Respaldo y reversión: `/home/aegissoc/backups/deploy-20261108T165935Z-8e6ec49b0551`. La API activa confirmó `AegisSoc.Api/1.16.6`, salud API/base correcta, las cinco integraciones saludables y ambos lectores con backlog y errores de formato cero. Las series anteriores corresponden a 1.16.5 y conservan su versión y configuración; no se reasignan a la revisión nueva.

El [informe de seguridad](validation/PREPARACION_SEGURIDAD_2026-11-08.md) conserva el diagnóstico inicial de la firma, su corrección y las diez repeticiones posteriores con alertas reales de Wazuh y Suricata. El usuario confirmó la retirada de las dos entradas temporales en pfSense al finalizar. Las mediciones posteriores de navegador y mejoras de latencia se documentan al final. Sigue pendiente resolver la elegibilidad del corte de segmento y aplicar el kit SUS a personas reales.


## Iteración 1.16.7: instrumentación de navegador

Se reduce el sondeo nativo de las fuentes a 1 s (Ollama conserva 30 s) y el refresco de tablas/resumen a 1 s. Se conservan los límites de espera, ciclos seriales independientes y guardas de consultas superpuestas. Las filas incluyen su UUID en `data-record-id` para conciliar la representación DOM con la evidencia persistida, sin mostrar detalles de instrumentación al operador. Esta mejora requiere medición nueva: los resultados anteriores no se recalculan como si hubieran utilizado esta versión.


## Validación posterior de navegador: 1.16.8

El [informe de visibilidad y latencia](validation/VISIBILIDAD_NAVEGADOR_2026-11-08.md) conserva una serie de diez repeticiones de seguridad lenta en 1.16.7 (mediana 9,357–9,610 s hasta eventos vinculados e incidentes visibles), identifica un filtro JSON que recorría más de 419.000 filas y documenta su corrección mediante predicados sobre columnas indexadas. El conteo equivalente pasó de aproximadamente 2.745 ms a 5,132 ms en el laboratorio.

Diez repeticiones nuevas de seguridad en 1.16.8 concilian 50 flujos SSH, 50 alertas Wazuh y diez IDS, 60 eventos únicos y 122 vínculos esperados, sin FN/FP en ese oráculo. La mediana desde el primer intento hasta eventos vinculados e incidentes renderizados fue 4,603–4,875 s, con máximo 5,631–5,903 s. Se conservó el mismo estímulo secuencial y el contexto de correlación; no se cambiaron las tareas para reducir artificialmente su duración.

Diez ciclos nuevos de disponibilidad verifican 30 señales/vínculos primarios y recuperación completa. Las medianas por señal hasta la fila visible quedan por debajo de cinco segundos. La mediana conjunta conservadora, desde el intervalo físico de la orden, es 4,594–5,022 s (indeterminada). Una consulta independiente posterior obtuvo los 20 eventos nativos de vCenter: el origen `VmPoweredOffEvent`, conciliado uno a uno dentro de los intervalos originales, reduce la mediana conjunta a 4,792–4,811 s. Se explicita que la calibración fina del reloj de vCenter se efectuó después de la serie; no se eliminan las cotas físicas anteriores ni los máximos desfavorables. Los 34 vínculos adicionales de contexto se conservan para revisión, sin inferir precisión global de esta serie de latencia.

Chrome ejecutó el renderizado real de filas visibles y una comprobación separada de detalle con ambas fuentes; no mide percepción humana. La cuenta temporal es de solo lectura y se revoca al cerrar. Las fuentes reales, los hashes y la instrumentación permanecen separados de las simulaciones. La topología del colector continúa en 192.168.254.0/24, según la instrucción del usuario; no se añade una tarjeta WAN.

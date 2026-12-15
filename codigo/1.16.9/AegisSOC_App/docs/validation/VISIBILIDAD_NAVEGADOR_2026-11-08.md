# Visibilidad en navegador y corrección de latencia

## Entorno e instrumento

El 8 de noviembre de 2026 se ejecutaron pruebas reales en CentOS `192.168.254.5`, con la VM reservada `CentOS10_BASE` (`vm-1007`, `192.168.254.105`). Se preservan las series anteriores, sus resultados desfavorables y sus limitaciones.

La automatización usa Google Chrome 157.0.8103.38 mediante Playwright, una cuenta temporal de solo lectura, vistas de Eventos e Incidentes filtradas por el activo y dos instancias con documentos visibles. No modifica respuestas de API, introduce eventos ficticios ni fuerza refrescos. Registra filas con UUID dentro del área visible, después de dos callbacks `requestAnimationFrame`, junto con su contenido, reloj del navegador y capturas de pantalla. El tamaño de la ventana es 1680×1800. Se trata de renderizado real en Chrome sin ventana física, separado de la evaluación SUS y de la percepción humana.

Se verifica tanto la primera aparición de cada evento como su estado vinculado y la fila del incidente con la fecha de última evidencia correspondiente. Una inspección adicional del detalle confirmó activo, ambas fuentes y evidencia SSH/IDS. La vista informa explícitamente su límite de 200 eventos relacionados; no se afirma que todos los eventos históricos de un caso hayan sido renderizados.

Los tiempos de seguridad se acotan mediante consultas UTC al colector antes y después de cada serie. Se conserva la unión de los límites de transporte/planificación; no se supone simetría de red. Los intentos SSH y la base usan el reloj del colector, mientras que UDP y Chrome usan el del controlador externo. El timestamp de análisis Wazuh no reemplaza el hecho físico: para cada evento SSH se usa conservadoramente el intervalo completo de los cinco intentos.

## Diagnóstico conservado: versión 1.16.7

Se redujeron adquisición y actualización de la vista a un segundo, conservando salud de Ollama cada 30 s, correlación cada segundo y guardas frente a consultas superpuestas. Diez repeticiones reales mantuvieron cinco intentos SSH secuenciales con pausas de 0,2 s y un marcador UDP específico detectado por Suricata. Cada ensayo conservó las ventanas previas de correlación y un usuario inexistente distinto.

El [resumen verificado de la serie 01](security-visible-01-summary.json) contiene 50 flujos SSH, 50 alertas Wazuh, diez alertas IDS y 123 vínculos previstos, sin FN/FP en el oráculo limitado. La mediana desde el primer intento hasta todas las filas de eventos vinculados e incidentes visibles fue **9,357–9,610 s**; desde el último intento fue 8,004–8,257 s. El objetivo de cinco segundos no se cumplió.

Se identificó que el filtro genérico `to_jsonb(r)->>'assetKey'` serializaba y recorría más de 419.000 filas. Un `EXPLAIN (ANALYZE, BUFFERS)` de lectura midió aproximadamente 2.745 ms para el conteo filtrado. Aumentar la frecuencia sin corregir esa consulta no resolvía la espera.

## Corrección desplegada: versión 1.16.8

Se sustituyeron predicados JSON por columnas proyectadas para activo, fuente, categoría, severidad y estado donde el modelo conoce esas columnas; las fuentes de activos/incidentes se filtran mediante su arreglo. Se conservan parámetros SQL y alcance por sede/rol. La consulta equivalente por activo utilizó el índice existente `ix_event_asset` y midió aproximadamente **5,132 ms** en el corte posterior. Es una observación del plan y carga del laboratorio, no una garantía de rendimiento general.

Publicación: `20261108T175343Z-182409e7e17b`, commit `182409e7e17b4d8848802218053abab759029eef`. SHA-256 del paquete: `8faccebc7f79e205303c96394388fba5308ff305f17e6f5070ab68e8de122792`. Respaldo: `/home/aegissoc/backups/deploy-20261108T175343Z-182409e7e17b`. No se añadieron migraciones ni se alteraron los resultados anteriores. Se preservaron las cuentas y sesiones existentes.

## Seguridad: diez repeticiones después de corregir el filtro

Se conservó el mismo estímulo secuencial y los controles VMware ON/Checkmk UP/PING OK. No se cambió el patrón a conexiones simultáneas ni se reiniciaron ventanas para favorecer la medición. El [resumen verificado de la serie 02](security-visible-02-summary.json) reconcilia 50 flujos SSH distintos, 50 alertas originales y normalizadas Wazuh, diez alertas originales y normalizadas IDS y 122 vínculos previstos: 50 de ráfaga, diez IDS, 60 entre fuentes y dos de alta severidad condicional. TP=122, FN=0 y FP=0 exclusivamente en ese oráculo. La diferencia con 123 de la serie anterior responde a la agregación nativa condicional Wazuh, no a una pérdida.

| Medida por ensayo | Mediana (s), acotada | Mínimo (s), acotado | Máximo (s), acotado |
| --- | ---: | ---: | ---: |
| Primer intento SSH → todas las filas vinculadas e incidentes | 4,603–4,875 | 3,624–3,896 | 5,631–5,903 |
| Último intento SSH → todas las filas vinculadas e incidentes | 3,320–3,593 | 2,348–2,620 | 4,344–4,617 |
| Mayor tiempo evento-fuente → evento visible de cada ensayo | 1,865–3,420 | 0,897–2,445 | 2,861–4,419 |

La mediana cumple cinco segundos incluso usando el límite superior del origen primario. El máximo no cumple; no se promete un límite para cada evento. Las filas de incidente no sustituyen la prueba separada de detalle y no miden comprensión del usuario. Una firma IDS diagnóstica y contexto conservado no acreditan detección general de ataques ni diez creaciones independientes de casos desde una base vacía.

## Disponibilidad y alcance de conectividad

Se completaron diez ciclos reales nuevos de disponibilidad, cada uno con apagado y encendido por vCenter, pérdida ICMP independiente y tres muestras finales VMware ON/host UP/PING OK. El [resumen verificado](availability-visible-02-summary.json) concilia 30 eventos primarios y sus 30 vínculos. Las medianas evento→fila visible fueron VMware OFF 0,667–0,954 s, host DOWN 3,959–4,438 s y PING CRIT 3,494–3,803 s. El máximo PING fue 5,664–5,959 s.

Con el intervalo físico conservador entre inicio de orden y confirmación OFF, la mediana hasta todas las filas vinculadas e incidentes fue 4,594–5,022 s: **indeterminada** frente a cinco segundos. Para reducir esa incertidumbre se recuperaron, mediante SOAP de solo lectura, los 20 eventos originales de vCenter. Cada `VmPoweredOffEvent` corresponde a una y solo una orden del ciclo dentro de su intervalo original. Ocho consultas `CurrentTime` acotaron el reloj de vCenter respecto del navegador en −0,003394 a +0,015068 s. Con el origen nativo, la mediana fue **4,792–4,811 s**, mínimo 3,628–3,647 s y máximo 6,314–6,332 s. Se conserva el resultado físico original: esta es una precisión temporal posterior independiente, con estabilidad del reloj durante la serie asumida y comprobación de consistencia por ciclo, no una sustitución silenciosa del criterio. Véanse [EventManager.QueryEvents](https://developer.broadcom.com/xapis/vsphere-web-services-api/latest/vim.event.EventManager.html), [EventFilterSpec](https://developer.broadcom.com/xapis/vsphere-web-services-api/latest/vim.event.EventFilterSpec.html) y `scripts/read-lab-vcenter-events.py`.

Hubo además 29 vínculos `CHECKMK_SECURITY_DOWNTIME` y cinco `WAZUH_SURICATA_SAME_ASSET` sobre evidencia nueva del contexto conservado. No se incluyen automáticamente como TP ni FP del experimento de disponibilidad. No se infiere precisión global de los 30 vínculos primarios. Se conservan las alertas de arranque y el contexto de seguridad previo. El cierre auxiliar del capturador falló inicialmente por ausencia de su directorio de marcador; se creó y se solicitó el cierre normal, que quedó registrado a las 18:05:58 UTC. No se repitió un undécimo ciclo ni se alteraron las diez instantáneas verificadas.

La prueba previa de desconexión de un endpoint conserva explícitamente ese alcance y no se convierte en un corte de segmento por cambiar el título del informe. El diagnóstico real del segmento se informa por separado al cerrar su captura.

El usuario indicó mantener `CentOS10_AegisSOC` en `192.168.254.0/24`, sin tarjeta en la WAN/NAT `192.168.250.0/24`. Se respeta esa topología. Un navegador externo que accede a CentOS a través del único pfSense pierde su ruta durante el aislamiento enrutado; no puede recibir evidencia nueva en ese periodo. El tiempo interno de procesamiento, el acceso HTTP desde fuera y el renderizado desde fuera son medidas distintas.

## Reproducción y custodia

- `scripts/observe-lab-browser.cjs`: DOM visible, respuestas reales y capturas; credenciales privadas fuera del repositorio.
- `scripts/calibrate-lab-clock.py`: límites de desfase antes/después.
- `scripts/run-lab-browser-security.py`: protocolo previo, estímulos reales, captura y conciliación de fuentes.
- `scripts/summarize-lab-browser-security.py`: verificación de hashes, fuentes, UUID, vínculos y tiempos de renderizado.
- `scripts/run-lab-browser-availability.py` y `scripts/summarize-lab-browser-availability.py`: ciclos de VM, recuperación y señales primarias.
- `scripts/lab-vcenter-power-cycle.py`: identidad de VM reservada, estado inicial ON, restauración en `finally` y proceso independiente de encendido a 15 s. Las operaciones se contrastaron con la documentación oficial de [apagado](https://developer.broadcom.com/xapis/vsphere-automation-api/latest/api/vcenter/vm/vm/power__action%3Dstop/post/) y [encendido](https://developer.broadcom.com/xapis/vsphere-automation-api/latest/api/vcenter/vm/vm/power__action%3Dstart/post/).
- `scripts/probe-lab-segment.py`: diagnóstico acotado de elegibilidad del aislamiento enrutado; no equivale a diez repeticiones de tesis.

La evidencia de navegador y fuente permanece privada bajo `~/.local/state/aegissoc/validation/2026-11-08/browser-latency/`. Los resúmenes públicos contienen UUID y hashes. No se guardan contraseñas ni cookies en el repositorio; la cuenta observadora debe quedar deshabilitada y sin sesiones al cerrar las pruebas.

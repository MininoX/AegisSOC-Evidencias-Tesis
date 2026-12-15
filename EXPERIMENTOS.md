# Repetición de los experimentos

## Conciliación de los datos entregados

```sh
python3 reproducir.py
```

Además del recálculo numérico, ejecuta los tres verificadores originales sobre Capturas-Publicas-Verificables.zip. Comprueba fuentes seleccionadas, relaciones, negativos, recuperación, relojes y filas DOM. Los resultados numéricos coinciden con los obtenidos del archivo original privado. VERIFICACION_CAPTURAS.json indica los campos comparados. PROCEDENCIA_PUBLICA.json, dentro de ese ZIP, conserva la huella de cada original y la de su selección pública.

La selección elimina eventos ajenos, texto libre y celdas DOM no usadas. Por eso sus hashes difieren de los originales y no prueban los campos omitidos. Se conservan los tiempos, UUID, reglas, campos del oráculo, negativos y celdas de estado/fecha necesarios para los verificadores. No son capturas nuevas ni resultados simulados.

## Preparar otra ejecución física

1. Instala 1.16.8 para disponibilidad y seguridad o 1.16.9 para salida controlada, siguiendo MANUAL_INSTALACION.md. Comprueba las migraciones y las catorce reglas del corte.
2. Mantén el colector en LAN 192.168.254.0/24, pfSense en .1, colector en .5, VM reservada CentOS10_BASE/vm-1007 en .105 y destino de control 192.168.250.110, o adapta coherentemente todas las constantes. CONFIGURACION.json indica los recursos documentados de las dos VM y las ausencias del inventario.
3. Prepara los cinco orígenes: syslog/filterlog y Suricata, Wazuh 5710/5712, Checkmk host/PING y servicio TCP de control, vCenter ON/OFF. Configura credenciales locales de lectura y una cuenta observadora temporal. No reutilices sesiones ni secretos de la entrega.
4. Usa un controlador con Python 3.10+, Node, Chrome y Playwright. Instrumentacion-Laboratorio.zip incluye los scripts conservados. AEGISSOC_PLAYWRIGHT_MODULE permite indicar el módulo instalado; los scripts contienen direcciones y rutas del laboratorio que debes revisar. Las versiones exactas de aplicación y sus dependencias están en VERSIONES.json y los lockfiles. La versión de Chrome documentada en el informe histórico es 157.0.8103.38; no se distribuye el navegador.
5. Sincroniza relojes y conserva calibración antes/después. Usa una carpeta de salida privada nueva; los ejecutores se niegan a sobrescribir capturas. Asegura la recuperación independiente antes de apagar una VM o activar una regla de bloqueo. No ejecutes estos controladores sobre infraestructura ajena al laboratorio reservado.
6. Preserva el protocolo previo, todas las repeticiones, abortos, pilotos, recuperaciones y los errores. Las series originales no se reetiquetan como una ejecución nueva.

## Scripts por familia

| Familia | Ejecutores conservados | Verificador |
|---|---|---|
| Disponibilidad | run-lab-browser-availability.py, lab-vcenter-power-cycle.py, read-lab-vcenter-events.py | summarize-lab-browser-availability.py |
| Seguridad | run-lab-browser-security.py, emit-lab-security.py, run-lab-security-series.py | summarize-lab-browser-security.py |
| Salida controlada | run-lab-segment-egress.py, capture-lab-egress.py, pfsense-lab-rule.cjs, prepare/restore-lab-egress-checkmk.py | summarize-lab-segment-egress.py |
| DOM y relojes | observe-lab-browser.cjs, calibrate-lab-clock.py | Integrados en cada summarize-* |

## Oráculos y criterios

Disponibilidad: diez apagados/encendidos, tres señales y 30 vínculos primarios. Los 29 + 5 vínculos adicionales no tienen clasificación global. Seguridad: cinco intentos SSH rechazados y un marcador UDP IDS por repetición; 60 eventos y 122 vínculos del oráculo. Salida: diez ensayos, 25 bloqueos UDP y una señal CRIT por ensayo, recuperaciones separadas; 270 eventos y 260 vínculos. La salida solo afecta conexiones nuevas hacia un destino, no toda la WAN.

La mediana se compara con cinco segundos conservando cotas temporales. La refinación nativa posterior y CRIT nativo son medidas separadas. Las versiones son distintas; para comprobar una campaña uniforme futura debes congelar un artefacto y repetir todas las familias sin cambiarlo durante la campaña.

Los protocolos previos exactos están en configuraciones/ dentro de AegisSOC-Evidencias-Tesis.zip. Ese paquete también contiene las respuestas SUS anonimizadas y el cálculo. SUS no sustituye tareas medidas, evaluación etiquetada de IA ni restauración integral.

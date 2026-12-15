# Evidencias de tesis AegisSOC

[Descargar paquete completo](./AegisSOC-Evidencias-Tesis.zip)

Validaciones del 8 de noviembre de 2026. Revisión y recálculo: 14 de diciembre de 2026.

## Reproducir los resultados

Descarga este repositorio como ZIP y extráelo, o clónalo. Con Python 3.10 o posterior, desde su carpeta ejecuta:

```sh
python3 reproducir.py
```

El programa comprueba los hashes publicados, abre el paquete en una carpeta temporal y reproduce medianas, mínimos, máximos, conteos y SUS. Usa solo la biblioteca estándar, no instala programas ni se conecta al laboratorio. Contrasta cincuenta filas de latencia con treinta repeticiones y comprueba 30, 60 y 270 eventos únicos de disponibilidad, seguridad y salida controlada.

También puedes extraer `AegisSOC-Evidencias-Tesis.zip` en una carpeta y ejecutar `python3 scripts/recalcular.py` desde ella.

## Archivos para consulta directa

- [Latencias por repetición](./Latencias_por_repeticion.csv).
- [Conteos y límites de cada escenario](./Conteos_series.csv).
- [Seis respuestas SUS anonimizadas](./SUS_anonimizado.csv).
- [Configuración documentada](./CONFIGURACION.json).
- [Versiones, commits de publicación y hashes del software](./VERSIONES.json).
- [Procedencia y transformaciones de los datos](./PROCEDENCIA.json).
- [Manifiesto SHA-256 del contenido del paquete](./MANIFIESTO_DEL_PAQUETE.json).
- [SHA-256 de los archivos de este repositorio](./SHA256SUMS.txt).

## Contenido del paquete completo

Incluye 72 archivos: treinta registros por repetición derivados de resúmenes conciliados, CSV, resultados seleccionados, scripts de recálculo, dieciocho scripts conservados de instrumentación y verificación, protocolos originales, configuración documentada, versiones y manifiesto. Su README describe el procedimiento y los requisitos para preparar una réplica en el laboratorio.

## Alcance

La reproducción numérica funciona con los datos incluidos. Repetir los estímulos reales requiere el laboratorio VMware/pfSense/Suricata/Wazuh/Checkmk/AegisSOC descrito, sus permisos y dependencias. Los scripts de instrumentación pueden intervenir temporalmente la red o las VM y no se ejecutan al recalcular.

Los datos por repetición son derivados; las capturas primarias completas, pantallas, formularios identificables y credenciales no están publicados. Por ello este repositorio permite reproducir las métricas, pero no constituye una instalación completa ni una verificación independiente de todos los registros nativos. Faltan partes del inventario y de la configuración efectiva.

Se conservan los límites: cortes distintos 1.16.8/1.16.9; disponibilidad física y salida física con resultado indeterminado frente a cinco segundos; 34 vínculos adicionales de disponibilidad sin clasificar; sin evaluación etiquetada de IA ni restauración integral con RTO/RPO. SUS n=6: media 87,50, mediana 86,25 y DE muestral 5,24, sin bitácoras completas por tarea.

## Cita

AegisSOC. (2026). *Evidencias de tesis: datos, scripts y configuración documentada* [Repositorio]. GitHub. https://github.com/MininoX/AegisSOC-Evidencias-Tesis

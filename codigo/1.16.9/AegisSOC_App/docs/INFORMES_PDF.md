# Nombres de análisis e informes PDF

Los análisis del asistente IA tienen un nombre de hasta 240 caracteres. En «Nuevo análisis» se puede indicar un nombre propio; si se omite, se usa el título del evento o incidente seleccionado. El nombre aparece en la tabla y participa en la búsqueda y el ordenamiento. Un administrador puede modificarlo desde la ficha, con registro de auditoría.

La migración `013_analysis_titles.sql` asigna nombres a los análisis anteriores a partir de su incidente o primera evidencia conservada. Si esa evidencia ya no está disponible, utiliza fecha e identificador. Conserva los nombres existentes y los resultados del modelo. La API comprueba la columna nueva en `/health`.

Cada fila del asistente IA y cada ficha de análisis ofrece «Descargar PDF». Es una descarga individual, independiente de los filtros o la página de la tabla. El archivo incluye el nombre y parte del identificador para distinguirlo de otros informes. La descarga conserva los permisos de consulta y queda auditada.

La descarga de resultados de las demás secciones conserva los filtros y formatos existentes. Todos los PDF usan A4, el logo color oficial, una referencia de documento, fecha con zona horaria, alcance, encabezado y pie repetidos, y numeración «Página X de Y». Los textos introductorios y de pie cambian según el tipo de información. Se explicitan los filtros sin resultados y los conjuntos truncados.

El análisis IA presenta resumen, hallazgos, recomendaciones, limitaciones, confianza declarada y revisión del analista en secciones. El informe individual también relaciona la evidencia conservada con sus identificadores. Los textos largos continúan en páginas sucesivas y cada análisis adicional de una descarga conjunta comienza en una página nueva.

## Verificación

```bash
dotnet build AegisSOC_App/tests/Checks.csproj
dotnet run --no-build --project AegisSOC_App/tests/Checks.csproj
dotnet run --no-build --project AegisSOC_App/tests/Checks.csproj -- --pdf-samples
```

El último comando genera casos visuales de informe extenso, conjunto parcial y consulta sin resultados en `/tmp/aegissoc-qa/layout` (configurable mediante `AEGISSOC_PDF_CHECK_DIR`). La suite `tests/integration.py` usa una base desechable para verificar nombres, búsqueda, permisos, auditoría, recuperación y exportaciones de todos los tipos. Produce muestras adicionales en `/tmp/aegissoc-qa/`. Renderizar con Poppler y revisar los PNG, además de las comprobaciones de texto.

Para actualizar la producción que ya tiene aplicadas las migraciones 002–012, usar `AEGISSOC_MIGRATION_FROM=13` según la pauta de despliegue. El paquete publica el logo también en `api/Branding/`, sin depender de una ruta al frontend en el servidor.

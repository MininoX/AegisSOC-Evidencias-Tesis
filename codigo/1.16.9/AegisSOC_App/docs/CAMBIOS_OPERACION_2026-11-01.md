# Cambios de operación y experiencia

Implementación local del informe del 1 de noviembre de 2026. Se conservaron los cambios que ya existían en el workspace.

## Alcance acordado

Se implementaron las correcciones funcionales y mejoras de experiencia del informe, **exceptuando el punto 2 P1 por instrucción del usuario**: no se agregó caducidad automática de estados ni el aviso de recolección pausada. En su lugar, desarrollo ejecuta los mismos colectores contra las fuentes del laboratorio, manteniendo la base de datos local.

CentOS se consulta mediante SSH de lectura para los dos logs y mediante los conectores habituales para Checkmk, VMware y Ollama. No se desplegó código ni se cambiaron servicios, permisos o configuración de producción. VMware abre y cierra sus propias sesiones REST para consultar inventario.

Antes de migrar la base local se generó `~/.local/state/aegissoc/backups/pre-operator-experience.dump`. La configuración privada se mantiene fuera de Git; `dev.env` ahora habilita colectores y configura `AEGISSOC_REMOTE_LOG_SSH=minino@192.168.254.5`. Ni el lanzador ni la API de Development admiten PostgreSQL en un host remoto.

## Cobertura del informe

| Punto | Implementación |
|---|---|
| 1 P1, reglas | JSONB tipado mediante CAST, contrato camelCase ruleJson, catálogo validado de plantillas, parámetros guiados, rechazo de condiciones no implementadas y simulación que comparte el evaluador de producción. Claves personalizadas pueden reutilizar una plantilla compatible. |
| 2 P1, caducidad de estados | Excluido. Se mantiene la semántica de conectividad existente. Los colectores están activos también en desarrollo. |
| 3 P1, datos omitidos | Navegación con filtros/paginación/orden en servidor y total de coincidencias. Se busca en todos los registros. Exportaciones comparten filtros y explicitan el límite de 10.000 filas. |
| 4 P1, CSV y PDF | Protección de prefijos de fórmulas en CSV; JSON fiel con metadatos; PDF real generado en servidor. Los tres formatos están disponibles en tablas y Reportes. |
| 5 P1, lector de logs | Lotes desde el checkpoint, sin saltar atrasos; conservación de líneas incompletas; identidad por dispositivo/inodo; lectura de cola pendiente en archivos renombrados antes de pasar al reemplazo; error explícito para líneas superiores a 8 MiB. Diagnóstico de bytes pendientes y errores de formato. Lectura SSH estricta y acotada a los dos logs permitidos. |
| 6 P1, sesión/consultas | Logout confirmado, errores visibles, cookie eliminada aunque falle auditoría y revocación por versión de sesión; consultas de vista canceladas al cambiar de recurso/destruirse y respuestas vinculadas a su generación. Tratamiento común de sesión terminada. |
| 7 P2, filtros/vacíos | Filtros específicos de cada módulo en la URL, búsqueda con espera breve, limpiar filtros, severidad informativa/desconocida y estados separados de carga, sin datos, sin coincidencias y error. |
| 8 P2, reportes | Vista previa, rango validado en cliente/servidor, fechas con offset/UTC, zona explícita y periodo efectivo para activos. CSV/JSON/PDF comparten consulta y conteos. |
| 9 P2, configuración | Catálogo de valores efectivos gestionados por entorno; sin edición de claves que no modifican el servicio. Modelo/dirección efectivos de Ollama visibles. Retención efectiva optativa documentada. |
| 10 P2, correlación | Sin límite silencioso de 5.000 eventos; evidencia consumida por regla/grupo; no reabre casos cerrados con la misma evidencia; última evidencia separada de modificación administrativa; nuevas plantillas no sobrescriben definiciones personalizadas al actualizar. |

## Experiencia de usuario

- Menú por monitoreo, investigación, plataforma y administración; breadcrumb de página actual y enlaces desde métricas del resumen.
- Formularios por tipo de registro con campos, validación, ayudas y envío único. Las contraseñas se ingresan en campo protegido. JSON queda reservado para información técnica avanzada.
- Fichas de eventos con evidencia original/normalizada; fichas de activos con eventos y casos relacionados; casos con seguimiento de estado, responsable, resolución, comentarios, auditoría y análisis relacionados.
- Fuentes presentadas como tarjetas con conectividad, fechas, inventario, diagnóstico y prueba de conexión.
- Reglas explicadas como condición, ventana, cantidad mínima y resultado, con simulación sin crear incidentes.
- IA histórica legible, decisión y observaciones del analista. Generación mediante cola PostgreSQL que persiste tras reinicios y evita duplicar resultados de un mismo trabajo. Las recomendaciones no ejecutan acciones.
- Tipografía mayor, traducciones, indicadores textuales además de color, botones más amplios, cajón móvil de ancho útil y diálogo nativo con bloqueo de fondo, Escape y retorno de foco.

## Ingeniería y operación

Se separaron lectura/exportación, PDF, catálogo de reglas, lector de logs, cola IA y retención en clases propias. Formularios, ficha y diálogo son componentes compartidos; los contratos de paginación, exportación y plantillas tienen tipos explícitos y mapeos de formulario. La configuración de detección sigue siendo un catálogo de plantillas, no un lenguaje genérico de reglas.

Escrituras CRUD y auditoría comparten transacción. La IA libera conexiones PostgreSQL mientras espera a Ollama. Las sesiones REST de inventario se cierran después de usarlas. `/health` comprueba también los objetos de esquema necesarios.

La retención permanece desactivada por defecto. `AEGISSOC_RETENTION_DAYS` positivo limpia por lotes evidencia antigua sin vínculos a incidentes ni análisis; deja registro de auditoría. No se particionaron tablas existentes: esa intervención queda condicionada a mediciones de volumen y latencia, como indicaba la propuesta original.

Los instaladores preparan builds antes de activar, usan `npm ci` y lockfile NuGet, publicaciones versionadas, cambio atómico de enlaces y recuperación de la publicación previa. Las migraciones se aplican una vez por actualización. Se añadió CI con builds, auditoría npm y pruebas contra PostgreSQL desechable. **Los scripts de instalación/actualización se verificaron por sintaxis y lectura, sin ejecutarlos sobre CentOS. El rollback de despliegue debe ensayarse allí antes de publicar.**

Las dependencias glob/minimatch del CLI están fijadas a versiones corregidas mediante overrides, manteniendo Angular 21. Se comprobaron compilación, `ng version`, recorrido de archivos de `npm pack --dry-run` y auditoría. PDFsharp/MigraDoc se fija a 6.2.4 (MIT) y las fuentes Noto incluidas conservan su licencia. NuGet usa lockfile.

## Verificación realizada

- Angular: build de producción correcto; bundle inicial aproximadamente 441 kB, transferencia estimada 115 kB.
- API y comprobaciones .NET: compilación sin errores ni advertencias; publicación Release con lockfile correcta.
- 24 comprobaciones de CSV, reglas, zonas/rangos, lectura superior a 8 MiB, líneas parciales, rotación y PDF.
- 56 comprobaciones de integración en bases `aegissoc_check_*` desechables: autenticación admin/viewer, CSRF, autorización, paginación/búsqueda histórica, reglas, simulación, detalles, casos/comentarios, filtros y formatos, truncamiento, cola IA, recuperación tras reinicio, revocación de cookie y respaldo/restauración.
- La suite invoca además nueve comprobaciones de correlación/retención: evidencia repetida, cierre, evidencia nueva, ventanas mayores de 5.000 eventos y conservación de evidencia relacionada.
- Prueba deliberada de fallo de auditoría: la modificación del activo revierte y no queda aplicada parcialmente.
- PDF de una página y reporte de 19 páginas renderizados con Poppler; revisión de primera/última página, 19 cabeceras y 19 pies de página.
- Auditoría npm sin vulnerabilidades reportadas, incluidas herramientas de desarrollo; NuGet sin paquetes vulnerables reportados.
- Cinco fuentes reales respondiendo tras activar la recolección local; lectura remota de ambos logs con backlog drenado. Una generación breve contra Ollama real devolvió JSON válido en aproximadamente 5,5 segundos. La regresión de cola usa proveedor simulado para ser reproducible.
- API y Angular iniciados con `scripts/dev.sh`, con proxy `/api` funcionando y rechazo HTTP 401 sin sesión.

No se certificó inspección visual/interacción de la aplicación: se intentó de nuevo con la aplicación encendida, pero el servicio de control del navegador devolvió `The browser access host is unavailable`. La revisión visual de PDF sí se realizó. La accesibilidad y la adaptación móvil implementadas necesitan todavía una prueba interactiva en navegador real; no se declara cumplimiento WCAG completo.

## Uso y revisión

Abrir `http://localhost:4200` con la cuenta existente. La versión en ejecución usa PostgreSQL local. Control de procesos:

```bash
scripts/dev.sh status
scripts/dev.sh restart
scripts/dev.sh stop
```

Logs: `~/.local/state/aegissoc/api.log` y `frontend.log`. Tras cambiar el archivo privado de entorno, reiniciar con el lanzador. Para revisar cambios, usar `git diff` y los archivos nuevos; no se creó un commit ni se publicó en producción.

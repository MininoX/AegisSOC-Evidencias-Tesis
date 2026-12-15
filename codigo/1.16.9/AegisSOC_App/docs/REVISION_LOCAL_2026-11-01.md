# Revisión local de AegisSOC

Fecha: 1 de noviembre de 2026, zona America/Santiago.

## Dictamen y alcance

La base técnica compila y la API local está disponible. Sin embargo, **hay fallos funcionales y señales de estado que pueden confundir al operador**. No corresponde afirmar que todo funciona correctamente ni considerar esta revisión una certificación para producción.

Se revisaron frontend Angular, API ASP.NET Core, esquema/migraciones, colectores, correlación, autenticación y scripts. Se compiló el código actual, incluidos los cinco archivos que ya tenían modificaciones locales. No se modificó código de la aplicación, cuentas, registros, conectores ni configuración del laboratorio. El único archivo agregado al repositorio es este informe.

No se pudo realizar inspección visual ni interacción autenticada: el servicio de acceso al navegador estaba indisponible y no se contó con credenciales de aplicación. No se probaron inicio/cierre de sesión completos, rol viewer, operaciones CRUD por HTTP, generación real en Ollama, ingesta de fuentes externas, instalación en CentOS ni restauración de respaldos. Las conclusiones sobre interfaz provienen de las plantillas y estilos; los problemas dependientes de tiempos o interacción se identifican como revisión estática.

## Comprobaciones y resultados

| Comprobación | Resultado |
|---|---|
| `npm run build`, en frontend | Correcto. Bundle inicial 390,91 kB; transferencia estimada 104,91 kB. |
| `dotnet build --no-restore -o /tmp/aegissoc-review-build`, en api | Correcto, cero errores y advertencias. |
| `bash -n` sobre scripts de ambas carpetas | 17 scripts sin errores de sintaxis. No verifica su ejecución ni seguridad operacional. |
| `GET http://127.0.0.1:8080/health` | HTTP 200; API y PostgreSQL responden. |
| `GET /api/v1/auth/csrf` | HTTP 200; las respuestas de API incluyen `Cache-Control: no-store, no-cache, must-revalidate`. |
| Consultas sin sesión a `/auth/me`, `/dashboard/summary`, `/events`, `/admin/users`, `/reports/audit`, bajo `/api/v1` | HTTP 401 en los cinco casos. No prueba la separación admin/viewer. |
| Consultas SQL con conexión en modo solo lectura | Base `aegissoc_dev`; 5.492 eventos, 6 incidentes, 16 activos y 14 reglas. Una cuenta, administradora y habilitada. |
| Estado de fuentes en base local | Las cinco habilitadas y `healthy`, con última revisión de aproximadamente 35,4 horas. Cero eventos ocurridos en las últimas 24 horas al revisar. |
| `npm audit --json` | 16 paquetes señalados con severidad moderada, todos asociados a herramientas de desarrollo. No son 16 fallos independientes de la aplicación. |
| `npm audit --omit=dev --json` | Cero vulnerabilidades reportadas en dependencias de producción. |
| `dotnet list package --vulnerable --include-transitive --format json` | Sin paquetes vulnerables reportados por la consulta NuGet. No garantiza ausencia de vulnerabilidades. |
| Planificación SQL de creación de regla usando Npgsql 10 y parámetros reales | Falla reproducida: SQLSTATE `42804`, parámetro `text` para columna `jsonb`. Se utilizó `EXPLAIN` sin `ANALYZE`, con conexión de solo lectura; no se insertó ninguna regla. |
| Planificación SQL del reporte de eventos con fechas nulas | Correcta con Npgsql 10. No se descargó un reporte autenticado. |

La API existente estaba escuchando en loopback, puerto 8080. No había servidor frontend escuchando en 4200 al comprobar. Las compilaciones validan las fuentes actuales; no se reinició la API existente y su binario en ejecución podría preceder a cambios locales.

Aspectos positivos del código: autorización del lado servidor, cookies HttpOnly y SameSite, claves de sesión persistentes, validación de versión de sesión, contraseñas PBKDF2, limitación de intentos y protección del último administrador. Hay consultas parametrizadas, separación de evidencia original/normalizada y auditoría de numerosas operaciones. La IA almacena recomendaciones y no ejecuta acciones.

## Hallazgos que conviene corregir primero

P1: afecta funciones principales, confianza en los datos o seguridad. P2: afecta claridad y robustez. No se identificó un bloqueo total de la aplicación.

### 1. P1 — La creación de reglas falla y el editor ofrece más libertad de la que el motor soporta

Evidencia: `api/Program.cs:222–225`, `api/IntegrationWorker.cs:494–592`, `frontend/src/app/pages/resource.component.ts:290`.

- El INSERT de reglas envía `rule.GetRawText()` como cadena a `@j`, sin conversión a `jsonb`. La planificación de esa consulta con Npgsql reprodujo el error 42804. Corregir con parámetro JSONB tipado o conversión SQL y verificar creación real en una base de prueba.
- El listado entrega `rule_json`, pero PUT lee `ruleJson`. El editor copia directamente el registro listado: editar la propiedad visible puede devolver éxito sin cambiar la condición.
- El motor selecciona la lógica mediante `switch(rule.Key)` con catorce claves conocidas. Una clave nueva no ejecutará lógica de detección. Propiedades como `match` o `groupBy` no se interpretan de forma general, aunque el JSON dé esa impresión.

Propuesta: presentar las reglas actuales como plantillas compatibles, con campos de ventana, umbral, deduplicación y resultado. Validar capacidades en servidor y rechazar configuraciones sin soporte. Un motor de reglas genérico sería una evolución posterior explícita. Aceptación: la condición guardada coincide con la leída y un conjunto de eventos de prueba demuestra cuándo dispara y cuándo no.

### 2. P1 — “Operativa” no tiene caducidad y puede representar un estado histórico

Evidencia: `api/Program.cs:76`, `frontend/src/app/pages/dashboard.component.ts` (`sourceStatus`), `api/IntegrationWorker.cs:682` y consulta de estado local.

El modo Development no ejecuta colectores salvo activación explícita. Las fuentes conservan su último `healthy` y el panel lo presenta como operativo sin considerar su antigüedad. En esta revisión la última comprobación tenía unas 35 horas. Esto no demuestra conectividad actual con las cinco herramientas.

Propuesta: exponer modo de ejecución y latido del trabajador; mostrar “Recolección pausada en desarrollo” y “Estado sin actualizar”. Calcular caducidad según intervalo real y tolerancia. Mantener separados última consulta exitosa, último intento y último evento. El estado del propio colector debe distinguirse del estado del servicio externo.

### 3. P1 — La búsqueda y la exportación de tablas pueden omitir evidencia sin avisar

Evidencia: `api/Program.cs:165,178,197,248`, `frontend/src/app/pages/resource.component.ts:210–243,333`.

Eventos devuelve 200 registros por defecto; incidentes hasta 1.000 y activos hasta 2.000. La búsqueda y los filtros operan sobre ese subconjunto en el navegador. El CSV de la tabla exporta únicamente ese subconjunto filtrado. La base local contiene 5.492 eventos, por lo que un evento antiguo puede existir y no encontrarse desde la búsqueda actual. Los reportes tienen un límite distinto de 10.000 y tampoco informan truncamiento.

Propuesta: filtros, orden y paginación en servidor; respuesta con total y cursor o página; exportación con los mismos criterios. Mostrar “200 de 5.492” y advertir cualquier límite. Aceptación: buscar un evento fuera de los primeros 200 debe encontrarlo.

### 4. P1 — CSV con contenido externo sin protección contra fórmulas

Evidencia: `api/Program.cs:367–375`, `frontend/src/app/pages/resource.component.ts:333–338`.

Ambos exportadores escapan comillas, pero conservan prefijos interpretables como fórmulas en hojas de cálculo. Los títulos de eventos pueden provenir de fuentes no confiables. Es un riesgo al abrir el archivo con Excel/Calc; no se ejecutaron fórmulas durante la revisión.

Propuesta: definir una exportación para lectura humana que fuerce texto de forma probada en los programas objetivo; conservar JSON para intercambio fiel. Documentar diferencias y probar prefijos, separadores y saltos de línea. OWASP explica el riesgo y las limitaciones de mitigación entre aplicaciones: [CSV Injection](https://community.owasp.org/attacks/CSV_Injection).

### 5. P1 — El lector de logs puede descartar evidencia atrasada

Evidencia: `api/IntegrationWorker.cs:107–110`.

Si hay más de 8 MiB pendientes, el offset salta al final menos 8 MiB. Los bytes anteriores quedan omitidos y el checkpoint avanza después. No hay aviso explícito del volumen perdido; el salto puede comenzar en mitad de una línea. Es una consecuencia del algoritmo, no una pérdida medida durante esta revisión.

Propuesta: leer lotes desde el checkpoint y continuar en ciclos posteriores; informar atraso, bytes/eventos descartados y errores de parseo. Distinguir incorporación inicial de recuperación de una interrupción. Probar rotación, líneas parciales y atraso superior a 8 MiB.

### 6. P1 — Cierre de sesión y consultas pendientes requieren robustez

Evidencia: `frontend/src/app/core/auth.service.ts` (`logout`), `frontend/src/app/pages/resource.component.ts:183–232`.

- Logout limpia el estado local y navega inmediatamente; ignora errores del servidor. Si falla, la cookie HttpOnly puede seguir válida y la sesión reaparecer al recargar. El servidor además audita antes de ejecutar SignOut, por lo que una falla de base puede impedirlo.
- La vista genérica reutilizada no cancela la solicitud anterior al cambiar de módulo. Si la consulta A sigue pendiente, la consulta B se omite por `refreshing` y A puede poblar la tabla bajo la configuración B. Identificado por análisis de flujo; pendiente de reproducción en navegador.

Propuesta: confirmar el resultado de logout y hacer visible cualquier fallo; garantizar la invalidación de sesión con la política definida. En navegación usar cancelación con `switchMap` o vincular la respuesta al recurso que la originó; cancelar al destruir. Añadir tratamiento común de 401, 403, 429 y fallos de red.

### 7. P2 — Filtros que persisten entre módulos y estados vacíos ambiguos

Evidencia: `frontend/src/app/pages/resource.component.ts:49–53,183–194,236–243`.

La severidad se ofrece también en usuarios, integraciones y configuración, cuyos registros no tienen ese atributo. Búsqueda y severidad persisten al cambiar de módulo; una selección anterior puede vaciar otro módulo. Faltan severidades informativa y desconocida. “Sin registros” no distingue carga inicial, ausencia de datos y filtros sin coincidencias.

Propuesta: filtros específicos por módulo, botón “Limpiar filtros” y estado explícito “No hay coincidencias”. Conservar filtros por vista solo de forma intencional, preferiblemente en la URL.

### 8. P2 — Reportes con periodo y contenido inconsistentes

Evidencia: `frontend/src/app/pages/reports.component.ts`, `api/Program.cs:316–329`.

El reporte de activos muestra Desde/Hasta, pero su consulta ignora esos parámetros. Las descripciones prometen resolución/tiempos y filtros por fuente/activo que la consulta o los controles actuales no ofrecen. `datetime-local` se envía sin zona horaria y no se valida que Desde sea anterior a Hasta.

Propuesta: definir el significado del periodo para cada reporte; convertir la selección a ISO con offset/UTC; validar rangos en cliente y servidor; incluir zona, filtros, cantidad y límites en la descarga. Mostrar vista previa antes de exportar.

### 9. P2 — Configuración visible que no configura servicios

Evidencia: `api/Program.cs:249–258,275–276`; búsqueda de usos de `app_setting` en el código.

La tabla permite guardar claves arbitrarias, pero no hay consumidores que apliquen esos valores a retención, ingestión o alertas. La instancia local no contiene ajustes. Ollama usa variables de entorno para generar análisis; editar su registro de integración no necesariamente cambia el endpoint/modelo utilizado para generar.

Propuesta: un catálogo de ajustes implementados, con tipo, rango, descripción, valor efectivo y origen. Exponer como solo lectura los parámetros gestionados por el host. Retirar promesas de configuración aún no conectadas a comportamiento real.

### 10. P2 — Correlación con resultados y actualizaciones difíciles de interpretar

Evidencia: `api/IntegrationWorker.cs:502,615–640`, `api/Program.cs` (PUT de incidentes), `database/009_expanded_incident_rules.sql`.

El motor limita a 5.000 eventos por regla/ventana. Puede sesgar detecciones en alto volumen. Una evidencia que sigue dentro de la ventana vuelve a evaluarse; si el incidente se resuelve o cierra, `createNew` permite abrir otro con la misma evidencia. La correlación y las ediciones manuales actualizan `last_seen` con la hora de proceso, mezclando evidencia nueva con actividad administrativa. Además, la migración 009 sobrescribe definiciones de reglas existentes en cada actualización, aunque conserve enabled.

Propuesta: progreso de evaluación persistente y deduplicación por evidencia; separar `lastEventAt` y `updatedAt`; probar cierre sin evidencia nueva. Versionar plantillas y mostrar conflictos con personalizaciones. Hacer visible cualquier límite de procesamiento.

## Propuesta para que la app sea más amigable y comprensible

### Prioridad de producto: responder tres preguntas al entrar

1. **¿Qué necesita atención?** Incidentes abiertos ordenados por prioridad, responsable y tiempo sin atender, con acceso directo al caso.
2. **¿Puedo confiar en lo que veo?** Datos actualizados hace X, fuentes retrasadas y recolección activa/pausada. Distinguir ausencia de alertas de ausencia de recepción.
3. **¿Cuál es el siguiente paso?** Revisar caso, investigar activo o reparar fuente, según el contexto.

Mantener los números actuales, pero hacerlos enlaces a listas con los filtros correspondientes. El rótulo global “Últimas 24 horas” debe delimitar qué tarjetas usan realmente ese periodo: incidentes abiertos e inventario son existencias actuales.

### Cambios por experiencia

| Área | Propuesta concreta | Resultado esperado |
|---|---|---|
| Navegación | Agrupar en Monitoreo, Investigación y Administración; usar “Fuentes de datos” y “Reglas de detección” con explicación de términos. Breadcrumb con página actual. | Un usuario nuevo entiende dónde ir. |
| Formularios | Sustituir JSON por campos etiquetados y validación inmediata; opciones avanzadas separadas. Usuario: nombre, rol explicado, estado y contraseña en campo protegido. | Crear o editar sin conocer el contrato API. |
| Detalles | Panel lateral con resumen legible, relaciones, fechas y acciones; JSON original en sección avanzada. Añadir endpoints de detalle: el botón actual solo muestra el registro resumido ya descargado. | Investigar sin interpretar UUID y JSON. |
| Incidentes | Línea de tiempo, eventos asociados, activo, responsable, comentarios, resolución y acciones “Investigar”, “Contener”, “Resolver”, “Cerrar”. | El caso tiene un flujo de trabajo reconocible. |
| Eventos | Periodo, severidad, fuente, activo y categoría; acceso a evidencia normalizada/original y al incidente relacionado. | Encontrar y entender la evidencia. |
| Activos | Ficha con identidad, procedencia, criticidad traducida, última observación e incidentes/eventos relacionados. | Distinguir equipos monitorizados de direcciones observadas. |
| Integraciones | Tarjetas con estado actual, última lectura exitosa, último evento, inventario y “Probar conexión”; diagnóstico con acción sugerida según rol. | Saber qué falla y cómo abordarlo. |
| Reglas | Plantillas compatibles, explicación “Si ocurre X durante Y, crear Z”, validación y simulación con evidencia. | Comprender la detección antes de activarla. |
| IA | Resumen legible también para análisis históricos, enlaces a evidencia y decisión del analista; estado de ejecución persistente. | Revisar y reutilizar análisis, sin tratar confianza del modelo como probabilidad validada. |
| Reportes | “Descargar para hoja de cálculo (CSV)” y “Descargar datos (JSON)”, filtros y vista previa. | Elegir formato y saber qué se exportará. |
| Mensajes | Errores orientados a la tarea, con “Reintentar”; detalles técnicos desplegables. Confirmación de guardado y prevención de envíos duplicados. | Recuperarse de un fallo sin conocer endpoints o RBAC. |

Ejemplos de textos propuestos:

- “Datos sin actualizar: la recolección está pausada en este entorno de desarrollo.”
- “No hay coincidencias con estos filtros. Limpiar filtros.”
- “No pudimos guardar el activo. La dirección IP no es válida.”
- “Cerrar incidente” en lugar de “Eliminar”: DELETE de incidentes actualmente cambia el estado a cerrado.
- “Sin eventos recientes” acompañado del estado de recepción, evitando interpretar cero alertas como ausencia de amenazas.

### Accesibilidad, legibilidad y móvil

- Los estilos actuales usan 9–12 px para muchos textos y acciones; aumentar la lectura habitual a 14–16 px, mejorar contraste y jerarquía. Verificar contraste con medición y pruebas visuales; no se certificó WCAG en esta revisión.
- Los modales carecen de semántica de diálogo y manejo explícito de foco/Escape. Implementar diálogo accesible, foco contenido y retorno al control de origen; anunciar resultados/errores. Referencia: [W3C, patrón de diálogo modal](https://www.w3.org/WAI/ARIA/apg/patterns/dialog-modal/).
- El parche móvil oculta la barra y agrega un botón, pero conserva el ancho de 62 px del breakpoint anterior mientras vuelve a mostrar textos de navegación. Es probable que se desborden o queden ilegibles; verificar visualmente y usar un cajón de ancho suficiente, con cierre y navegación por teclado.
- Hacer las tablas adaptables: columnas prioritarias, detalle por fila, encabezado persistente y desplazamiento evidente. Ampliar blancos de interacción; los botones de icono actuales miden 27×27 px.
- Completar traducciones de criticidad, rol, procesamiento, campos y estados de selectores IA. Retirar el host/IP y el indicador fijo “API protegida” del pie; mostrar entorno y conectividad realmente medidos.

## Mejoras de ingeniería y operación

- Separar componentes específicos del gran recurso genérico; usar DTO tipados y mapeos explícitos entre API y formularios. Mantener compartidas tabla, filtros y diálogo. Esto reduce errores como `rule_json`/`ruleJson`.
- Añadir pruebas de integración para permisos admin/viewer, CSRF, caducidad/logout, creación y edición de reglas, filtros completos, exportación y correlación sin duplicados. Actualmente no hay suite ni script de pruebas frontend declarados en package.json ni proyecto de pruebas .NET en el árbol revisado.
- Manejar validaciones y errores de base con respuestas consistentes en español (conflicto, IP inválida, referencia inexistente), identificador de diagnóstico y registro interno. Varias escrituras y su auditoría no comparten transacción; una falla de auditoría puede dejar una operación aplicada aunque el cliente reciba error.
- Revisar las alertas npm del entorno de desarrollo mediante actualización controlada y build/regresión. Evitar aplicar una migración mayor automática solo para hacer desaparecer audit. La ausencia de alertas en producción no cubre fallos propios del código.
- Recolección con métricas de retraso, errores, latido, volumen por fuente y límites; supervisión del trabajador independiente de `/health` y de los estados almacenados.
- Liberar la conexión PostgreSQL mientras Ollama genera; limitar concurrencia y considerar trabajos en cola con progreso/consulta de estado. Ahora una generación puede ocupar una conexión durante varios minutos.
- Formalizar retención y crecimiento de raw_event/normalized_event, particionamiento cuando el volumen lo requiera y respaldo con restauración ensayada.
- Revisar despliegue: builds reproducibles con lockfile, publicación atómica, verificación antes de sustituir artefactos y rollback probado. El actualizador migra/reinicia API antes de compilar frontend, y reaplica migraciones desde ambos scripts.
- Actualizar documentación: comentarios de migraciones que aún dicen “adaptador pendiente”, doble entrada 007 en README y explicación de qué parámetros de reglas/conectores son efectivos.

## Secuencia recomendada y criterios de aceptación

| Etapa | Entrega | Cómo verificarla |
|---|---|---|
| 1 — Fiabilidad | Arreglar JSONB y contrato de reglas, estado caducado/colector pausado, filtros completos, sesión y exportación segura. | Crear/editar regla; buscar un evento más antiguo que los primeros 200; pausar colector y ver estado correcto; comprobar logout y permisos; validar archivos exportados. |
| 2 — Claridad | Formularios guiados, detalles de incidente/activo/evento, traducciones, estados de carga/vacío/error y menú móvil accesible. | Una persona nueva crea un activo y atiende un incidente sin editar JSON ni consultar documentación técnica; pruebas en móvil y teclado. |
| 3 — Investigación | Dashboard accionable, línea de tiempo, relaciones, reportes coherentes y revisión de IA. | Desde un incidente se llega a evidencia, activo, regla y análisis; las descargas coinciden con los filtros y la zona indicada. |
| 4 — Operación | Robustecer ingesta/correlación, pruebas automatizadas, métricas, retención, respaldo y despliegue recuperable. | Rotación y atraso sin pérdida silenciosa; sin reapertura por evidencia ya tratada; CI y restauración de una base de prueba. |

La mejora de mayor impacto para comprensión es reemplazar el editor JSON y el detalle crudo por formularios y fichas orientados a tareas. La mejora previa más urgente es que los estados, filtros y reglas reflejen fielmente lo que la plataforma está haciendo.

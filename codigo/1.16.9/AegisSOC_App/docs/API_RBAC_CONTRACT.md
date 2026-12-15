# Contrato de API y autorización requerido

## Estado

El proyecto `api/` implementa el contrato base en ASP.NET Core 10. El instalador del paquete sustituye el scaffold anterior de `20-api-dotnet.sh`, aplica la migración y crea el servicio. La integración real de las fuentes (Suricata, Wazuh, Checkmk y VMware) y la correlación automática siguen siendo adaptadores/fases posteriores; sus pantallas de configuración no afirman que esos conectores estén terminados. La generación de análisis Ollama está implementada: recibe el UUID de un incidente, consulta eventos vinculados, invoca Ollama local y almacena la salida junto con los IDs de evidencia. Al crear incidentes, `eventIds` opcional enlaza eventos existentes como evidencia para análisis posteriores.

## Autenticación

- `POST /api/v1/auth/login` recibe `{ "username": "…", "password": "…" }`, verifica PBKDF2-HMAC-SHA256 con salt aleatorio (600 000 iteraciones), límites de intentos y estado de cuenta; devuelve `{ "user": {"id":"…","username":"…","displayName":"…","role":"admin|operator|viewer"}, "expiresAt":"…" }`.
- La sesión se entrega en cookie `HttpOnly; Secure; SameSite=Strict; Path=/api/v1;` con duración limitada. Nunca devolver la contraseña, hash ni secreto de sesión al Angular. En esta versión la interfaz conserva en `sessionStorage` únicamente metadatos de presentación, y revalida la identidad/rol con `/auth/me` al navegar.
- `GET /api/v1/auth/me` devuelve el objeto de sesión descrito arriba; `POST /api/v1/auth/logout` revoca y expira la cookie.
- La versión de sesión de la cuenta se valida en cada petición; cambios administrativos de cuenta incrementan esa versión y revocan las cookies previas. Configurar Data Protection de ASP.NET Core con clave persistente accesible solo por el servicio. Proteger operaciones con cookie frente a CSRF mediante SameSite y token anti-CSRF en mutaciones.
- Bootstrap: crear la primera cuenta administradora por comando de consola local que solicite contraseña interactiva. No habilitar un endpoint público de bootstrap ni una contraseña predeterminada.

## Matriz de permisos

| Operación | Administrador | Operador SOC | Solo lectura |
|---|---|---|---|
| Dashboard, eventos, activos, incidentes y análisis existentes | Toda la instalación | Sede asignada | Sede asignada |
| Reconocer y clasificar alertas | Sí | Sede asignada | — |
| Crear, editar, asignar y cerrar casos | Sí | Casos no críticos de su sede | — |
| Comentar y vincular eventos como evidencia | Sí | Sede asignada | — |
| Generar reportes CSV, JSON o PDF | Sí | Sede asignada | — |
| Consultar y exportar auditoría | Toda la instalación | Sus acciones en la sede asignada | — |
| Administrar usuarios, activos, integraciones, reglas y configuración | Sí | — | — |
| Generar análisis de IA | Sí | Evidencia de su sede | — |
| Revisar o renombrar análisis de IA | Sí | — | — |

La API devuelve `401` sin sesión válida y `403` cuando el rol no permite la operación. Un registro fuera de alcance se trata como inexistente. Las acciones de revisión de alertas, casos y exportación dejan una entrada de auditoría. Cerrar un caso cambia su estado a `closed` y conserva sus evidencias. La severidad asignada por el analista se guarda por separado de la severidad original y no altera la correlación.

## Alcance de organizaciones y sedes

La migración `014_soc_operator.sql` se aplica con PostgreSQL como administrador, igual que los scripts de instalación. Reutiliza `organization`, `site` y `asset.site_id` del esquema inicial. El Administrador abarca toda la instalación. Cada cuenta operativa o de lectura tiene una sede, que determina su organización. En una instalación sin sedes se conserva el alcance único anterior.

Crea las organizaciones y sedes con los mecanismos de administración de PostgreSQL. Al registrar la primera sede, las cuentas no administradoras requieren asignación. En **Usuarios y roles**, asigna la sede a cada cuenta. En **Activos**, asigna la sede a cada activo. Los cambios de alcance invalidan las sesiones de la cuenta. Conserva las claves de activo únicas en toda la instalación para que la evidencia se asocie al activo correcto.

PostgreSQL aplica políticas por fila en las conexiones operativas con sede. Los eventos heredan la sede de su activo. Los incidentes se atribuyen por sede explícita, activo o evidencia vinculada. Los registros sin atribución y los casos con evidencia de distintas sedes quedan disponibles para administración. Los indicadores globales de integraciones se reservan en instalaciones con sedes. La auditoría personal se vincula al UUID de la cuenta y su sede al momento de la acción.

## Rutas operativas

- `PUT /api/v1/events/{id}/triage` acepta `acknowledge: true`, `severity` o ambos. Requiere Operador SOC o Administrador.
- `POST /api/v1/incidents/{id}/evidence` agrega eventos existentes con `{ "eventIds": [...] }`. Repetir el vínculo no duplica la evidencia. El mismo campo puede usarse al crear el caso.
- `GET /api/v1/browse/incidents?status=investigating&statusCounts=true` cuenta los estados con los demás filtros de la lista. La interfaz abre En investigación por defecto.
- `GET /api/v1/browse/audit` y `GET /api/v1/exports/audit` aplican automáticamente el alcance personal del Operador SOC. `GET /api/v1/admin/audit` exige Administrador.
- `GET /api/v1/admin/sites` entrega las sedes para asignarlas a cuentas y activos. Las mutaciones administrativas aceptan `siteId`.
- `GET /api/v1/browse/{resource}`, `GET /api/v1/reports/{resource}` y `GET /api/v1/exports/{resource}` aceptan `fromDate` y `toDate` como `yyyy-MM-dd` con `timezone` IANA. El límite superior excluye el primer instante del día siguiente a Hasta. Las marcas de tiempo `from` y `to` con offset siguen disponibles para los clientes existentes.

## Tratamiento de secretos

La API debe redactar contraseñas, API keys, cookies, tokens y claves privadas antes de enviar integraciones al frontend o escribirlas en la bitácora. `secret_ref` apunta a un secreto administrado en el host con permisos restringidos o a un almacén de secretos; nunca debe contener el secreto en claro en `config`/`jsonb`. La configuración de integraciones requiere el rol `admin`.

## Contrato mínimo de objetos para las tablas

- Evento: `id, occurredAt, source, assetKey, category, severity, title, processingStatus`.
- Incidente: `id, incidentNumber, title, severity, status, assetKey, assignedTo, firstSeen, lastSeen`.
- Activo: `id, assetKey, hostname, ipAddress, assetType, criticality, lastSeen`.
- Integración: `id, name, type, enabled, health, lastSync, endpoint` (sin secretos).
- Regla: `id, ruleKey, name, enabled, version, updatedAt`.
- Usuario: `id, username, displayName, role, enabled, lastLoginAt` (nunca `password_hash`).

La migración `database/002_security_and_admin.sql` agrega tablas de cuenta, configuración e integración. Antes de aplicarla, respaldar la base. Debe complementarse con consultas parametrizadas, hashing de contraseñas en la API y migraciones versionadas.


## Contrato de navegación y exportación (migración 010)

- `GET /api/v1/browse/{resource}`: `{items,total,page,pageSize}`. Recursos: events, incidents, assets, integrations, rules, ai; users/settings/integrations/rules requieren admin, audit admite al operador con alcance personal. Filtros `search`, `source`, `severity`, `status` (incluye active), `asset`, `from`, `to`; orden `sort`, `direction`. Página máxima de 200 filas. Las fechas deben incluir offset o Z. El periodo de incidentes/activos usa última evidencia; eventos usa occurredAt y auditoría/IA createdAt.
- `GET /api/v1/details/{resource}/{id}`: ficha y relaciones autorizadas. Detalles de eventos incluyen evidencia original/normalizada. Detalle de caso limita a 200 eventos y devuelve eventCount; activos muestran hasta 100 recientes.
- Las exportaciones aceptan `recordFrom` y `recordTo` juntos como posiciones enteras inclusivas, desde 1, sobre los resultados filtrados y ordenados. Cada intervalo puede incluir hasta 5.000 registros. La ruta `/api/v1/reports/{kind}/range` exige ambos límites. Las exportaciones sin intervalo incluyen hasta 5.000 registros. Cada descarga consulta los datos disponibles en ese momento.
- `GET /api/v1/exports/{resource}?format=csv|json|pdf`: mismos filtros de browse. Cabeceras X-Total-Count, X-Export-Count, X-Export-Truncated; hasta 5.000 filas. JSON envuelve datos en `{metadata,items}`. PDF incluye filtros, zona, conteos y paginación. CSV escapa delimitadores y antepone tab a prefijos de fórmulas; JSON preserva valores originales.
- `/api/v1/reports/{kind}` comparte ese contrato y formatos. Este es un cambio del JSON anterior, que devolvía solo un arreglo.
- `GET /api/v1/rule-templates` y `POST /api/v1/rules/simulate`: catálogo y simulación sin crear incidentes (simular requiere admin). ruleJson usa templateKey, sources, windowSeconds, threshold, deduplicateSeconds e incident. No se aceptan match/groupBy editables ni plantillas desconocidas. Se puede crear otra regla con clave única a partir de una plantilla compatible.
- `POST /api/v1/incidents/{id}/comments`: comentario auditado. `PUT /api/v1/ai/analyses/{id}/review`: decision accepted/rejected/edited y comment. Los comentarios requieren operador o administrador y la revisión de IA requiere administrador.
- `POST /api/v1/integrations/{id}/test`: prueba de lectura de fuente, sin respuesta activa sobre los equipos, admin.
- `POST /api/v1/ai/analyses/generate`: administrador u operador (evidencia de su sede), devuelve 202 con ID de trabajo; `GET /api/v1/ai/jobs/{id}` entrega queued/running/completed/failed y resultado/error. La cola admite hasta 32 pendientes y usa leases recuperables e idempotencia por trabajo.
- Configuración efectiva es de solo lectura. POST/PUT/DELETE de parámetros arbitrarios responden 400 y explican dónde se administran.

Las operaciones mutables conservan CSRF y auditoría. El logout invalida la versión de sesión del usuario, por lo que cierra también otras sesiones de esa cuenta. La cookie del navegador se elimina aunque falle la escritura de auditoría; una revocación no persistida durante una falla de PostgreSQL queda registrada como error interno.

### Auditoría de conexiones y filtro por usuario

La migración `015_ai_operator_audit_connections.sql` agrega `local_ip`, `external_ip` y `external_ip_source`. Se registran para las acciones HTTP, incluidos login/logout, intentos fallidos de cuentas conocidas, cambios y exportaciones. Los registros históricos y trabajos internos sin conexión conservan IP nula. La IP local corresponde al origen privado observado, tras procesar cabeceras únicamente desde proxies de confianza. La IP externa observada tiene prioridad (`connection`). Cuando el origen es privado, la consola consulta `https://api64.ipify.org?format=json` sin credenciales ni referente y envía `X-Client-Public-IP`; se almacena como `client`, dato reportado que no prueba identidad. No se usa para autorización. Consulta con espera máxima de 1,5 segundos y caché de 5 minutos; una falla no impide operar. La IP es la salida del navegador (puede corresponder a una VPN/proxy), no necesariamente la salida del servidor SOC. Las IP inaccesibles se muestran como No disponible.

`GET /api/v1/admin/audit/users` lista los actores registrados, incluidos usuarios eliminados y procesos internos; requiere administrador. `actor` filtra por nombre exacto en browse, reportes y exportaciones de auditoría. El alcance personal del operador se aplica además del filtro y no puede ampliarse con él.

Los trabajos de IA guardan sede y versión de la cuenta solicitante. Se valida el acceso antes de encolar, al leer evidencia y antes de guardar. Los operadores solo consultan sus trabajos de la misma sede y versión; la lectura de resultados completados vuelve a comprobar la visibilidad del análisis. Los cambios de sede/credenciales y la desactivación invalidan trabajos pendientes de la cuenta. Las revisiones y cambios de nombre siguen reservados al administrador.

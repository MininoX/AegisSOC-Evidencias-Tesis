# Monitoreo, activos y Suricata — 3 de noviembre de 2026

Cambios aplicados exclusivamente a la copia de desarrollo y PostgreSQL local. Los servicios de producción se consultaron para leer sus datos; no se modificó su configuración.

## Actualización manual

Monitoreo y todas las vistas de recursos utilizan `RefreshRequest`: un clic cancela la consulta anterior e inicia una nueva; las consultas de temporizador/foco no interrumpen una solicitud pendiente. El botón permanece disponible, muestra «Actualizando…» y la última respuesta correcta se conserva ante errores. Las peticiones caducan a los 20 segundos y se cancelan al abandonar la vista. La actualización manual también renueva las opciones de fuentes de datos. Reportes incorpora el mismo límite de espera en la vista previa.

Los botones consultan la API; los colectores continúan trabajando con su propio ciclo de 15 segundos. No se fuerza una recolección remota con cada clic.

## Activos

Se retiraron la columna, el filtro y la entrada de criticidad del formulario, detalle y reportes de inventario. Se mantiene el dato interno para compatibilidad. Los enlaces antiguos con severidad no ocultan activos.

Checkmk ahora solicita `address`; VMware consulta `guest/identity` para las VMs encendidas. El hostname comunicado por VMware también permite completar la IP de un activo existente con ese mismo identificador. No se deducen direcciones a partir del nombre de la VM. La API presenta las IP sin máscara de host y la interfaz distingue «No informada por la fuente» de una dirección conocida.

Se verificaron direcciones en seis activos de inventario. Las VMs apagadas o sin datos de VMware Tools pueden seguir sin IP.

## Eventos de red

El archivo real contiene alertas Suricata fast/syslog (`suricata[PID]: ... {TCP} ...`), además de filterlog. Antes, las llaves del protocolo se trataban como JSON inválido y el marcador de filterlog con PID no se reconocía.

El lector acepta esos dos formatos y conserva EVE JSON. Extrae firma, prioridad, protocolo y extremos de conexión; interpreta la fecha histórica en America/Santiago y utiliza referencias estables para evitar duplicados. No interpreta los avisos de mantenimiento de Suricata como alertas de seguridad. Las IP de las direcciones observadas también se guardan en Activos.

Se eliminó la restricción accidental de 24 horas del listado general, detalle y exportación de Eventos; el resumen diario de Monitoreo conserva su periodo de 24 horas. Se agregó filtro por tipo y campos de conexión legibles en el detalle. El botón dedicado «Alertas de Suricata» se retiró a petición del usuario. CSV, JSON y PDF respetan el filtro por tipo. La migración `011_event_source_reference.sql` acelera la comprobación de duplicados durante la importación y recuperación.

Antes de reiniciar únicamente el checkpoint de pfSense/Suricata se guardó un respaldo en `/home/minino/.local/state/aegissoc/checkpoints/2026-11-03-refresh-suricata/`. Se recuperaron 479 alertas únicas desde 568 líneas y más de 41.000 registros de firewall. Luego se verificó ingreso de alertas nuevas: 482 alertas almacenadas al cierre de la comprobación, sin referencias duplicadas y sin backlog de red. El contador histórico de 568 errores de formato se conserva y la interfaz lo identifica como acumulado; no aumentó tras la corrección.

## Validación

- Compilación API sin advertencias ni errores; compilación Angular de producción correcta.
- 35 comprobaciones de backend, incluidos formatos reales, zona horaria, IPv6 y compatibilidad con EVE.
- 7 comprobaciones de actualización: reemplazo manual, protección frente al temporizador, timeout, reintento y cancelación.
- 62 verificaciones de integración en bases desechables: filtros, exportaciones, permisos, transacciones, correlación, retención, IA y restauración.
- API `/health` correcta, frontend HTTP 200 y las cinco fuentes operativas después del reinicio.
- No se pudo realizar inspección visual: Computer Use sigue devolviendo `The browser access host is unavailable`.

# Despliegue y reversión de AegisSOC en CentOS

Destino existente: `minino@192.168.254.5`, CentOS Stream 10 x86_64. Los scripts requieren sudo y la instalación nativa operativa, con PostgreSQL `aegissoc` en la propia VM, API en `/home/aegissoc/publish` y web en `/usr/share/nginx/aegissoc`.

## Publicación actual: AegisSOC v1.16.8

Publicación `20261108T175343Z-182409e7e17b`, commit `182409e7e17b4d8848802218053abab759029eef`, SHA-256 `8faccebc7f79e205303c96394388fba5308ff305f17e6f5070ab68e8de122792`. Respaldo y reversión: `/home/aegissoc/backups/deploy-20261108T175343Z-182409e7e17b`. No hay migraciones nuevas; se activó con `AEGISSOC_MIGRATION_FROM=17`.

La adquisición nativa y el refresco Angular usan un segundo; Ollama conserva 30 s. Los filtros de activo/fuente/categoría/severidad/estado usan columnas conocidas en vez de serializar filas completas a JSON, conservando parámetros SQL y alcance. Véase [medición real y resultados](validation/VISIBILIDAD_NAVEGADOR_2026-11-08.md). Pasaron 244 comprobaciones de integración, 50 de backend, siete de refresco, compilación de API/Angular y las verificaciones de IP pública previas de esta interfaz.

## Historial: AegisSOC v1.16.6

La revisión .6 limita `CHECKMK_SECURITY_DOWNTIME` al periodo de caída observado para el mismo host y servicio. Evita asociar actividad posterior a su recuperación y respeta `match.securityAlertWithinSeconds`, conservando alertas tardías cuyo momento real pertenece al periodo válido. No añade migraciones; con la migración 016 aplicada se activa con `AEGISSOC_MIGRATION_FROM=17`. La corrección incluye cinco regresiones específicas y 240 comprobaciones de integración aprobadas.

Publicación histórica verificada: `20261108T165935Z-8e6ec49b0551`. Respaldo privado: `/home/aegissoc/backups/deploy-20261108T165935Z-8e6ec49b0551`. Se conservan los incidentes anteriores para revisión; el cambio no elimina relaciones históricas.

### Cambios incorporados en v1.16.5

La revisión .5 separa los ciclos de ingesta y correlación, reduce los intervalos predeterminados y corrige identidad y semántica de correlación. No añade migraciones; con la migración 016 aplicada se activa con `AEGISSOC_MIGRATION_FROM=17`. Consulta [objetivos, mediciones y publicación del 8 de noviembre](OBJETIVOS_TESIS_2026-11-08.md). El paquete activado es `20261108T072632Z-fc97ef573638`.

### Cambios incorporados en v1.16.4

La revisión .4 muestra un reloj y la fecha en el pie del menú y usa horas en formato de 24 horas. Si el servidor ya tiene la revisión .3 y la migración 016, se puede activar con `AEGISSOC_MIGRATION_FROM=17` para omitir las migraciones ya aplicadas.

### Cambios incorporados en v1.16.3

La versión incorpora las migraciones 013–016, que agregan títulos de análisis, el rol Operador SOC y el alcance por sede, auditoría de conexiones y cancelación de análisis. La revisión .3 incluye la vista previa desde las fichas, las pestañas Analizados y la corrección de enlaces a Integraciones según el rol. Los reportes incluyen fechas, filtros por fuente y activo, y un intervalo de hasta 5.000 registros por descarga.

El paquete no contiene bases de desarrollo, credenciales ni configuración local.

## Crear el paquete desde desarrollo

Con los cambios confirmados en Git:

```bash
bash scripts/package-release.sh
```

En un commit etiquetado con una versión, usa esa etiqueta como identificador. Produce un `.tar.gz` y su `.sha256` en `~/.local/state/aegissoc/releases/`. La compilación usa NuGet en modo bloqueado, `npm ci` y Angular de producción. Se necesita el runtime ASP.NET Core 10 en CentOS; no hace falta instalar allí Node ni el SDK para activar este paquete.

## Transferir y activar

Sustituye `VERSION` por el identificador que muestra el generador:

```bash
scp ~/.local/state/aegissoc/releases/aegissoc-VERSION.tar.gz* minino@192.168.254.5:/var/tmp/
ssh minino@192.168.254.5
cd /var/tmp
sha256sum -c aegissoc-VERSION.tar.gz.sha256
sudo install -d -m 0755 /var/tmp/aegissoc-stage-VERSION
sudo tar -xzf aegissoc-VERSION.tar.gz -C /var/tmp/aegissoc-stage-VERSION
sudo env AEGISSOC_MIGRATION_FROM=13 bash /var/tmp/aegissoc-stage-VERSION/aegissoc-VERSION/activate.sh
```

La activación comprueba el paquete y el destino, prepara publicaciones versionadas, detiene brevemente solo la API, respalda PostgreSQL y la configuración, aplica las migraciones desde AEGISSOC_MIGRATION_FROM (013 para actualizar la instalación verificada con 002–012; 002 por defecto para instalaciones anteriores) y activa API/web. Conserva `app.env`, claves de sesión, credenciales de integraciones, configuración Nginx y el servicio systemd existentes. No instala, actualiza ni reinicia Wazuh, Checkmk, Ollama o PostgreSQL.

Conserva los checkpoints de los colectores. Solo si se necesita una recuperación histórica explícita, AEGISSOC_REPLAY_NETWORK=1 reinicia el checkpoint de pfSense/Suricata; las referencias estables evitan duplicados. La migración 012 incorpora la política y las sesiones persistidas en el servidor; los usuarios deberán iniciar sesión nuevamente.

Si falla la activación, intenta restaurar las publicaciones previas. No restaura automáticamente la base, para conservar la evidencia nueva y evitar pérdidas. La reversión de código conserva el esquema migrado. Si se activaron sedes o se asignó el rol Operador SOC, verifica los permisos antes de volver a una publicación anterior a la migración 014.

## Comprobaciones

```bash
sudo systemctl is-active aegissoc-api nginx
curl -fsS http://127.0.0.1:8080/health
curl --fail --cacert /etc/pki/tls/certs/aegissoc.test.crt \
  --resolve aegissoc.test:443:127.0.0.1 https://aegissoc.test/health
sudo journalctl -u aegissoc-api -n 60 --no-pager
sudo -u postgres psql -X -d aegissoc -c \
  "SELECT source,category,count(*),max(occurred_at) FROM normalized_event GROUP BY source,category ORDER BY source,category;"
```

En la consola: comprobar actualización manual, IP en Activos, filtros Fuente=pfSense/Suricata y Tipo=Alertas de seguridad, detalle de conexiones y descargas CSV/JSON/PDF. No debe aparecer el botón dedicado de Suricata. Recargar la página para obtener los nuevos archivos JavaScript.

## Volver al código anterior

El directorio de respaldo se imprime al completar la activación:

```bash
sudo bash /home/aegissoc/backups/deploy-VERSION/rollback.sh \
  /home/aegissoc/backups/deploy-VERSION
```

Conserva las migraciones y la evidencia recibida. Si existe app_session, revoca las sesiones antes de reactivar el código anterior; es necesario iniciar sesión otra vez. Las publicaciones previas y el dump no se eliminan. El respaldo contiene `database.dump`, el checkpoint de red, `app.env`, las claves de sesión y las configuraciones anteriores; es privado de root. Para restaurar datos completos, planificar una recuperación aparte y preservar primero los datos posteriores al respaldo.

La prueba previa recomendada es restaurar el dump en una base temporal, aplicar allí las migraciones y arrancar el candidato en otro puerto con colectores y retención deshabilitados. Nunca conectar la copia de desarrollo a la base productiva.

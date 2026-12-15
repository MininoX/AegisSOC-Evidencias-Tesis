# Instaladores y archivos necesarios

Los **21 scripts de shell históricos** están disponibles individualmente. Se comprobó que sus bytes son iguales en 1.16.8 y 1.16.9. La carpeta [codigo/1.16.9](./codigo/1.16.9) publica también todo el código de ese corte: API, interfaz, recursos, esquema, migraciones, pruebas, configuraciones y documentación. Los archivos completos de ambas versiones siguen disponibles en los paquetes de fuentes originales.

La entrada recomendada es [instalar.sh](./instalar.sh), siguiendo [MANUAL_INSTALACION.md](./MANUAL_INSTALACION.md): verifica los hashes, extrae la versión elegida y prepara las rutas necesarias. Los scripts históricos se conservan sin modificación y deben ejecutarse dentro de su árbol completo, con las etapas y requisitos del manual. Descargar un script aislado sirve para consultarlo; sus archivos relativos también son necesarios para ejecutarlo.

| Script individual | Ruta original |
|---|---|
| [configure-connectors.sh](./codigo/1.16.9/AegisSOC_App/configure-connectors.sh) | `AegisSOC_App/configure-connectors.sh` |
| [create-admin.sh](./codigo/1.16.9/AegisSOC_App/create-admin.sh) | `AegisSOC_App/create-admin.sh` |
| [activate.sh](./codigo/1.16.9/AegisSOC_App/deployment/activate.sh) | `AegisSOC_App/deployment/activate.sh` |
| [rollback.sh](./codigo/1.16.9/AegisSOC_App/deployment/rollback.sh) | `AegisSOC_App/deployment/rollback.sh` |
| [install-api.sh](./codigo/1.16.9/AegisSOC_App/install-api.sh) | `AegisSOC_App/install-api.sh` |
| [install-frontend.sh](./codigo/1.16.9/AegisSOC_App/install-frontend.sh) | `AegisSOC_App/install-frontend.sh` |
| [update.sh](./codigo/1.16.9/AegisSOC_App/update.sh) | `AegisSOC_App/update.sh` |
| [00-preparar-centos.sh](./codigo/1.16.9/scripts/00-preparar-centos.sh) | `scripts/00-preparar-centos.sh` |
| [10-postgresql.sh](./codigo/1.16.9/scripts/10-postgresql.sh) | `scripts/10-postgresql.sh` |
| [20-api-dotnet.sh](./codigo/1.16.9/scripts/20-api-dotnet.sh) | `scripts/20-api-dotnet.sh` |
| [25-certificado-tls.sh](./codigo/1.16.9/scripts/25-certificado-tls.sh) | `scripts/25-certificado-tls.sh` |
| [30-angular-nginx.sh](./codigo/1.16.9/scripts/30-angular-nginx.sh) | `scripts/30-angular-nginx.sh` |
| [40-wazuh.sh](./codigo/1.16.9/scripts/40-wazuh.sh) | `scripts/40-wazuh.sh` |
| [50-ollama.sh](./codigo/1.16.9/scripts/50-ollama.sh) | `scripts/50-ollama.sh` |
| [60-checkmk.sh](./codigo/1.16.9/scripts/60-checkmk.sh) | `scripts/60-checkmk.sh` |
| [70-suricata-rsyslog.sh](./codigo/1.16.9/scripts/70-suricata-rsyslog.sh) | `scripts/70-suricata-rsyslog.sh` |
| [80-backup.sh](./codigo/1.16.9/scripts/80-backup.sh) | `scripts/80-backup.sh` |
| [90-verificar.sh](./codigo/1.16.9/scripts/90-verificar.sh) | `scripts/90-verificar.sh` |
| [common.sh](./codigo/1.16.9/scripts/common.sh) | `scripts/common.sh` |
| [dev.sh](./codigo/1.16.9/scripts/dev.sh) | `scripts/dev.sh` |
| [package-release.sh](./codigo/1.16.9/scripts/package-release.sh) | `scripts/package-release.sh` |

## Archivos complementarios

- [Esquema inicial](./codigo/1.16.9/scripts/001_init.sql) y [migraciones 002–016](./codigo/1.16.9/AegisSOC_App/database).
- [Configuración compartida y topología](./codigo/1.16.9/scripts/common.sh) y [plantilla sin secretos](./app.env.example).
- [API y dependencias bloqueadas](./codigo/1.16.9/AegisSOC_App/api) y [frontend con package-lock.json](./codigo/1.16.9/AegisSOC_App/frontend).
- [Pruebas](./codigo/1.16.9/AegisSOC_App/tests), [procedimiento de CI histórico](./codigo/1.16.9/.github/workflows/checks.yml) e [instrumentación](./Instrumentacion-Laboratorio.zip).
- [Versiones y hashes de los paquetes originales](./VERSIONES.json), [inventario por archivo publicado](./CODIGO_PUBLICADO.json) y [SHA-256 de la entrega](./SHA256SUMS.txt).

## Dependencias externas y material no distribuido

El RPM de Checkmk, CentOS, pfSense/Suricata y ESXi/vCenter se obtienen de sus proveedores y se preparan según el manual y EXPERIMENTOS.md. Los instaladores generan localmente las unidades de servicio, configuración de Nginx, certificados y reglas correspondientes; sus instrucciones están en los scripts enlazados. Los secretos y certificados privados se crean o introducen localmente. Los paquetes externos descargados por los scripts no constituyen una imagen congelada del sistema.

La revisión de esta entrega verifica correspondencia con el commit, integridad, sintaxis y recálculo de evidencias. No representa una instalación nueva en CentOS ni una nueva ejecución física de los experimentos.

# Instalación de las versiones de tesis

El repositorio distribuye el código completo de los commits históricos, sus instaladores y migraciones, y los dos paquetes compilados originales. Las copias locales de desarrollo posteriores no forman parte de esos cortes.

Consulta [INSTALADORES.md](./INSTALADORES.md) para acceder a cada script por separado y al código completo navegable. Las fuentes comprimidas conservan los dos cortes originales.

## 1. Descargar y verificar

```sh
git clone https://github.com/MininoX/AegisSOC-Evidencias-Tesis.git
cd AegisSOC-Evidencias-Tesis
python3 verificar_entrega.py
```

Si no tienes Git, descarga Code > Download ZIP y descomprime. Requiere Python 3.10 o posterior. Los archivos SHA256SUMS.txt y VERSIONES.json contienen las huellas exactas; el verificador comprueba también el manifiesto interno de cada binario.

## 2. Preparar el laboratorio

Instalación nativa para una VM CentOS Stream 10 x86_64. El conjunto de scripts se escribió para el nombre aegissoc.test, colector 192.168.254.5 y LAN 192.168.254.0/24. Usa una VM de laboratorio con consola y recuperación disponibles. La preparación modifica el hostname, paquetes, cuentas, servicios y reglas de firewall. Si cambias la topología, adapta esas constantes de scripts/common.sh, el certificado, Nginx y los endpoints antes de instalar.

Dependencias: .NET 10, Node compatible con Angular 21, PostgreSQL local, Nginx y servicios nativos. El instalador comprueba Node 20.19+, 22.12+ o 24.x; el CI conservado usa 22.23.4. Las dependencias de aplicación están fijadas en package-lock.json y packages.lock.json. Los RPM del sistema y los instaladores remotos pueden cambiar: este conjunto no es una imagen de VM bit a bit. Si necesitas congelar el sistema completo, conserva los RPM e imágenes empleados en tu réplica.

## 3. Elegir versión y extraer fuentes

```sh
bash instalar.sh --version 1.16.9 --etapa fuentes
```

Las fuentes aparecen en .instalacion/1.16.9/AegisSOC-v1.16.9. Para la serie de disponibilidad/seguridad usa 1.16.8; para salida controlada, 1.16.9. Los commits y archivos se indican en VERSIONES.json. No mezcles familias como si correspondieran a un único corte.

## 4. Instalación nueva

Solo en la VM CentOS de laboratorio:

```sh
sudo bash instalar.sh --version 1.16.9 --etapa base
sudo bash instalar.sh --version 1.16.9 --etapa app
```

Base ejecuta 00-preparar-centos.sh, 10-postgresql.sh y 25-certificado-tls.sh. Solicita una contraseña nueva de base de datos y genera el esquema inicial. App copia el código de ese corte y prepara los recursos del frontend que la API incorpora antes de su primera compilación; después publica API, aplica todas las migraciones y compila Angular. create-admin.sh solicita el primer administrador de manera interactiva. No se distribuyen contraseñas.

Confía el certificado público de laboratorio en el cliente y resuelve 192.168.254.5 como aegissoc.test. La API 8080 y PostgreSQL 5432 permanecen en loopback; la interfaz usa Nginx HTTPS/443.

## 5. Herramientas y conectores

pfSense/Suricata y vCenter/ESXi son servicios externos que deben prepararse según EXPERIMENTOS.md. Los instaladores de Wazuh, Ollama, Checkmk y rsyslog se incluyen en scripts/ dentro de cada archivo de fuentes. Si deben instalarse en esta VM:

```sh
sudo CHECKMK_RPM=/ruta/check-mk-community-2.5.0p17-el10-38.x86_64.rpm bash instalar.sh --version 1.16.9 --etapa herramientas
sudo bash instalar.sh --version 1.16.9 --etapa conectores
```

El RPM Checkmk se obtiene del proveedor; no está embebido en el repositorio. Wazuh usa su asistente de la rama 4.14 y Ollama descarga el modelo qwen3:4b-instruct-2507-q4_K_M. Los secretos Checkmk/VMware se generan o introducen localmente; app.env.example solo muestra los nombres de parámetros. configure-connectors.sh verifica las dependencias y configura conectores/reglas; no sustituye el aprovisionamiento de pfSense ni de ESXi.

Los scripts históricos completos de instalación, configuración, backup, verificación y actualización están en cada archivo AegisSOC-v*-fuentes.tar.gz. Sus README históricos deben leerse según su fecha; prevalecen las rutas y scripts presentes en el corte y este índice de instalación.

## 6. Activar el binario histórico exacto

La compilación de fuentes puede variar por herramientas del sistema. Para desplegar el mismo paquete que se conservó el 8 de noviembre, sobre una instalación ya preparada y operativa:

```sh
sudo bash instalar.sh --version 1.16.9 --etapa activar-paquete
```

Se usa el activate.sh original del paquete verificado: respalda base/configuración/claves, aplica migraciones y activa API y web con verificación de salud. No ejecutes activate.sh como instalador inicial sobre una VM vacía. Incluye rollback.sh; su alcance de reversión y la continuidad integral deben probarse en el laboratorio, no se presumen por distribuir el script.

## 7. Comprobar

Comprueba https://aegissoc.test/health, inicio/cierre de sesión, perfiles y salud de conectores. Los comandos 90-verificar.sh, los tests y su CI están en las fuentes. Para compilar/verificar sin instalar servicios:

```sh
cd .instalacion/1.16.9/AegisSOC-v1.16.9
dotnet restore AegisSOC_App/tests/Checks.csproj --locked-mode
dotnet run --project AegisSOC_App/tests/Checks.csproj
cd AegisSOC_App/frontend
npm ci
npm run build
npm run test:refresh
npm run test:public-ip
```

La prueba integration.py requiere PostgreSQL local, una cuenta de aplicación y permisos de creación/borrado de bases temporales. Su prefijo es aegissoc_check_. No se ejecuta contra una base productiva; consulta su encabezado y el CI conservado antes de lanzarla.

Los registros históricos de compilación y 244 comprobaciones de integración por corte se adjuntan en Registros-Pruebas-Historicas.zip. Son resultados de noviembre, no una instalación nueva ni pruebas ejecutadas en tu infraestructura.

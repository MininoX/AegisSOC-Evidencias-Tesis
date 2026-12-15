# AegisSOC: código, instalación y evidencias de tesis

Entrega con fuentes completas de **1.16.8 y 1.16.9**, paquetes originales desplegados, instaladores, migraciones, scripts de pruebas e instrumentación, configuraciones documentadas, datos y hashes.

## Empezar

```sh
git clone https://github.com/MininoX/AegisSOC-Evidencias-Tesis.git
cd AegisSOC-Evidencias-Tesis
python3 verificar_entrega.py
python3 reproducir.py
```

El primer comando comprueba los archivos y los manifiestos internos de los paquetes. El segundo reproduce las métricas y ejecuta los tres verificadores originales sobre las capturas públicas seleccionadas. No instala servicios ni interviene equipos. Requiere Python 3.10+ y la zona IANA America/Santiago disponible en el sistema.

## Evidencias citadas, archivo por archivo

[Índice de archivos citados y enlaces directos](./EVIDENCIAS_CITADAS.md). Incluye los JSON, SQL, código, informes, PDF y registros históricos individualmente, además de los paquetes completos.

## Versiones completas

| Versión | Código fuente e instaladores | Paquete compilado original | Commit de la aplicación |
|---|---|---|---|
| 1.16.8 | [Fuentes](./AegisSOC-v1.16.8-fuentes.tar.gz) | [Paquete original](./aegissoc-20261108T175343Z-182409e7e17b.tar.gz) | 182409e7e17b4d8848802218053abab759029eef |
| 1.16.9 | [Fuentes](./AegisSOC-v1.16.9-fuentes.tar.gz) | [Paquete original](./aegissoc-20261108T230717Z-72ff2afb4c38.tar.gz) | 72ff2afb4c38b0392f11ca1a856462594783ea6b |

Cada archivo de fuentes conserva la estructura scripts/ y AegisSOC_App/: API .NET, interfaz Angular, recursos, lockfiles, esquema inicial, migraciones 002–016, pruebas, scripts de instalación/configuración/actualización, despliegue y rollback. Son archivos de los commits exactos, sin incluir cambios posteriores de desarrollo. Los binarios son los originales cuyo SHA-256 figura en el informe histórico.

## Instalar

[Todos los instaladores, archivo por archivo](./INSTALADORES.md). [Código completo navegable 1.16.9](./codigo/1.16.9). Los instaladores históricos de ambos cortes son idénticos.

[Manual de instalación](./MANUAL_INSTALACION.md). Selecciona una VM CentOS Stream 10 de laboratorio y una versión:

```sh
bash instalar.sh --version 1.16.9 --etapa fuentes
sudo bash instalar.sh --version 1.16.9 --etapa base
sudo bash instalar.sh --version 1.16.9 --etapa app
```

La instalación es por etapas y pide credenciales nuevas localmente. Las etapas herramientas y conectores, y la activación de un binario histórico, se explican en el manual. El RPM Checkmk se obtiene del proveedor. pfSense/Suricata y ESXi/vCenter requieren aprovisionamiento externo. No se entrega una VM ni se publican secretos.

## Reproducir experimentos

[Procedimiento y scripts por familia](./EXPERIMENTOS.md). [Instrumentación conservada](./Instrumentacion-Laboratorio.zip). [Capturas públicas compatibles con verificadores](./Capturas-Publicas-Verificables.zip). [Pruebas históricas por caso y compilación](./Registros-Pruebas-Historicas.zip).

Las capturas públicas conservan campos del oráculo, controles, tiempos y celdas DOM utilizados. Se omiten eventos ajenos y texto/celdas no usados; sus hashes nuevos y los hashes de origen se documentan dentro del ZIP. Los tres verificadores originales reproducen los mismos resultados numéricos que el archivo privado: véase [comprobación](./VERIFICACION_CAPTURAS.json). No se presentan como copias íntegras de los logs originales.

## Datos y configuración

- [Latencias por repetición](./Latencias_por_repeticion.csv), [conteos](./Conteos_series.csv) y [SUS anonimizado](./SUS_anonimizado.csv).
- [Datos, treinta repeticiones y protocolos previos](./AegisSOC-Evidencias-Tesis.zip).
- [Configuración del laboratorio](./CONFIGURACION.json), [plantilla de entorno](./app.env.example) y [versiones, dependencias y hashes de paquetes](./VERSIONES.json).
- [Procedencia del primer paquete](./PROCEDENCIA.json) y [manifiesto de ese paquete](./MANIFIESTO_DEL_PAQUETE.json).
- [SHA-256 de todos los archivos de esta entrega](./SHA256SUMS.txt).

## Alcance de la reproducción

Se distribuyen aplicación, instaladores, artefactos originales y material de verificación. Preparar otra ejecución física requiere el entorno y los permisos descritos. Las versiones de aplicación se congelan por commit y lockfiles; los paquetes del sistema, las imágenes de hipervisor y los instaladores externos no constituyen una imagen inmutable completa del laboratorio. La instalación en una VM CentOS nueva no se ejecutó durante esta preparación: se verificaron archivos, sintaxis y recálculos; los logs de build/integración adjuntos corresponden a noviembre.

Se conservan los límites de los resultados: familias en cortes distintos; mediana física de disponibilidad/salida indeterminada respecto de cinco segundos; 34 relaciones adicionales sin clasificación global; sin evaluación etiquetada de IA ni restauración integral con RTO/RPO. La disponibilidad pública del código no convierte esos pendientes en pruebas aprobadas.

## Cita

AegisSOC. (2026). *Código, instalación y evidencias de tesis* [Repositorio]. GitHub. https://github.com/MininoX/AegisSOC-Evidencias-Tesis

Para una entrega académica, cita el commit de este repositorio y los commits de aplicación de VERSIONES.json: identifican objetos diferentes.

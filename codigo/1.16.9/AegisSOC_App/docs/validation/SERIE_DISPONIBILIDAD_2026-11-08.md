# Serie de disponibilidad con sonda independiente

La serie comenzó el 8 de noviembre de 2026 a las **05:00:13**, America/Santiago. Se planifican diez ciclos de apagado/recuperación de `CentOS10_BASE`, realizados por el usuario desde vCenter. Los dos pilotos de calibración anteriores no se incluyen en esa muestra.

Se utiliza la versión 3 de `scripts/capture-lab-validation.py`, con captura privada continua `~/.local/state/aegissoc/validation/2026-11-08/availability-series-01.jsonl`. Cada muestra conserva la sonda ICMP independiente, VMware, host y servicio PING de Checkmk, eventos normalizados y vínculos de incidentes. La captura verifica persistencia, no renderizado en navegador.

Configuración mantenida: Checkmk host normal/reintento 1 s, tres paquetes y timeout ICMP 1 s; un intento máximo. El servicio PING conserva su intervalo de 60 s. AegisSOC conserva lectura cada 2 s y correlación cada 1 s. No se cambian parámetros dentro de la serie.

El oráculo previo requiere una señal de host DOWN y otra de VM apagada, con sus vínculos a `CHECKMK_HOST_DOWN` y `VMWARE_VM_POWERED_OFF`. Si el servicio PING cambia realmente a CRIT en Livestatus, se espera adicionalmente su vínculo a `CHECKMK_SERVICE_CRITICAL`. La recuperación debe producir señales UP/ON/OK según corresponda, sin un nuevo incidente de apagado. Los casos abiertos pueden recibir nueva evidencia sin duplicarse.

## Apagado de la repetición 1

La sonda confirmó pérdida sostenida de respuesta antes del apagado completo de VMware. Checkmk persistió el host DOWN a las **05:01:23,982**, VMware persistió OFF a las **05:01:27,717** y el servicio PING pasó a CRIT, con evento persistido a las **05:01:28,333**. Los tres eventos quedaron vinculados respectivamente a los incidentes **50, 49 y 51** conforme al oráculo condicional. No hubo reglas adicionales en el corte inspeccionado.

La instantánea y el cálculo con ventanas de incertidumbre se guardan como `availability-series-01-trial-01-shutdown-snapshot.jsonl` y `availability-series-01-trial-01-shutdown.json`, en el directorio privado local. La latencia del host se mide respecto de la pérdida de red; la de VMware respecto de su propia transición OFF. No se trata el apagado completo como inicio de la pérdida de conectividad del invitado. La cadencia del servicio PING sigue formando parte de su tiempo total de detección y no se elimina del informe.

## Recuperación y cierre de la repetición 1

El encendido quedó persistido por VMware a las **05:03:23,835**. El host Checkmk volvió a UP con evento persistido a las **05:03:37,974**. El servicio PING volvió a OK con evento persistido a las **05:04:26,341**, siguiendo su cadencia de 60 s. La sonda independiente confirmó respuesta y se esperó la recuperación de las tres señales antes de pedir otro apagado.

Se conservaron los tres vínculos esperados a los incidentes 49/50/51, sin incidentes adicionales durante la recuperación. La instantánea completa y su resumen están en `availability-series-01-trial-01-complete-snapshot.jsonl` y `availability-series-01-trial-01-recovery.json`. SHA-256: `fc95589ec1036586543edb00e30b818ecd8bad2ee8eed9497f1ec89912dc45bd`.

Estado al cerrar esa repetición: **1 de 10 ciclos completos**. El archivo privado `availability-series-01-progress.json` mantiene el contador y la marca a partir de la cual puede comenzar la siguiente repetición, sin cambiar la configuración. No se calcula aún una mediana de diez repeticiones ni se afirma cumplimiento del límite de cinco segundos.

## Apagado de la repetición 2

El host DOWN se persistió a las **05:06:05,968**, VMware OFF a las **05:06:07,720** y PING CRIT a las **05:06:28,338**. Los tres eventos se vincularon a las reglas previstas y a los casos abiertos 50/49/51; no se observaron vínculos de reglas adicionales en el corte. El intervalo de 60 s del servicio PING se mantuvo y su retraso se conserva en las métricas.

La instantánea y las ventanas de latencia se guardaron en `availability-series-01-trial-02-shutdown-snapshot.jsonl` y `availability-series-01-trial-02-shutdown.json`.

## Recuperación y cierre de la repetición 2

VMware persistió el encendido a las **05:07:17,944**; el host Checkmk persistió UP a las **05:07:31,966** y PING persistió OK a las **05:08:26,331**. La sonda confirmó respuesta. Los tres vínculos de esta repetición se conservaron en los incidentes 49/50/51 y no aparecieron incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-02-complete-snapshot.jsonl` y `availability-series-01-trial-02-recovery.json`; checksum SHA-256 de la instantánea: `77c27c10f8f8ce1504f59364d6dba54e83588aaf540dacb3f2c24c31f6f28e10`.

Estado al cerrar la repetición 2: **2 de 10 ciclos completos**. `scripts/close-lab-trial.py` verifica captura reciente, línea base recuperada, eventos de recuperación y conservación de los vínculos antes de guardar el cierre y avanzar el contador. No cambia VMs, reglas ni intervalos.

## Apagado de la repetición 3

VMware OFF se persistió a las **05:09:07,732**, el host DOWN a las **05:09:09,971** y PING CRIT a las **05:09:28,333**. Las ventanas de latencia hasta persistencia fueron aproximadamente **0,04–2,05 s** para VMware, **2,29–4,29 s** para el host y **20,65–22,66 s** para el servicio PING. Se mantienen los distintos orígenes temporales definidos en el protocolo.

Los tres eventos quedaron vinculados conforme al oráculo a las reglas previstas y a los incidentes 49/50/51. No hubo eventos sin correlacionar, reglas adicionales ni errores de muestreo en ese corte. Se guardaron `availability-series-01-trial-03-shutdown-snapshot.jsonl` y `availability-series-01-trial-03-shutdown.json`. SHA-256: `cd7e456e475b2020eebd2f894c3b8e91558c05841790172108d648cc892dc80b`.

`scripts/save-lab-shutdown.py` guarda las siguientes fases de apagado solo cuando hay captura reciente, línea base previa, pérdida sostenida, estados nativos comprobados y vínculos correspondientes.

## Recuperación y cierre de la repetición 3

VMware persistió ON a las **05:11:05,853**, Checkmk host UP a las **05:11:23,960** y PING OK a las **05:11:26,335**. La sonda confirmó respuesta. Los vínculos se conservaron en los incidentes 49/50/51 y no aparecieron incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-03-complete-snapshot.jsonl` y `availability-series-01-trial-03-recovery.json`; checksum SHA-256: `f69a52e6e75ed477e818d37fea0a12e01ca3bab628963f214fcf12146939ee69`.

Estado al cerrar la repetición 3: **3 de 10 ciclos completos**, con la configuración sin cambios.

## Apagado de la repetición 4

VMware OFF se persistió a las **05:12:07,750**, el host DOWN a las **05:12:07,998** y PING CRIT a las **05:12:28,347**. Los tres eventos se vincularon a las reglas previstas y a los incidentes 49/50/51, sin eventos sin correlacionar, reglas adicionales ni errores de muestreo en el corte.

Las ventanas hasta persistencia fueron aproximadamente **0–0,99 s** para VMware, **2,30–4,31 s** para el host y **22,65–24,66 s** para el servicio PING. La ventana bruta de VMware comienza en −0,078 s porque el colector persistió antes de terminar la primera observación OFF de la sonda. Se conserva ese cálculo bruto y se informa la intersección con latencias físicamente no negativas; no se interpreta como procesamiento anterior al hecho.

Se guardaron `availability-series-01-trial-04-shutdown-snapshot.jsonl` y `availability-series-01-trial-04-shutdown.json`; SHA-256 de la instantánea: `8277def811ac57701ee25553aed019dfdcd40e2361ec4b06eacfcd5bdc6bf922`.

## Recuperación y cierre de la repetición 4

VMware persistió ON a las **05:13:17,878**, Checkmk host UP a las **05:13:33,972** y PING OK a las **05:14:26,328**. La sonda confirmó respuesta. Se conservaron los vínculos de los incidentes 49/50/51 y no hubo incidentes adicionales durante la recuperación. Se esperó la actualización natural del servicio PING antes de habilitar otro apagado.

Se guardaron `availability-series-01-trial-04-complete-snapshot.jsonl` y `availability-series-01-trial-04-recovery.json`; SHA-256: `542252d60352580c034aae59c201800f17f66caf93b622683a46ee450761b4f4`.

Estado al cerrar la repetición 4: **4 de 10 ciclos completos**, con la configuración sin cambios.

## Apagado de la repetición 5

El host DOWN se persistió a las **05:15:11,968**, VMware OFF a las **05:15:17,739** y PING CRIT a las **05:15:28,334**. Las ventanas físicas hasta persistencia fueron aproximadamente **3,56–5,56 s** para el host, **0–0,96 s** para VMware y **19,93–21,93 s** para PING. Se conserva el límite inferior bruto negativo de VMware como incertidumbre de observación, sin atribuirle una latencia física negativa.

Los tres eventos se vincularon a las reglas previstas, sin reglas adicionales, eventos sin correlacionar ni errores de muestreo en el corte. La instantánea y el resumen se guardaron como `availability-series-01-trial-05-shutdown-snapshot.jsonl` y `availability-series-01-trial-05-shutdown.json`; SHA-256: `7544bd20bf09a7531858116765a956cd42aaafdf65012889032ec98825a1710e`.

## Recuperación y cierre de la repetición 5

VMware persistió ON a las **05:15:51,837**, Checkmk host UP a las **05:16:07,961** y PING OK a las **05:16:26,357**. La sonda confirmó respuesta. Se conservaron los vínculos a los incidentes 49/50/51 sin incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-05-complete-snapshot.jsonl` y `availability-series-01-trial-05-recovery.json`; SHA-256: `122b6937edf401633788e144d012640277f199eff266e400f5998105143d55de`.

Estado al cerrar la repetición 5: **5 de 10 ciclos completos**, con la configuración sin cambios.

## Apagado de la repetición 6

El host DOWN se persistió a las **05:18:03,962**, VMware OFF a las **05:18:07,732** y PING CRIT a las **05:18:28,332**. Las ventanas físicas hasta persistencia fueron aproximadamente **2,47–4,48 s** para el host, **0–0,97 s** para VMware y **26,84–28,85 s** para PING, conservando los cálculos brutos y su incertidumbre.

Los tres eventos se vincularon a las reglas previstas, sin reglas adicionales, eventos sin correlacionar ni errores de muestreo en el corte. Se guardaron `availability-series-01-trial-06-shutdown-snapshot.jsonl` y `availability-series-01-trial-06-shutdown.json`; SHA-256 de la instantánea: `de800861f3ab74188d38528da96f5233ef762ca0653ec1b049bc054509975967`.

## Recuperación y cierre de la repetición 6

VMware persistió ON a las **05:18:59,849**, Checkmk host UP a las **05:19:13,956** y PING OK a las **05:19:26,329**. La sonda confirmó respuesta. Los vínculos se conservaron en los incidentes 49/50/51, sin incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-06-complete-snapshot.jsonl` y `availability-series-01-trial-06-recovery.json`; SHA-256: `fc53680db28cf5e17d062845b8c852730b9b1e32a7cb4f1c180f031b1b906ab9`.

Estado al cerrar la repetición 6: **6 de 10 ciclos completos**, con la configuración sin cambios.

## Apagado de la repetición 7

El host DOWN se persistió a las **05:20:05,959**, VMware OFF a las **05:20:07,728** y PING CRIT a las **05:20:28,333**. Las ventanas físicas hasta persistencia fueron aproximadamente **1,97–3,97 s** para el host, **0,59–1,64 s** para VMware y **24,34–26,34 s** para PING.

Los tres eventos se vincularon a las reglas previstas, sin reglas adicionales, eventos sin correlacionar ni errores de muestreo en el corte. Se guardaron `availability-series-01-trial-07-shutdown-snapshot.jsonl` y `availability-series-01-trial-07-shutdown.json`; SHA-256 de la instantánea: `c0e956362577786d7d621c170866c372a677b8ff35f642e69ae6833c67d3e0b0`.

## Recuperación y cierre de la repetición 7

VMware persistió ON a las **05:20:57,823**, Checkmk host UP a las **05:21:13,955** y PING OK a las **05:21:26,333**. La sonda confirmó respuesta. Los vínculos se conservaron en los incidentes 49/50/51 sin incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-07-complete-snapshot.jsonl` y `availability-series-01-trial-07-recovery.json`; SHA-256: `f348148cba7f5fdc34471f690680b02e10a84321fd89f20ee2c4351d48366ec7`.

Estado al cerrar la repetición 7: **7 de 10 ciclos completos**, con la configuración sin cambios.

## Apagado de la repetición 8

El host DOWN se persistió a las **05:22:03,962**, VMware OFF a las **05:22:07,724** y PING CRIT a las **05:22:28,333**. Las ventanas físicas hasta persistencia fueron aproximadamente **2,01–4,01 s** para el host, **0,54–1,59 s** para VMware y **26,38–28,39 s** para PING.

Los tres eventos se vincularon a las reglas previstas, sin reglas adicionales, eventos sin correlacionar ni errores de muestreo en el corte. Se guardaron `availability-series-01-trial-08-shutdown-snapshot.jsonl` y `availability-series-01-trial-08-shutdown.json`; SHA-256 de la instantánea: `314dbd27baddf0aa44fe0f8c0f76a0763da58368a4e56ae4e2e5552867948243`.

## Recuperación y cierre de la repetición 8

VMware persistió ON a las **05:22:59,836**, Checkmk host UP a las **05:23:15,955** y PING OK a las **05:23:26,324**. La sonda confirmó respuesta. Los vínculos se conservaron en los incidentes 49/50/51 sin incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-08-complete-snapshot.jsonl` y `availability-series-01-trial-08-recovery.json`; SHA-256: `4937c6f4b1bbf0079098be067ccb81b59f4ef049a0e03a4e0175d6a23f78b26e`.

Estado al cerrar la repetición 8: **8 de 10 ciclos completos**, con la configuración sin cambios.

## Apagado de la repetición 9

El host DOWN se persistió a las **05:24:01,976**, VMware OFF a las **05:24:07,716** y PING CRIT a las **05:24:28,337**. Las ventanas físicas hasta persistencia fueron aproximadamente **2,00–4,01 s** para el host, **0,41–1,47 s** para VMware y **28,37–30,37 s** para PING.

Los tres eventos se vincularon a las reglas previstas, sin reglas adicionales, eventos sin correlacionar ni errores de muestreo en el corte. Se guardaron `availability-series-01-trial-09-shutdown-snapshot.jsonl` y `availability-series-01-trial-09-shutdown.json`; SHA-256 de la instantánea: `a357d0bda151327896a36a23bb08b9bd34f813feaec0eeda91a00722c4a93e5b`.

## Recuperación y cierre de la repetición 9

VMware persistió ON a las **05:24:53,825**, Checkmk host UP a las **05:25:07,948** y PING OK a las **05:25:26,329**. La sonda confirmó respuesta. Los vínculos se conservaron en los incidentes 49/50/51 sin incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-09-complete-snapshot.jsonl` y `availability-series-01-trial-09-recovery.json`; SHA-256: `f2e420b92bf0266f88ad944454882237d2e3774aa935ec2162baf21693bcb780`.

Estado actual: **9 de 10 ciclos completos**, siguiente repetición 10, con la configuración sin cambios.

## Apagado de la repetición 10

El host DOWN se persistió a las **05:26:02,057**, VMware OFF a las **05:26:07,715** y PING CRIT a las **05:26:28,324**. Las ventanas físicas hasta persistencia fueron aproximadamente **2,52–4,53 s** para el host, **0–0,82 s** para VMware y **28,79–30,79 s** para PING. Se conserva la ventana bruta de VMware, con límite inferior negativo debido al muestreo, junto con su interpretación física no negativa.

Los tres eventos se vincularon a las reglas previstas, sin reglas adicionales, eventos sin correlacionar ni errores de muestreo en el corte. Se guardaron `availability-series-01-trial-10-shutdown-snapshot.jsonl` y `availability-series-01-trial-10-shutdown.json`; SHA-256 de la instantánea: `ec2940b1a00ce5ae0b2b3ee31bc64325f66ada5f576ca4dc396d286301f74957`.

## Recuperación y cierre de la repetición 10

VMware persistió ON a las **05:27:19,878**, Checkmk host UP a las **05:27:33,970** y PING OK a las **05:28:28,340**. La sonda confirmó respuesta y se conservaron los vínculos a los incidentes 49/50/51, sin incidentes adicionales durante la recuperación.

Se guardaron `availability-series-01-trial-10-complete-snapshot.jsonl` y `availability-series-01-trial-10-recovery.json`; SHA-256 de la instantánea: `1ce5de4e0de1838cb99f8f63eb0b3083dd6b913eddda1fe496e757daf7fb9329`.

La serie quedó cerrada a las **05:28:57 de America/Santiago**, con **10 de 10 ciclos completos**. La configuración permaneció igual durante los diez ciclos. El corte final es la instantánea completa de la repetición 10; la cola posterior del grabador continuo queda fuera de esta serie.

## Resultado de la serie real

El resumen reproducible [availability-series-01-summary.json](availability-series-01-summary.json), generado por `scripts/summarize-lab-series.py`, verifica los hashes de las veinte instantáneas y que ningún evento de apagado se cuente en dos repeticiones. Se observaron **60 eventos de transición**: 40 Checkmk y 20 VMware. Los 30 eventos de apagado tuvieron los 30 vínculos esperados; los otros 30 eventos documentan recuperación. Los incidentes existentes se actualizaron con evidencia nueva, sin exigir un caso nuevo por ciclo.

| Señal | Repeticiones | Intervalo de mediana hasta persistencia | Mediana de persistencia a vínculo |
|---|---:|---:|---:|
| VMware OFF | 10 | 0,106–1,350 s | 0,142 s |
| Checkmk host DOWN | 10 | 2,297–4,300 s | 0,822 s |
| Checkmk PING CRIT | 10 | 24,136–26,139 s | 0,466 s |

Los intervalos expresan incertidumbre del muestreo, no intervalos de confianza ni estimaciones puntuales. VMware usa la transición OFF; host y PING usan la pérdida de respuesta de la sonda independiente. Los límites físicos se intersectan con tiempos no negativos y se conservan los límites brutos en la evidencia.

En el oráculo declarado para esta muestra: TP=30, FN=0, FP=0; cobertura y precisión del 100 %. No hubo eventos de apagado sin correlacionar, muestras con errores ni incidentes adicionales durante recuperación. Esto no acredita precisión sobre todo el tráfico de producción ni ausencia universal de pérdidas. No se midió renderizado en navegador. **PING incumple la mediana de cinco segundos**, por lo que no se declara satisfecho el criterio temporal completo de la tesis.

## Corrección posterior a la serie

Después del cierre se cambió únicamente el intervalo normal del servicio `PING` de `CentOS10_BASE`, de 60 s a 1 s. Regla `75e06cd7-d8aa-4c31-8967-6c4bea701515`, activación `9230f1c4-b989-45b2-8e03-dafa8ce59d3e`. Livestatus confirmó el intervalo efectivo `0.016667` minutos y estado OK. Los intervalos de host de Localhost y vCenter siguen en un minuto. El respaldo privado es `checkmk-ping-post-series-01-config.json` dentro del directorio de evidencia.

Esta modificación no altera ni mejora retroactivamente los resultados anteriores. Su rendimiento requiere una serie separada con la nueva configuración.

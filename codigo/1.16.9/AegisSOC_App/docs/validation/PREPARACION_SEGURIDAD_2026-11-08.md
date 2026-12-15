# Preparación y resultados del escenario de seguridad

Estado final: diez repeticiones reales completadas en 1.16.6, con contexto de correlación conservado entre ensayos. El historial siguiente documenta también los diagnósticos previos; el cierre y las limitaciones constan al final.

## Alcance y datos observados

- Endpoint reservado: `CentOS10_BASE`, `192.168.254.105`, VM `vm-1007`.
- Colector/manager: `192.168.254.5`, Wazuh manager `4.14.9`.
- Equipo de generación: `192.168.250.110`; la ruta observada hacia el endpoint pasa por `192.168.250.254`.
- Según la consulta del usuario en pfSense: paquete Suricata `7.0.9_1`, habilitado únicamente en WAN `192.168.250.254/24`, modo Legacy y Block Offenders activo. La versión del paquete informada no sustituye una consulta independiente de la versión del motor.
- El usuario confirma que ambas redes completas ya estaban en la Pass List asignada. No se ha añadido una excepción ni se ha cambiado el modo de bloqueo.

La Pass List evita bloqueos de sus direcciones en Legacy; debe conservarse su selección y contenido. No equivale a una regla `pass` de Suricata ni justifica suprimir la alerta de prueba. La semántica se contrastó con el [código de configuración WAN del paquete](https://github.com/pfsense/FreeBSD-ports/blob/devel/security/pfSense-pkg-suricata/files/usr/local/www/suricata/suricata_interfaces_edit.php), especialmente los campos Pass List y Block On DROP Only. No se enviará el marcador hasta comprobar la regla y la excepción existentes en la sesión del usuario.

## Agente Wazuh instalado después de conectividad

TCP 1514/1515 del manager es accesible desde el endpoint. El paquete oficial se descargó en el colector, sin instalarlo en el endpoint durante la serie de conectividad:

| Dato | Valor |
|---|---|
| Paquete | `wazuh-agent-4.14.9-1.x86_64.rpm` |
| Origen | `https://packages.wazuh.com/4.x/yum/wazuh-agent-4.14.9-1.x86_64.rpm` |
| Bytes | 11.455.911 |
| SHA-256 | `47596ab933d565c40f7263dda96a9e384495e8cb4a7a48b17694ab6daa145575` |
| Verificación | `rpmkeys --checksig`: código 0, firmas y digests correctos en el colector |

Después de cerrar conectividad, comprobar de nuevo identidad/IP y configurar únicamente el endpoint con manager `192.168.254.5` y nombre `CentOS10_BASE`. Verificar firma también en el endpoint, conservar configuración previa y comprobar inscripción real, estado Active y recepción de eventos. Seguir la [instalación oficial Linux](https://documentation.wazuh.com/current/installation-guide/wazuh-agent/wazuh-agent-package-linux.html) y las [variables de inscripción](https://documentation.wazuh.com/current/user-manual/agent/agent-enrollment/deployment-variables/deployment-variables-linux.html). No cambiar la configuración de inscripción del manager ni extraer sus claves al repositorio.

Antes del piloto, comprobar qué registro real de sshd recoge el agente en CentOS 10. Conservar cualquier ajuste local de journald/archivo y las señales de arranque. Revisar las respuestas activas para que los intentos controlados no afecten el acceso de administración. Los eventos de arranque dentro de las ventanas de correlación forman parte del contexto; no pueden omitirse silenciosamente del oráculo.

Instalación efectuada a las `16:52:26Z`, después del corte final de conectividad `16:51:09Z`. Se verificaron nuevamente IP y SHA-256, se importó la clave oficial en el guest y `rpmkeys --checksig` devolvió código 0. Se instaló únicamente `wazuh-agent-4.14.9-1.x86_64` con las variables indicadas y se habilitó su servicio, que quedó activo. El reporte privado del guest es `/var/tmp/aegissoc-validation/wazuh-agent-install.json`; su log está en el mismo directorio. La configuración de fábrica ya recoge `journald`; no se ha añadido una entrada de log duplicada. También habilita SCA y respuestas activas en el agente; en el manager no hay bloques `active-response` configurados. No se modificó la configuración del manager.

La primera consulta de inscripción mostró ID `001`, nombre `CentOS10_BASE`, estado Pending, mientras el estado local del agente ya indicaba Connected y cero mensajes en buffer. Se requiere verificar la transición a Active y recepción en AegisSOC antes del piloto. Las señales iniciales deben conservarse y separarse del oráculo experimental.

La consulta posterior confirmó ID `001` Active y 216 eventos normalizados del agente, asociados a `CentOS10_BASE`, incluidos journald/PAM, sudo y resumen SCA. El corte de las 13:54:36 mostraba las cinco integraciones saludables. Después de la instalación, el motor anterior añadió 440 relaciones de `CHECKMK_SECURITY_DOWNTIME` y dos de `WAZUH_PRIVILEGE_ESCALATION`; no pertenecen a la serie de conectividad ya cerrada. La primera regla estaba asociando señales de arranque posteriores a caídas ya recuperadas dentro de su ventana global. Se preserva esta evidencia desfavorable, sin contar esas relaciones como aciertos experimentales.

La corrección 1.16.6, desplegada en `20261108T165935Z-8e6ec49b0551`, delimita la caída con la primera recuperación UP/OK/WARN del mismo activo canónico y servicio. Excluye actividad de seguridad posterior al fin de ese periodo y aplica `match.securityAlertWithinSeconds` al intervalo previo. Conserva alertas recibidas tarde cuyo momento real pertenece a la caída. Pasaron cinco nuevas regresiones (recuperación con alias, alerta tardía, servicio diferente, salida a WARN y lookback) y las 240 comprobaciones de integración. La evidencia y relaciones antiguas se conservan; esta corrección no las elimina retroactivamente.

## Firma de diagnóstico aplicada por el usuario

En las reglas de la interfaz WAN, revisar primero `custom.rules` y comprobar que el SID `1000105` no esté ocupado. Conservar todas las reglas existentes. La firma propuesta es:

```text
alert udp 192.168.250.110 any -> 192.168.254.105 45679 (msg:"AEGISSOC LAB CONTROLLED UDP MARKER"; content:"AEGISSOC_SECURITY_V1"; classtype:bad-unknown; priority:2; sid:1000105; rev:1;)
```

La firma usa IP/puerto y contenido exactos del laboratorio; no constituye malware ni un exploit. Generará una alerta real del motor ante un paquete real. El formato y la prioridad se contrastaron con las guías de Suricata 7.0.9 sobre [reglas](https://docs.suricata.io/en/suricata-7.0.9/rules/intro.html) y [metadatos](https://docs.suricata.io/en/suricata-7.0.9/rules/meta.html). La existencia de `custom.rules` y su edición por interfaz se contrastó con el [código del paquete pfSense](https://github.com/pfsense/FreeBSD-ports/blob/devel/security/pfSense-pkg-suricata/files/usr/local/www/suricata/suricata_rules.php); la GUI instalada debe confirmar los controles disponibles antes de aplicar.

La prueba debe verificar captura en WAN, alerta local de Suricata, exportación, normalización con destino `192.168.254.105`, identidad canónica y vínculo a `SURICATA_HIGH_ALERT`. No se abrirá un permiso general de WAN; primero comprobar si el IDS observa el paquete antes de su filtrado. Un bloqueo de firewall no sustituye a una alerta Suricata.

El usuario confirmó guardado/aplicación de esta firma sin errores, con SID libre y sin reemplazar reglas ni la Pass List. Se emitieron dos marcadores reales desde `192.168.250.110` hacia la VM: a las `16:59:08.843599Z` desde puerto `32924` y a las `17:03:03.227311Z` desde puerto `54776`. Ninguno produjo una alerta recibida del SID 1000105. El usuario confirmó que el primero tampoco aparece en Alerts de WAN. No se cuentan como alertas reales ni como repeticiones completadas.

La captura local del segundo confirmó salida por `wlp82s0`, MAC destino `00:0c:29:59:9c:a8`, UDP a `192.168.254.105:45679`, 29 bytes, un paquete capturado y cero descartados por el kernel. SHA-256 de `security-probe-02-local.pcap`: `c657938026507df0d75c0128bbe129cd3558eb3b2ec29d502db5d163de1c59fd`. Esto acredita salida del generador, no recepción ni inspección en pfSense. Se solicitaron por la web las consultas de solo lectura `pgrep -af suricata` y `grep -R -n '1000105' /usr/local/etc/suricata/` para verificar proceso y archivo de firma cargable. No se ha reiniciado Suricata ni habilitado otra interfaz.

La salida facilitada por el usuario localizó la firma en `/usr/local/etc/suricata/suricata_1592_vmx0/rules/custom.rules`, línea 1. La copia guardada contiene `classtype;` sin valor, frente a `classtype:bad-unknown;` en la firma propuesta. El `sid-msg.map` muestra `NOCLASS`. Se solicitó reemplazar únicamente esa línea por la versión completa y volver a consultar el archivo antes de emitir otro marcador. La presencia en el archivo y en el mapa de mensajes no acredita que el motor haya cargado la firma.

La segunda consulta del usuario siguió mostrando `classtype;`. La acción manual pendiente ahora es **eliminar solamente ese fragmento completo**, conservando `priority:2; sid:1000105; rev:1;` y los demás campos; guardar/aplicar y volver a consultar la línea. La clasificación es opcional para la firma y la prioridad queda explícita. No se han enviado más marcadores desde esta solicitud ni se ha iniciado la serie de seguridad. Si sigue sin disparar tras corregir, comprobar con `suricata -T` la configuración real antes de alterar interfaces o reiniciar servicios.

Como diagnóstico independiente de Wazuh, se comprobó que `aegis_lab_invalid_01` no existe y se efectuó un único intento SSH con autenticación de clave pública a las `17:01:14.649383Z`, rechazado con código 255. Se recibió la alerta real 5710 (`779f7917-080e-4db7-862d-8295197df61e`), `authFailure=true`, usuario de prueba y activo `CentOS10_BASE`. Las sesiones legítimas de comprobación generaron también 5715/5501/5502, conservadas como contexto. No se enviaron contraseñas ni se usó una cuenta real para el intento fallido. No se ha iniciado una serie de diez ensayos de seguridad.

## Piloto y oráculo por fijar

### Firma corregida y piloto real completado

El usuario facilitó finalmente la línea con `classtype:bad-unknown;` y el mapa de mensajes con `bad-unknown`. Se conserva esa clasificación, sin eliminarla. Un nuevo marcador desde `192.168.250.110:35132` a las `17:13:56.326030Z` produjo una línea original Suricata del SID 1000105, prioridad 2, y el evento `f749de59-f067-437d-be6a-a0fc268e54ae` a las `17:13:58.074711Z`, alerta alta asociada a `CentOS10_BASE`. La persistencia ocurrió aproximadamente 1,749 s después del envío del generador, bajo el supuesto de relojes sincronizados. No fue un evento inyectado al log.

Se verificó mediante `pwd.getpwnam` que no existen `aegis_sec_pilot_01` ni `aegis_sec_trial_01`–`10`. El piloto emitió cinco intentos SSH rechazados por clave pública y un marcador UDP real. Los registros nativos contienen cinco alertas Wazuh con cinco puertos de origen SSH distintos y una alerta Suricata; la normalización conservó los seis eventos. Se observaron los doce vínculos previstos: cinco de ráfaga de autenticación, uno IDS y seis de coincidencia multifuente. VMware se mantuvo ON y host/PING UP/OK en todas las muestras. No se generaron contraseñas ni cuentas.

Los doce vínculos estuvieron listos 5,916987 s después de iniciar el primer intento SSH y 4,679216 s después de finalizar el último. Ambos instantes SSH y los vínculos se registran con reloj del colector; el envío UDP ocurre después de los intentos y su demora queda incluida. No se sustituye el hecho físico por el timestamp de análisis de Wazuh. SHA-256 de `security-pilot-01.jsonl`: `d8817ec37bb0fffc1bcdb0088f057f974de21876fd498113a6a13391ed3e8ca8`. El piloto se excluye de las diez repeticiones.

### Oráculo fijado antes de las diez repeticiones

Cada repetición emitirá cinco intentos SSH contra su usuario inexistente reservado y un marcador UDP, manteniendo el endpoint disponible. Reconciliar cinco puertos SSH distintos en el registro nativo, cada alerta Wazuh emitida con su referencia normalizada y una línea IDS con su puerto UDP y evento. Las reglas Wazuh instaladas son 5710 (nivel 5, usuario inexistente) y 5712 (nivel 10, frecuencia 8/120 s, agregación nativa). La agregación puede reemplazar o añadir una alerta base; no se exige artificialmente que cada intento produzca exactamente una alerta 5710.

Se esperan `WAZUH_AUTH_FAILURE_BURST` para las alertas de autenticación nuevas del usuario, `SURICATA_HIGH_ALERT` para el marcador, y `WAZUH_SURICATA_SAME_ASSET` para esa evidencia nueva de ambas fuentes. Se espera además `WAZUH_HIGH_SEVERITY` únicamente si Wazuh emite una alerta nativa alta/crítica. Cualquier otra regla o evento nuevo del activo requiere revisión antes de continuar. Se detiene ante pérdidas, identidades inesperadas o fallo de los controles ON/UP/OK; no se añaden intentos para forzar un resultado.

Se usarán nombres distintos para separar los grupos de ráfaga de AegisSOC. Las ventanas de agregación nativa, correlación y deduplicación **no se reinician** entre repeticiones: la evidencia anterior puede participar y los vínculos de una repetición se puntúan solo por UUID nuevos. Esto no certifica diez detecciones independientes desde una base vacía ni precisión general de ataques. No se descartan el contexto inicial ni las correlaciones históricas desfavorables documentadas arriba.

Ejecutores: `scripts/emit-lab-security.py` y `scripts/run-lab-security-series.py`. La captura es de solo lectura y la firma es un marcador diagnóstico específico; no representa por sí misma un exploit ni una prueba general de intrusiones. Se reportarán tiempos desde el primer y último intento, persistencia→vínculo y las limitaciones de navegador/SUS.

Generar intentos SSH acotados contra un usuario inexistente y reservado para pruebas en el endpoint, preservando las cuentas reales. Identificar los IDs de reglas Wazuh y multiplicidad efectiva de eventos del piloto; cinco conexiones no garantizan exactamente cinco alertas. No escribir líneas ficticias en los archivos de Wazuh ni Suricata.

El piloto debe comprobar `WAZUH_AUTH_FAILURE_BURST` (umbral real 5/300 s), `SURICATA_HIGH_ALERT` y `WAZUH_SURICATA_SAME_ASSET` (ventana 600 s), junto con cualquier otra regla realmente justificada por nivel/categoría/contexto. Fijar el oráculo completo antes de iniciar diez repeticiones. Conservar UUID, logs originales, hora de cada intento/paquete, límites de reloj, persistencia, vínculos, negativos y hashes. La correlación temporal no prueba causalidad entre los dos estímulos.

La prueba de navegador y las respuestas SUS de 5–8 evaluadores reales siguen siendo mediciones independientes pendientes. Retirar al finalizar únicamente la firma temporal añadida y la regla UDP temporal de conectividad, conservando la configuración preexistente.


## Cierre de las diez repeticiones reales

El [resumen verificado](security-series-01-summary.json), generado el 8 de noviembre a las 17:23:21 UTC, reconcilia instantáneas con SHA-256, identificadores de fuente, puertos SSH distintos, UUID normalizados y relaciones persistidas. `scripts/summarize-lab-security.py` recalcula el oráculo y los tiempos a partir de la evidencia privada; el piloto queda excluido.

Se verificaron 50 conexiones SSH rechazadas, 50 alertas originales Wazuh y sus 50 eventos normalizados (47 de regla 5710 y tres de 5712), además de diez alertas originales Suricata y sus diez eventos normalizados. Hubo 60 eventos únicos y 123 vínculos previstos: 50 de ráfaga de autenticación, diez de alerta IDS, 60 de coincidencia de activo y tres de alta severidad. TP=123, FN=0 y FP=0 dentro del oráculo declarado. Los controles mantuvieron VMware ON y Checkmk host UP/PING OK. Estos resultados no estiman precisión general frente a ataques ni diez creaciones independientes de incidentes desde una base vacía.

| Origen temporal hasta todos los vínculos | Mediana (s) | Mínimo (s) | Máximo (s) |
| --- | ---: | ---: | ---: |
| Inicio del primer intento SSH | 6,409143 | 5,322346 | 6,928217 |
| Fin del último intento SSH | 5,148883 | 4,065871 | 5,669047 |

Ambas medianas superan cinco segundos. No se sustituye una por otra ni por persistencia→vínculo para declarar el objetivo cumplido. Las medianas persistencia→vínculo fueron 0,920231 s para IDS, 2,882425 s para ráfaga, 0,952869 s para alta severidad y 0,929312 s para coincidencia de activo. Ninguno de estos tiempos mide primera aparición en navegador. El marcador UDP específico y la conservación de ventanas previas limitan el alcance del ensayo.

El usuario confirmó por la web la deshabilitación de `AEGISSOC_VALIDACION_UDP` y la eliminación de la firma SID `1000105`, con cambios guardados/aplicados y preservación de las demás reglas y Pass List. Esta limpieza es una confirmación manual del usuario; no se presenta como lectura independiente de la configuración de pfSense. Se conservan los eventos e incidentes de prueba y la evidencia desfavorable histórica.

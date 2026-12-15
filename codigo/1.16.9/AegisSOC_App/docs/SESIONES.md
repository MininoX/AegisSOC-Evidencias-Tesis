# Tiempo de sesión

En Configuración, un administrador puede guardar el tiempo de inactividad en segundos (1 a 31536000) o seleccionar Sin expiración. El valor predeterminado es 1800 segundos. La política se guarda en PostgreSQL y sus cambios quedan auditados; solo este parámetro es editable desde la consola.

La migración 012_session_policy.sql incorpora el parámetro y la tabla app_session. Debe aplicarse antes de iniciar la API nueva. Los usuarios deberán iniciar sesión nuevamente al actualizar desde una versión anterior que no incluya el identificador de sesión.

La API valida la sesión en cada petición. Las consultas automáticas de una consola abierta cuentan como actividad y renuevan el tiempo de inactividad. Al guardar una política nueva se recalcula el vencimiento de las sesiones activas desde su última actividad. Una sesión ya vencida no se recupera al elegir Sin expiración.

Sin expiración desactiva el límite de inactividad. Cerrar sesión, revocar la cuenta, cambiar su rol o contraseña y eliminar la cookie del navegador siguen cerrando el acceso. La cookie conserva el alcance /api/v1 y las protecciones HttpOnly, SameSite y Secure en producción. No es una cookie persistente al cerrar el navegador; algunos navegadores pueden restaurar sus sesiones al reabrir.

El resto de los valores de Configuración continúa gestionado en el archivo de entorno del servidor.

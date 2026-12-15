# Aplicación SUS de AegisSOC

Material listo para 5–8 evaluadores reales. Todavía no se han recogido respuestas ni calculado una puntuación de personas.

1. Lea el [procedimiento y bitácora](Procedimiento_y_bitacora_SUS_AegisSOC.docx). Prepare el mismo entorno, versión y permisos para todas las personas. Reserve 25–30 minutos por sesión.
2. Entregue la página 3 del procedimiento (consentimiento e instrucciones) y el [cuestionario SUS](Cuestionario_SUS_ES_SevillaGonzalez_2020.docx) a cada participante. Las páginas 1, 2 y 4 del procedimiento son para quien facilita. Use únicamente códigos P01–P08.
3. Observe las cuatro tareas, registre tiempos, resultado y ayuda en la bitácora y después entregue el cuestionario, sin explicar cómo deberían responder. No convierta la ayuda en éxito independiente.
4. Copie `respuestas.template.json` fuera del repositorio. Agregue a `participants` únicamente registros reales y consentidos siguiendo `participant_schema`. No copie el esquema como si fuera una respuesta. Registre las diez respuestas en su orden original; `completed=true` corresponde al resultado S (sin ayuda específica).
5. Desde la raíz del repositorio, ejecute:

```bash
python3 AegisSOC_App/tests/summarize_usability.py respuestas-reales.json --output resultado-usabilidad.json
```

La plantilla vacía se rechaza deliberadamente. La calculadora requiere 5–8 registros válidos y completos; no rellena ni inventa respuestas. El criterio de la tesis es mediana SUS ≥68. Conserve también resultados bajos, incidencias técnicas y retiradas según el procedimiento.

El cuestionario se conserva sin cambios del anexo 2 del [artículo de Sevilla-González et al. (2020)](https://humanfactors.jmir.org/2020/4/e21161/), DOI 10.2196/21161, bajo CC BY 4.0. La referencia, licencia y atribución completas están en el procedimiento. SHA-256 del archivo original: `ec86ea0f10f278ea52e5cded74b130bdb40c8c74a7afadf57a7145712f33626a`.

El procedimiento tiene cuatro páginas y el cuestionario original dos; se revisaron visualmente las seis páginas después de renderizarlas. Los PDF e imágenes usados para esa revisión no forman parte del material de aplicación.

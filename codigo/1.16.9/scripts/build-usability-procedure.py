#!/usr/bin/env python3
"""Build the facilitator procedure using the selected bundled document runtime.

The Spanish SUS questionnaire is delivered separately, unchanged, from its
publisher's CC BY 4.0 appendix. This file does not rewrite instrument items.
"""
from pathlib import Path
from docx import Document
from docx.shared import Cm, Pt, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.oxml import OxmlElement
from docx.oxml.ns import qn

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'AegisSOC_App/docs/usability'


def text(doc, value, style=None, bold=False):
    p = doc.add_paragraph(style=style)
    p.add_run(value).bold = bold
    return p


def table(doc, headers, rows, widths):
    t = doc.add_table(rows=1, cols=len(headers))
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.autofit = False
    for column, width in zip(t.columns, widths): column.width = Cm(width)
    for cell, value in zip(t.rows[0].cells, headers):
        cell.text = value
        shd = OxmlElement('w:shd'); shd.set(qn('w:fill'), 'E9EDF1'); cell._tc.get_or_add_tcPr().append(shd)
        for run in cell.paragraphs[0].runs: run.bold = True
    repeat = OxmlElement('w:tblHeader'); t.rows[0]._tr.get_or_add_trPr().append(repeat)
    for values in rows:
        for cell, value in zip(t.add_row().cells, values): cell.text = value
    for row in t.rows:
        # Preserve each form/record row on one page; never fix its height.
        cant = OxmlElement('w:cantSplit'); row._tr.get_or_add_trPr().append(cant)
        for i, cell in enumerate(row.cells):
            cell.width = Cm(widths[i]); cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
            pr = cell._tc.get_or_add_tcPr()
            borders = OxmlElement('w:tcBorders')
            for edge in ['top','left','bottom','right']:
                el = OxmlElement('w:' + edge); el.set(qn('w:val'), 'single'); el.set(qn('w:sz'), '4'); el.set(qn('w:color'), 'D9D9D9'); borders.append(el)
            pr.append(borders)
            margins = OxmlElement('w:tcMar')
            for edge in ['top','left','bottom','right']:
                el = OxmlElement('w:' + edge); el.set(qn('w:w'), '95'); el.set(qn('w:type'), 'dxa'); margins.append(el)
            pr.append(margins)
            for p in cell.paragraphs:
                p.paragraph_format.space_after = Pt(3)
                p.paragraph_format.space_before = Pt(3)
                for run in p.runs: run.font.size = Pt(9.5)
    doc.add_paragraph().paragraph_format.space_after = Pt(0)
    return t


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    doc = Document(); sec = doc.sections[0]
    sec.page_width = Cm(21); sec.page_height = Cm(29.7)
    sec.top_margin = sec.bottom_margin = Cm(1.8)
    sec.left_margin = sec.right_margin = Cm(2.0)
    sec.header_distance = sec.footer_distance = Cm(0.8)
    for name in ['Normal','Title','Subtitle','Heading 1','Heading 2','Header','Footer']:
        style = doc.styles[name]; style.font.name = 'Liberation Sans'; style.font.color.rgb = RGBColor(0,0,0)
        style.font.size = Pt(10.5 if name == 'Normal' else 12)
        style.paragraph_format.space_after = Pt(6)
    doc.styles['Normal'].paragraph_format.line_spacing = 1.08
    doc.styles['Title'].font.size = Pt(20)
    doc.styles['Title'].paragraph_format.space_after = Pt(10)
    doc.styles['Heading 1'].font.size = Pt(13)
    doc.styles['Heading 1'].paragraph_format.space_before = Pt(10)
    doc.styles['Heading 2'].font.size = Pt(11)
    sec.header.paragraphs[0].text = 'AegisSOC   |   Protocolo SUS 01   |   8 de noviembre de 2026'
    sec.header.paragraphs[0].runs[0].font.size = Pt(8)
    footer = sec.footer.paragraphs[0]; footer.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    footer.add_run('Página ').font.size = Pt(8)
    field = OxmlElement('w:fldSimple'); field.set(qn('w:instr'), 'PAGE'); footer._p.append(field)
    doc.core_properties.title = 'Procedimiento de evaluación de usabilidad de AegisSOC'
    doc.core_properties.author = 'Proyecto AegisSOC'
    doc.core_properties.subject = 'Aplicación SUS con participantes reales y bitácora de tareas'

    text(doc, 'Evaluación de usabilidad de AegisSOC', 'Title')
    text(doc, 'Guía del facilitador y hojas para aplicar la evaluación', 'Subtitle')
    text(doc, 'Este procedimiento permite aplicar las cuatro tareas y el cuestionario SUS a 5–8 personas reales. Registra conducta observada y percepción de uso por separado. El paquete no contiene respuestas ni resultados de participantes.')
    text(doc, 'Participantes y materiales', 'Heading 1')
    text(doc, 'Convocar operadores, administradores de infraestructura o estudiantes avanzados. Asignar códigos P01 a P08, sin nombres, correo ni contraseñas en las hojas. Usar la misma versión, cuenta con permisos equivalentes, equipo y condiciones para todas las sesiones. Versión preparada: AegisSOC 1.16.6.')
    text(doc, 'Imprimir por persona la página 3 de esta guía y una copia del cuestionario español publicado que acompaña el paquete. Las páginas 1, 2 y 4 son del facilitador. Marcar el mismo código y fecha en ambas hojas del participante. Disponer de cronómetro y una copia de la página 2 por sesión.')
    text(doc, 'Preparación antes de convocar', 'Heading 1')
    text(doc, 'Verificar acceso a la aplicación y preparar una cuenta temporal de consulta u Operador SOC, con alcance al laboratorio y permisos para incidentes, historial y eventos. Entregar sus credenciales por un canal separado. No usar las credenciales personales del administrador.')
    text(doc, 'Elegir un incidente activo de coincidencia entre endpoint y red del activo CentOS10_BASE, con evidencia Wazuh y Suricata y al menos una acción visible en su historial. Anotar su número y los resultados esperados en la página 2. Si falta evidencia o historial, preparar otro caso de laboratorio antes de la primera sesión. Conservar la misma referencia para todos, sin borrar evidencia ni cerrar el caso durante la evaluación.')
    text(doc, 'Secuencia por sesión', 'Heading 1')
    for s in [
        '1. Explicar propósito y obtener el consentimiento de la página 3. Si la persona no acepta, terminar sin recoger SUS.',
        '2. Dar una introducción de dos minutos a AegisSOC y al acceso. Aclarar que se evalúa la aplicación. No demostrar las rutas ni resolver las tareas.',
        '3. Leer cada tarea por separado, iniciar el cronómetro al terminar el enunciado y registrar el resultado en la página 2. Mantener los límites fijados.',
        '4. Tras las cuatro tareas, entregar el cuestionario. La persona responde los diez ítems por sí misma; no anticipar la fórmula, el umbral ni una respuesta deseada.',
        '5. Revisar solo que exista una marca por ítem. Solicitar completar omisiones con neutralidad, sin sugerir valores. Registrar cierre y comentarios voluntarios.'
    ]: text(doc, s)
    text(doc, 'Duración orientativa por persona: 25–30 minutos. Si ocurre un fallo técnico, detener el cronómetro, registrar el hecho y reprogramar; no convertirlo en una respuesta SUS ni sustituirlo por una evaluación inventada.')

    doc.add_page_break()
    text(doc, 'Bitácora del facilitador', 'Title')
    text(doc, 'Copiar esta página por participante', 'Subtitle')
    text(doc, 'Código __________   Fecha __________   Facilitador __________')
    text(doc, 'URL __________   Versión __________   Rol y alcance __________')
    text(doc, 'Caso de referencia y estado __________   Intervalo de fechas para T4 __________')
    text(doc, 'Criterios fijados antes de aplicar', 'Heading 1')
    table(doc, ['Tarea y límite','Resultado observable esperado'], [
        ('T1   180 s','Localiza el caso activo de coincidencia endpoint y red indicado en la ficha. Señala su número y estado correctos.'),
        ('T2   240 s','En ese caso identifica CentOS10_BASE, las fuentes Wazuh y Suricata y una evidencia de cada fuente.'),
        ('T3   180 s','Accede al historial del caso y señala una acción real con su fecha u hora. Resultado esperado: ____________________'),
        ('T4   240 s','Filtra eventos por fuente Wazuh y por el activo CentOS10_BASE, dentro del intervalo fijado. Muestra un resultado que cumpla los filtros.')
    ], [3.3,13.7])
    text(doc, 'Registrar antes de cada sesión el mismo caso, títulos visibles y periodo de T4. No cambiar criterios ni límites al conocer el desempeño de la persona.', bold=True)
    table(doc, ['Tarea','Tiempo s','Resultado','Ayuda','Evidencia y observaciones'], [
        ('T1','________','S / A / N','0 / R / E','________________________________'),
        ('T2','________','S / A / N','0 / R / E','________________________________'),
        ('T3','________','S / A / N','0 / R / E','________________________________'),
        ('T4','________','S / A / N','0 / R / E','________________________________')
    ], [1.3,2.1,2.4,2.0,9.2])
    text(doc, 'S = completó sin ayuda específica; A = llegó al resultado con ayuda específica; N = no completó o agotó el límite. Ayuda: 0 = ninguna; R = repetición neutral del enunciado; E = indicación concreta de navegación o solución. Registrar toda ayuda y error observado.')
    text(doc, 'Durante el tiempo solo repetir el enunciado si lo solicita. Si requiere una indicación concreta, detener el tiempo y registrar A antes de ayudar. Para el indicador de cumplimiento independiente, solo S cuenta como completado. Si no termina, registrar el tiempo observado hasta el límite, sin dejarlo vacío.')
    text(doc, 'Incidencias técnicas y comentarios espontáneos', 'Heading 1')
    text(doc, '________________________________________________________________________\n________________________________________________________________________\n________________________________________________________________________')

    doc.add_page_break()
    text(doc, 'Ficha del participante', 'Title')
    text(doc, 'Entregar esta página junto con el cuestionario SUS', 'Subtitle')
    text(doc, 'Código __________   Fecha __________   Perfil general ____________________')
    text(doc, 'Propósito y consentimiento', 'Heading 1')
    text(doc, 'Te invitamos a evaluar la facilidad de uso de AegisSOC con fines académicos. Realizarás cuatro tareas y después responderás un cuestionario de diez afirmaciones. Evaluamos la aplicación, no tus capacidades. La sesión dura aproximadamente 25–30 minutos.')
    text(doc, 'Participar es voluntario. Puedes omitir la participación o detener la sesión sin penalización. Registraremos únicamente un código, perfil general, tiempos, ayuda recibida, observaciones de uso y respuestas. No solicitaremos datos personales, contraseñas ni grabaciones. El investigador custodiará las hojas y comunicará resultados codificados o agregados en la tesis.')
    text(doc, 'Puedes pedir retirar tu registro comunicando su código antes de cerrar el análisis. Consulta cualquier duda antes de comenzar. Responsable de la sesión y medio de contacto: ______________________________________________________________')
    text(doc, 'He leído la información y acepto participar voluntariamente', bold=True)
    text(doc, '□ Sí, acepto participar     □ No acepto participar')
    text(doc, 'Tareas', 'Heading 1')
    text(doc, 'El facilitador indicará el caso de laboratorio y el periodo de consulta. Realiza cada tarea cuando te lo indique; puedes pedir que repita su enunciado.')
    for s in [
        '1. Localiza el incidente activo de coincidencia entre endpoint y red indicado. Señala su número y estado.',
        '2. Identifica el activo afectado y las fuentes del caso. Muestra una evidencia de cada fuente.',
        '3. Revisa el historial del caso e indica una acción registrada y cuándo ocurrió.',
        '4. Filtra los eventos por Wazuh, por el activo CentOS10_BASE y por el periodo indicado. Muestra un resultado que cumpla los filtros.'
    ]:text(doc,s)
    text(doc, 'Después de usar AegisSOC', 'Heading 1')
    text(doc, 'Responde el cuestionario adjunto pensando en la aplicación que acabas de usar. Marca una sola opción de 1 a 5 por afirmación, según tu experiencia. En la escala, 1 significa totalmente en desacuerdo, 3 neutral y 5 totalmente de acuerdo. No hay respuestas correctas o incorrectas. No escribas tu nombre; usa el código de esta ficha.')
    text(doc, 'Comentario voluntario sobre alguna dificultad o mejora\n________________________________________________________________________\n________________________________________________________________________')

    doc.add_page_break()
    text(doc, 'Cálculo y cierre del análisis', 'Title')
    text(doc, 'Solo para el facilitador después de recoger las respuestas', 'Subtitle')
    text(doc, 'Conservar la versión y el orden de los diez ítems del cuestionario publicado. No convertir las tareas en ítems SUS ni cambiar los ítems negativos. Transcribir las diez respuestas originales como enteros de 1 a 5; no invertirlas al introducirlas.')
    text(doc, 'Puntuación por persona', 'Heading 1')
    text(doc, 'Para los ítems 1, 3, 5, 7 y 9: aporte = respuesta − 1. Para los ítems 2, 4, 6, 8 y 10: aporte = 5 − respuesta. Sumar los diez aportes y multiplicar por 2,5. El resultado va de 0 a 100; es una puntuación de usabilidad percibida, no un porcentaje de tareas correctas.')
    scores_table = table(doc, ['Código','Cuestionario completo','SUS de 0 a 100','Observaciones'], [(f'P{n:02d}','Sí / No','____________','_____________________') for n in range(1,9)], [2.0,5.1,4.1,5.8])
    for row in scores_table.rows:
        for cell in row.cells:
            for p in cell.paragraphs:
                p.paragraph_format.space_before = Pt(0)
                p.paragraph_format.space_after = Pt(0)
    text(doc, 'Analizar entre cinco y ocho registros completos, consentidos y de personas reales. Informar n, puntuaciones individuales y mediana. La tesis fija mediana SUS ≥ 68; no es una garantía de cumplimiento de latencia ni correlación. Con menos de cinco respuestas válidas, informar evaluación incompleta. No imputar valores neutros, duplicar personas ni eliminar una puntuación baja.')
    text(doc, 'Datos y cálculo reproducible', 'Heading 1')
    text(doc, 'Copiar respuestas.template.json a un directorio privado y completar participants con registros reales según participant_schema. consent debe ser true solo si aceptó. En tasks, completed será true solo para resultado S y seconds el tiempo observado. Mantener las hojas de ayuda y observaciones como respaldo. El cuestionario se entrega sin respuestas.')
    text(doc, 'Desde la raíz del proyecto ejecutar\npython3 AegisSOC_App/tests/summarize_usability.py respuestas-reales.json --output resultado-usabilidad.json')
    text(doc, 'Fuentes y atribución del cuestionario', 'Heading 1')
    text(doc, 'Instrumento español adjunto sin cambios de ítems: Sevilla-Gonzalez MDR, Moreno Loaeza L, Lazaro-Carrera LS, Bourguet Ramirez B, Vázquez Rodríguez A, Peralta-Pedrero ML, Almeda-Valdes P. Spanish Version of the System Usability Scale for the Assessment of Electronic Tools: Development and Validation. JMIR Human Factors. 2020;7(4):e21161. doi:10.2196/21161. Apéndice multimedia 2.')
    text(doc, 'Publicación original https://humanfactors.jmir.org/2020/4/e21161/\n© 2020 las autoras y autores indicados. Licencia Creative Commons Atribución 4.0 https://creativecommons.org/licenses/by/4.0/. Se distribuye el archivo del apéndice sin modificar. La guía y bitácora son específicas de AegisSOC.')
    text(doc, 'Origen de SUS: Brooke J. SUS A quick and dirty usability scale. En Usability Evaluation in Industry. 1996, pp. 189–194. La selección de 5–8 participantes, las cuatro tareas y el umbral 68 proceden de la tesis AegisSOC.')
    for p in doc.paragraphs[-3:]:
        p.paragraph_format.space_after = Pt(3)
        p.paragraph_format.line_spacing = 1
        for run in p.runs: run.font.size = Pt(9)
    for root in [doc.styles.element, doc.element]:
        for border in list(root.iter(qn('w:pBdr'))): border.getparent().remove(border)
    path = OUT / 'Procedimiento_y_bitacora_SUS_AegisSOC.docx'; doc.save(path); print(path)


if __name__ == '__main__':main()

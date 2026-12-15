BEGIN;
SET ROLE aegissoc;
ALTER TABLE ai_analysis ADD COLUMN IF NOT EXISTS title text;
UPDATE ai_analysis a SET title=left(COALESCE(
 (SELECT 'Incidente · '||i.title FROM incident i WHERE i.id=a.incident_id),
 (SELECT 'Evento · '||e.title FROM normalized_event e WHERE e.id=a.input_event_ids[1]),
 'Análisis IA · '||to_char(a.created_at AT TIME ZONE 'America/Santiago','DD/MM/YYYY HH24:MI')||' · '||left(a.id::text,8)),240)
WHERE title IS NULL OR btrim(title)='';
ALTER TABLE ai_analysis ALTER COLUMN title SET DEFAULT 'Análisis IA';
ALTER TABLE ai_analysis ALTER COLUMN title SET NOT NULL;
COMMIT;

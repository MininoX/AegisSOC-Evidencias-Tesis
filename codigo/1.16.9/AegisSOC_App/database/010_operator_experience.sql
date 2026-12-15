-- Additive, idempotent changes; no source credentials or existing records replaced.
BEGIN;
SET ROLE aegissoc;
CREATE TABLE IF NOT EXISTS incident_comment (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 incident_id uuid NOT NULL REFERENCES incident(id) ON DELETE CASCADE,
 actor text NOT NULL, body text NOT NULL CHECK(length(body) BETWEEN 1 AND 4000),
 created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_incident_comment_time ON incident_comment(incident_id,created_at DESC);
CREATE TABLE IF NOT EXISTS correlation_consumed (
 rule_id uuid NOT NULL REFERENCES correlation_rule(id) ON DELETE CASCADE,
 group_key text NOT NULL,
 event_id uuid NOT NULL REFERENCES normalized_event(id) ON DELETE CASCADE,
 PRIMARY KEY(rule_id,group_key,event_id)
);
-- Previously linked evidence is already consumed, including closed cases.
INSERT INTO correlation_consumed(rule_id,group_key,event_id)
SELECT f.rule_id,f.group_key,ie.event_id FROM correlation_firing f JOIN incident_event ie ON ie.incident_id=f.incident_id
ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS integration_telemetry (
 integration_id uuid PRIMARY KEY REFERENCES integration_config(id) ON DELETE CASCADE,
 backlog_bytes bigint NOT NULL DEFAULT 0,
 parse_errors bigint NOT NULL DEFAULT 0,
 updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS ai_job (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), requested_by uuid NOT NULL REFERENCES app_user(id) ON DELETE CASCADE,
 state text NOT NULL DEFAULT 'queued' CHECK(state IN('queued','running','completed','failed')),
 request_json jsonb NOT NULL, result_json jsonb, error text,
 created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE ai_analysis ADD COLUMN IF NOT EXISTS job_id uuid REFERENCES ai_job(id) ON DELETE SET NULL;
CREATE UNIQUE INDEX IF NOT EXISTS uq_ai_analysis_job ON ai_analysis(job_id) WHERE job_id IS NOT NULL;
COMMIT;

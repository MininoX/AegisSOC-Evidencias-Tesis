BEGIN;
SET ROLE aegissoc;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS local_ip inet;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS external_ip inet;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS external_ip_source text
    CHECK (external_ip_source IN ('connection','client'));
CREATE INDEX IF NOT EXISTS ix_audit_actor_name_created ON audit_log(actor,created_at DESC);
ALTER TABLE ai_job ADD COLUMN IF NOT EXISTS site_id uuid REFERENCES site(id) ON DELETE RESTRICT;
ALTER TABLE ai_job ADD COLUMN IF NOT EXISTS session_version integer;
COMMIT;

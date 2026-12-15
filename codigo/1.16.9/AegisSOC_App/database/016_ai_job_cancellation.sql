BEGIN;
SET ROLE aegissoc;

ALTER TABLE ai_job DROP CONSTRAINT IF EXISTS ai_job_state_check;
ALTER TABLE ai_job ADD CONSTRAINT ai_job_state_check
    CHECK (state IN ('queued','running','completed','failed','cancelled'));

COMMIT;

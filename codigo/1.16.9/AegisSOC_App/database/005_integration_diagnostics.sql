-- Visible, sanitized diagnostics for native integration checks.
BEGIN;
SET ROLE aegissoc;

ALTER TABLE integration_config
    ADD COLUMN IF NOT EXISTS last_error text;

COMMIT;

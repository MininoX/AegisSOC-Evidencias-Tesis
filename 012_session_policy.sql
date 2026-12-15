BEGIN;
SET ROLE aegissoc;
INSERT INTO app_setting(key,value,description)
VALUES ('SESSION_TIMEOUT_SECONDS','1800'::jsonb,'Segundos de inactividad. 0 desactiva la expiración.')
ON CONFLICT (key) DO NOTHING;
CREATE TABLE IF NOT EXISTS app_session (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES app_user(id) ON DELETE CASCADE,
    last_seen_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz
);
CREATE INDEX IF NOT EXISTS app_session_user_idx ON app_session(user_id);
CREATE INDEX IF NOT EXISTS app_session_expiry_idx ON app_session(expires_at) WHERE expires_at IS NOT NULL;
COMMIT;

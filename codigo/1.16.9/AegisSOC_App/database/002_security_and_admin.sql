-- Extensión de esquema requerida por la consola Angular y su API autenticada.
-- Ejecutar como propietario de la base aegissoc, con ON_ERROR_STOP activado.
BEGIN;
SET ROLE aegissoc;

CREATE TABLE IF NOT EXISTS app_user (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    username        text NOT NULL,
    display_name    text NOT NULL,
    password_hash   text NOT NULL,
    role            text NOT NULL CHECK (role IN ('admin','viewer')),
    enabled         boolean NOT NULL DEFAULT true,
    failed_logins   integer NOT NULL DEFAULT 0,
    session_version integer NOT NULL DEFAULT 1,
    locked_until    timestamptz,
    last_login_at   timestamptz,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE app_user ADD COLUMN IF NOT EXISTS session_version integer NOT NULL DEFAULT 1;
CREATE UNIQUE INDEX IF NOT EXISTS uq_app_user_username_lower ON app_user (lower(username));

CREATE TABLE IF NOT EXISTS integration_config (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name            text NOT NULL UNIQUE,
    type            text NOT NULL CHECK (type IN ('pfsense-suricata','wazuh','checkmk','vmware','ollama')),
    endpoint        text,
    enabled         boolean NOT NULL DEFAULT false,
    config          jsonb NOT NULL DEFAULT '{}'::jsonb,
    secret_ref      text,
    health          text NOT NULL DEFAULT 'unknown' CHECK (health IN ('healthy','degraded','offline','unknown')),
    last_sync       timestamptz,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS app_setting (
    key             text PRIMARY KEY,
    value           jsonb NOT NULL,
    description     text NOT NULL DEFAULT '',
    updated_by      uuid REFERENCES app_user(id) ON DELETE SET NULL,
    updated_at      timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS auth_session_audit (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    username        text NOT NULL,
    action          text NOT NULL CHECK (action IN ('login_ok','login_failed','logout','locked')),
    source_ip       inet,
    created_at      timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_auth_session_audit_created ON auth_session_audit(created_at DESC);
CREATE INDEX IF NOT EXISTS ix_integration_enabled ON integration_config(enabled, health);

COMMIT;

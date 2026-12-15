-- AegisSOC initial schema (PostgreSQL 16+)
-- Apply as a database owner, for example:
-- sudo -u postgres psql -d aegissoc -v ON_ERROR_STOP=1 < /home/aegissoc/db/001_init.sql
-- pgcrypto provides gen_random_uuid() on the PostgreSQL build packaged in Stream 10.

BEGIN;
CREATE EXTENSION IF NOT EXISTS pgcrypto;
-- Create the application objects as the database owner, not postgres.
SET ROLE aegissoc;

-- Logical inventory. asset_key is the stable key received by the prototype API.
CREATE TABLE IF NOT EXISTS organization (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name        text NOT NULL UNIQUE,
    created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS site (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid REFERENCES organization(id) ON DELETE RESTRICT,
    name            text NOT NULL,
    description     text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    UNIQUE (organization_id, name)
);

CREATE TABLE IF NOT EXISTS asset (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    site_id     uuid REFERENCES site(id) ON DELETE SET NULL,
    asset_key   text NOT NULL UNIQUE,
    hostname    text,
    ip_address  inet,
    asset_type  text NOT NULL DEFAULT 'unknown',
    criticality text NOT NULL DEFAULT 'medium'
                CHECK (criticality IN ('low','medium','high','critical')),
    metadata    jsonb NOT NULL DEFAULT '{}'::jsonb,
    first_seen  timestamptz NOT NULL DEFAULT now(),
    last_seen   timestamptz NOT NULL DEFAULT now(),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_asset_site ON asset(site_id);
CREATE INDEX IF NOT EXISTS ix_asset_ip ON asset(ip_address);

CREATE TABLE IF NOT EXISTS asset_alias (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    asset_id    uuid NOT NULL REFERENCES asset(id) ON DELETE CASCADE,
    source      text NOT NULL,
    alias_value text NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (source, alias_value)
);

-- Immutable source record. Keep raw evidence separate from normalized fields.
CREATE TABLE IF NOT EXISTS raw_event (
    id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    source           text NOT NULL,
    source_reference text,
    received_at      timestamptz NOT NULL DEFAULT now(),
    raw_payload      jsonb NOT NULL,
    payload_sha256   char(64),
    created_at       timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_raw_event_received ON raw_event(received_at DESC);
CREATE INDEX IF NOT EXISTS ix_raw_event_source_ref ON raw_event(source, source_reference);

CREATE TABLE IF NOT EXISTS normalized_event (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    raw_event_id      uuid NOT NULL UNIQUE REFERENCES raw_event(id) ON DELETE RESTRICT,
    source            text NOT NULL,
    source_reference  text,
    occurred_at       timestamptz NOT NULL,
    received_at       timestamptz NOT NULL DEFAULT now(),
    asset_key         text,
    asset_id          uuid REFERENCES asset(id) ON DELETE SET NULL,
    category          text NOT NULL,
    severity          text NOT NULL CHECK (severity IN ('informational','low','medium','high','critical','unknown')),
    title             text NOT NULL,
    description       text,
    fingerprint       char(64) NOT NULL,
    processing_status text NOT NULL DEFAULT 'received'
                      CHECK (processing_status IN ('received','normalized','correlated','error','ignored')),
    normalized_data   jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at        timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_event_time ON normalized_event(occurred_at DESC);
CREATE INDEX IF NOT EXISTS ix_event_received ON normalized_event(received_at DESC);
CREATE INDEX IF NOT EXISTS ix_event_asset ON normalized_event(asset_key, occurred_at DESC);
CREATE INDEX IF NOT EXISTS ix_event_asset_id ON normalized_event(asset_id, occurred_at DESC);
CREATE INDEX IF NOT EXISTS ix_event_source_severity ON normalized_event(source, severity, occurred_at DESC);
CREATE INDEX IF NOT EXISTS ix_event_fingerprint ON normalized_event(fingerprint);

CREATE TABLE IF NOT EXISTS correlation_rule (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    rule_key    text NOT NULL UNIQUE,
    name        text NOT NULL,
    description text NOT NULL,
    enabled     boolean NOT NULL DEFAULT true,
    rule_json   jsonb NOT NULL,
    version     text NOT NULL DEFAULT '1',
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS incident (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    incident_number bigint GENERATED ALWAYS AS IDENTITY UNIQUE,
    rule_id         uuid REFERENCES correlation_rule(id) ON DELETE SET NULL,
    asset_id        uuid REFERENCES asset(id) ON DELETE SET NULL,
    title           text NOT NULL,
    description     text,
    severity        text NOT NULL CHECK (severity IN ('informational','low','medium','high','critical','unknown')),
    status          text NOT NULL DEFAULT 'open'
                    CHECK (status IN ('open','investigating','contained','resolved','closed')),
    first_seen      timestamptz NOT NULL DEFAULT now(),
    last_seen       timestamptz NOT NULL DEFAULT now(),
    assigned_to     text,
    resolution      text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_incident_status_severity ON incident(status, severity, last_seen DESC);
CREATE INDEX IF NOT EXISTS ix_incident_asset ON incident(asset_id, last_seen DESC);

CREATE TABLE IF NOT EXISTS incident_event (
    incident_id uuid NOT NULL REFERENCES incident(id) ON DELETE CASCADE,
    event_id    uuid NOT NULL REFERENCES normalized_event(id) ON DELETE RESTRICT,
    relation    text NOT NULL DEFAULT 'evidence',
    added_at    timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (incident_id, event_id)
);
CREATE INDEX IF NOT EXISTS ix_incident_event_event ON incident_event(event_id);

CREATE TABLE IF NOT EXISTS ai_analysis (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    incident_id       uuid NOT NULL REFERENCES incident(id) ON DELETE CASCADE,
    model_name        text NOT NULL,
    model_version     text NOT NULL,
    prompt_version    text NOT NULL,
    input_event_ids   uuid[] NOT NULL DEFAULT '{}',
    result_json       jsonb NOT NULL,
    analyst_decision  text CHECK (analyst_decision IN ('accepted','rejected','edited')),
    analyst_comment   text,
    created_at        timestamptz NOT NULL DEFAULT now(),
    reviewed_at       timestamptz
);
CREATE INDEX IF NOT EXISTS ix_ai_analysis_incident ON ai_analysis(incident_id, created_at DESC);

CREATE TABLE IF NOT EXISTS audit_log (
    id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    actor        text NOT NULL,
    action       text NOT NULL,
    entity_type  text NOT NULL,
    entity_id    text,
    details      jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at   timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_audit_created ON audit_log(created_at DESC);

-- Read-only views useful to the Angular dashboard and initial validation.
CREATE OR REPLACE VIEW v_recent_events AS
SELECT e.id, e.source, e.source_reference, e.occurred_at, e.received_at,
       e.asset_key, e.category, e.severity, e.title, e.description,
       e.processing_status, e.fingerprint
FROM normalized_event e;

CREATE OR REPLACE VIEW v_open_incidents AS
SELECT i.id, i.incident_number, i.title, i.severity, i.status,
       i.first_seen, i.last_seen, a.asset_key, a.hostname
FROM incident i
LEFT JOIN asset a ON a.id = i.asset_id
WHERE i.status IN ('open','investigating','contained');

COMMIT;

-- Checkpoints and state transitions used by the native integration worker.
BEGIN;
SET ROLE aegissoc;

ALTER TABLE integration_config
    ADD COLUMN IF NOT EXISTS last_event_at timestamptz;

CREATE TABLE IF NOT EXISTS integration_checkpoint (
    integration_id uuid PRIMARY KEY REFERENCES integration_config(id) ON DELETE CASCADE,
    byte_offset bigint NOT NULL DEFAULT 0 CHECK (byte_offset >= 0),
    updated_at timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE integration_checkpoint
    ADD COLUMN IF NOT EXISTS file_identity text;

CREATE TABLE IF NOT EXISTS integration_item_state (
    integration_id uuid NOT NULL REFERENCES integration_config(id) ON DELETE CASCADE,
    item_key text NOT NULL,
    state_value text NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (integration_id, item_key)
);

CREATE TABLE IF NOT EXISTS correlation_firing (
    rule_id uuid NOT NULL REFERENCES correlation_rule(id) ON DELETE CASCADE,
    group_key text NOT NULL,
    incident_id uuid NOT NULL REFERENCES incident(id) ON DELETE CASCADE,
    last_fired_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (rule_id, group_key)
);

CREATE INDEX IF NOT EXISTS ix_correlation_firing_incident ON correlation_firing(incident_id);
CREATE INDEX IF NOT EXISTS ix_events_correlation_window ON normalized_event(source, occurred_at DESC, severity);

COMMIT;

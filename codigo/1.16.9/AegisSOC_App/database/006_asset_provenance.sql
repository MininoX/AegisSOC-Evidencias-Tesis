-- Stable source attribution for inventory records, including healthy Checkmk/vCenter hosts.
BEGIN;
SET ROLE aegissoc;

CREATE TABLE IF NOT EXISTS asset_source (
    asset_id uuid NOT NULL REFERENCES asset(id) ON DELETE CASCADE,
    source text NOT NULL,
    source_key text NOT NULL,
    first_seen timestamptz NOT NULL DEFAULT now(),
    last_seen timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (asset_id, source)
);

CREATE INDEX IF NOT EXISTS ix_asset_source_source ON asset_source(source, last_seen DESC);

COMMIT;

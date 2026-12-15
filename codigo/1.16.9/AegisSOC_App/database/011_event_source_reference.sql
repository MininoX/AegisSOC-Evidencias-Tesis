-- Replay and incremental collectors check this pair before inserting evidence.
-- Keep the index non-unique: manual imports may legitimately omit/reuse a reference.
CREATE INDEX IF NOT EXISTS ix_event_source_reference
    ON normalized_event(source, source_reference)
    WHERE source_reference IS NOT NULL;

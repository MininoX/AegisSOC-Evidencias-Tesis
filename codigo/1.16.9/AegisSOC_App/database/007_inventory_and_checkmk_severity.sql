-- Inventory counts and correct Checkmk problem severity in AegisSOC.
BEGIN;
SET ROLE aegissoc;

ALTER TABLE integration_config
    ADD COLUMN IF NOT EXISTS last_inventory_count integer;

-- Existing Checkmk CRIT and host DOWN events were previously labelled high.
UPDATE normalized_event
SET severity = 'critical'
WHERE source = 'checkmk'
  AND normalized_data->>'checkmkState' IN ('CRIT', 'DOWN')
  AND severity <> 'critical';

COMMIT;

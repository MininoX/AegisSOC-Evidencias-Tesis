BEGIN;
SET ROLE aegissoc;

ALTER TABLE app_user DROP CONSTRAINT IF EXISTS app_user_role_check;
ALTER TABLE app_user ADD CONSTRAINT app_user_role_check CHECK (role IN ('admin','operator','viewer'));

-- Analyst decisions are separate from the original and correlated evidence.
ALTER TABLE normalized_event ADD COLUMN IF NOT EXISTS acknowledged_at timestamptz;
ALTER TABLE normalized_event ADD COLUMN IF NOT EXISTS analyst_severity text
    CHECK (analyst_severity IN ('informational','low','medium','high','critical','unknown'));

ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS actor_user_id uuid;
CREATE INDEX IF NOT EXISTS ix_audit_actor_created ON audit_log(actor_user_id, created_at DESC);

ALTER TABLE app_user ADD COLUMN IF NOT EXISTS site_id uuid REFERENCES site(id) ON DELETE RESTRICT;
ALTER TABLE incident ADD COLUMN IF NOT EXISTS site_id uuid REFERENCES site(id) ON DELETE RESTRICT;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS site_id uuid REFERENCES site(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_incident_site ON incident(site_id);

-- The backend switches to a non-owner role on each connection used by a scoped request.
-- Run as postgres, like the installation and update scripts.
RESET ROLE;
DO $$ BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname='aegissoc_site') THEN
        CREATE ROLE aegissoc_site NOLOGIN;
    END IF;
END $$;
GRANT aegissoc_site TO aegissoc;
SET ROLE aegissoc;

CREATE OR REPLACE FUNCTION public.request_site_id() RETURNS uuid
LANGUAGE sql STABLE AS $$ SELECT NULLIF(current_setting('aegissoc.site_id',true),'')::uuid $$;

-- Inspect all linked evidence, including rows invisible to the scoped role.
-- A mixed-site incident or incident without attributable evidence stays with administrators.
CREATE OR REPLACE FUNCTION public.incident_in_request_site(case_id uuid, case_site uuid, case_asset uuid)
RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $$
    SELECT public.request_site_id() IS NOT NULL
       AND (case_site IS NULL OR case_site=public.request_site_id())
       AND (case_asset IS NULL OR EXISTS (
           SELECT FROM public.asset a WHERE a.id=case_asset AND a.site_id=public.request_site_id()
       ))
       AND (case_site IS NOT NULL OR case_asset IS NOT NULL OR EXISTS (
           SELECT FROM public.incident_event ie WHERE ie.incident_id=case_id
       ))
       AND NOT EXISTS (
           SELECT FROM public.incident_event ie
           JOIN public.normalized_event e ON e.id=ie.event_id
           LEFT JOIN public.asset a ON a.id=e.asset_id OR (e.asset_id IS NULL AND a.asset_key=e.asset_key)
           WHERE ie.incident_id=case_id AND a.site_id IS DISTINCT FROM public.request_site_id()
       )
$$;
REVOKE ALL ON FUNCTION public.incident_in_request_site(uuid,uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.incident_in_request_site(uuid,uuid,uuid) TO aegissoc_site;

GRANT USAGE ON SCHEMA public TO aegissoc_site;
GRANT SELECT ON asset,asset_source,normalized_event,raw_event,incident,incident_event,incident_comment,
    ai_analysis,audit_log,integration_config TO aegissoc_site;
GRANT INSERT ON incident,incident_event,incident_comment,audit_log TO aegissoc_site;
GRANT UPDATE (acknowledged_at,analyst_severity) ON normalized_event TO aegissoc_site;
GRANT UPDATE (title,description,severity,status,assigned_to,resolution,last_seen,updated_at) ON incident TO aegissoc_site;

ALTER TABLE asset ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON asset;
CREATE POLICY site_read ON asset TO aegissoc_site USING (site_id=public.request_site_id());

ALTER TABLE asset_source ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON asset_source;
CREATE POLICY site_read ON asset_source TO aegissoc_site USING (EXISTS (SELECT FROM asset a WHERE a.id=asset_id));

ALTER TABLE normalized_event ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON normalized_event;
CREATE POLICY site_read ON normalized_event TO aegissoc_site USING (EXISTS (
    SELECT FROM asset a WHERE a.id=asset_id OR (asset_id IS NULL AND a.asset_key=normalized_event.asset_key)
));

ALTER TABLE raw_event ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON raw_event;
CREATE POLICY site_read ON raw_event TO aegissoc_site USING (EXISTS (SELECT FROM normalized_event e WHERE e.raw_event_id=raw_event.id));

ALTER TABLE incident ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON incident;
CREATE POLICY site_read ON incident TO aegissoc_site USING (public.incident_in_request_site(id,site_id,asset_id));

ALTER TABLE incident_event ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON incident_event;
CREATE POLICY site_read ON incident_event TO aegissoc_site USING (
    EXISTS (SELECT FROM incident i WHERE i.id=incident_id)
    AND EXISTS (SELECT FROM normalized_event e WHERE e.id=event_id)
);

ALTER TABLE incident_comment ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON incident_comment;
CREATE POLICY site_read ON incident_comment TO aegissoc_site USING (EXISTS (SELECT FROM incident i WHERE i.id=incident_id));

ALTER TABLE ai_analysis ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON ai_analysis;
CREATE POLICY site_read ON ai_analysis TO aegissoc_site USING (
    (incident_id IS NOT NULL OR cardinality(input_event_ids)>0)
    AND (incident_id IS NULL OR EXISTS (SELECT FROM incident i WHERE i.id=incident_id))
    AND NOT EXISTS (SELECT FROM unnest(input_event_ids) AS evidence(id)
                    WHERE NOT EXISTS (SELECT FROM normalized_event e WHERE e.id=evidence.id))
);

ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS site_read ON audit_log;
CREATE POLICY site_read ON audit_log TO aegissoc_site USING (
    site_id=public.request_site_id()
    AND actor_user_id=NULLIF(current_setting('aegissoc.actor_id',true),'')::uuid
);

-- Integration configuration and health are shared system data; scoped dashboard queries see no rows.
ALTER TABLE integration_config ENABLE ROW LEVEL SECURITY;

COMMIT;

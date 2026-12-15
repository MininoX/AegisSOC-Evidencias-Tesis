public static class ReadModels
{
    public const string AuditQuery = "SELECT id,actor,host(local_ip) AS \"localIp\",host(external_ip) AS \"externalIp\",external_ip_source AS \"externalIpSource\",action,entity_type AS \"entityType\",entity_id AS \"entityId\",details,created_at AS \"createdAt\" FROM audit_log";
    public static readonly IReadOnlyDictionary<string, string> Queries = new Dictionary<string, string>
    {
        ["events"] = "SELECT id,occurred_at AS \"occurredAt\",source,asset_key AS \"assetKey\",category,severity,title,processing_status AS \"processingStatus\",acknowledged_at AS \"acknowledgedAt\",analyst_severity AS \"analystSeverity\" FROM normalized_event ORDER BY occurred_at DESC",
        ["incidents"] = "SELECT i.id,i.incident_number AS \"incidentNumber\",i.title,i.description,i.severity,i.status,i.first_seen AS \"firstSeen\",i.last_seen AS \"lastSeen\",i.assigned_to AS \"assignedTo\",i.resolution,a.asset_key AS \"assetKey\",COALESCE((SELECT array_agg(DISTINCT e.source ORDER BY e.source) FROM incident_event ie JOIN normalized_event e ON e.id=ie.event_id WHERE ie.incident_id=i.id),ARRAY[]::text[]) AS sources FROM incident i LEFT JOIN asset a ON a.id=i.asset_id ORDER BY i.last_seen DESC",
        ["assets"] = "SELECT a.id,a.asset_key AS \"assetKey\",a.site_id AS \"siteId\",a.hostname,host(a.ip_address) AS \"ipAddress\",a.asset_type AS \"assetType\",a.last_seen AS \"lastSeen\",a.metadata,COALESCE((SELECT array_agg(DISTINCT src.source ORDER BY src.source) FROM (SELECT es.source FROM asset_source es WHERE es.asset_id=a.id UNION SELECT e.source FROM normalized_event e WHERE e.asset_id=a.id OR (e.asset_id IS NULL AND e.asset_key=a.asset_key)) src),ARRAY[]::text[]) AS sources FROM asset a ORDER BY a.asset_key",
        ["integrations"] = "SELECT id,name,type,endpoint,enabled,health,last_sync AS \"lastSync\",last_event_at AS \"lastEventAt\",last_error AS \"lastError\",last_inventory_count AS \"lastInventoryCount\",config FROM integration_config ORDER BY name",
        ["rules"] = "SELECT id,rule_key AS \"ruleKey\",name,description,enabled,version,updated_at AS \"updatedAt\",rule_json AS \"ruleJson\" FROM correlation_rule ORDER BY name",
        ["users"] = "SELECT id,username,display_name AS \"displayName\",role,site_id AS \"siteId\",enabled,last_login_at AS \"lastLoginAt\",created_at AS \"createdAt\" FROM app_user ORDER BY username",
        ["audit"] = AuditQuery + " ORDER BY created_at DESC",
        ["settings"] = "SELECT key AS id,key,value,description,updated_at AS \"updatedAt\" FROM app_setting ORDER BY key",
        ["ai"] = "SELECT id,title,input_event_ids AS \"inputEventIds\",incident_id AS \"incidentId\",model_name AS \"modelName\",model_version AS \"modelVersion\",prompt_version AS \"promptVersion\",result_json AS \"resultJson\",analyst_decision AS \"analystDecision\",analyst_comment AS \"analystComment\",created_at AS \"createdAt\" FROM ai_analysis ORDER BY created_at DESC",
    };
}

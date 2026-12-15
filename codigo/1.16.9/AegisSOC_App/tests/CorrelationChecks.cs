using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
public static class CorrelationChecks
{
    public static async Task RunAsync()
    {
        var name = Environment.GetEnvironmentVariable("POSTGRES_DB"); if (name is null || !name.StartsWith("aegissoc_check_")) throw new Exception("Disposable database required");
        var db = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = int.TryParse(Environment.GetEnvironmentVariable("POSTGRES_PORT"), out var port) ? port : 5432, Database = name, Username = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "aegissoc", Password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") }.ConnectionString;
        await using var c = new NpgsqlConnection(db); await c.OpenAsync();
        async Task Exec(string sql) => await ConsoleEndpoints.QueryAsync(c, sql);
        async Task<long> Count(string sql) => await ConsoleEndpoints.ScalarAsync(c, sql, []);
        void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); }
        await Exec("UPDATE correlation_rule SET enabled=false");
        var rule = JsonSerializer.Serialize(new { templateKey = "WAZUH_HIGH_SEVERITY", sources = new[] { "wazuh" }, windowSeconds = 86400, threshold = 1, deduplicateSeconds = 900, incident = new { title = "QA deduplication", severity = "high", status = "open" } });
        var r = await ConsoleEndpoints.QueryAsync(c, "INSERT INTO correlation_rule(rule_key,name,description,enabled,rule_json) VALUES('QA_DEDUP','QA','Test',true,CAST(@json AS jsonb)) RETURNING id", [("json", rule)]); var id = (Guid)r[0]["id"]!;
        var services = new ServiceCollection().AddHttpClient().BuildServiceProvider(); var worker = new IntegrationWorker(db, services.GetRequiredService<IHttpClientFactory>(), NullLogger<IntegrationWorker>.Instance);
        await worker.EvaluateCorrelationsAsync();
        var query = $"SELECT count(*) FROM incident WHERE rule_id='{id}'"; Check(await Count(query) == 1, "correlation creates one case");
        var last = (await ConsoleEndpoints.QueryAsync(c, $"SELECT last_seen FROM incident WHERE rule_id='{id}'"))[0]["last_seen"];
        await worker.EvaluateCorrelationsAsync(); Check(await Count(query) == 1, "same evidence does not duplicate case");
        var unchanged = (await ConsoleEndpoints.QueryAsync(c, $"SELECT last_seen FROM incident WHERE rule_id='{id}'"))[0]["last_seen"];
        Check(Equals(last, unchanged), "reevaluation does not change evidence time");
        await Exec($"UPDATE incident SET status='closed' WHERE rule_id='{id}'"); await worker.EvaluateCorrelationsAsync(); Check(await Count(query) == 1, "closed case does not reopen on consumed evidence");
        await Exec("WITH raw AS (INSERT INTO raw_event(source,raw_payload) VALUES('wazuh','{}') RETURNING id) INSERT INTO normalized_event(raw_event_id,source,occurred_at,category,severity,title,fingerprint) SELECT id,'wazuh',now(),'alert','high','Fresh QA evidence',repeat('1',64) FROM raw");
        await worker.EvaluateCorrelationsAsync(); Check(await Count(query) == 2, "new evidence may create a new case after closure");
        Check(await Count($"SELECT count(*) FROM incident_event ie JOIN incident i ON i.id=ie.incident_id WHERE i.rule_id='{id}' AND i.status='open'") == 1, "new case links fresh evidence without copying consumed events");
        // A firewall packet alone is not an IDS alert, even if Wazuh knows its host.
        var crossRule = JsonSerializer.SerializeToElement(new { templateKey = "WAZUH_SURICATA_SAME_ASSET", sources = new[] { "wazuh", "pfsense-suricata" }, windowSeconds = 300, threshold = 2 });
        async Task Seed(string source, string category, string asset, string time, object data) =>
            await ConsoleEndpoints.QueryAsync(c, "WITH raw AS (INSERT INTO raw_event(source,raw_payload) VALUES(@s,'{}') RETURNING id) INSERT INTO normalized_event(raw_event_id,source,occurred_at,asset_key,category,severity,title,fingerprint,normalized_data) SELECT id,@s,CAST(@time AS timestamptz),@asset,@category,'low','Semantic QA',repeat('7',64),CAST(@data AS jsonb) FROM raw",
                [("s", source), ("category", category), ("asset", asset), ("time", time), ("data", JsonSerializer.Serialize(data))]);
        var now = DateTimeOffset.UtcNow.ToString("O");
        await Seed("wazuh", "endpoint", "semantic-host", now, new { agentName = "semantic-host", authFailure = true });
        await Seed("pfsense-suricata", "firewall", "semantic-host", now, new { action = "pass" });
        Check((await worker.SimulateAsync("QA", crossRule, default)).Count == 0, "firewall traffic cannot impersonate an IDS alert in cross-source correlation");
        await Seed("pfsense-suricata", "alert", "semantic-host", DateTimeOffset.UtcNow.AddHours(1).ToString("O"), new { });
        Check((await worker.SimulateAsync("QA", crossRule, default)).Count == 0, "future-dated evidence cannot trigger a current incident");
        await Seed("pfsense-suricata", "alert", "another-host", now, new { });
        Check((await worker.SimulateAsync("QA", crossRule, default)).Count == 0, "different assets cannot trigger a same-asset incident");
        await Seed("pfsense-suricata", "alert", "semantic-host", DateTimeOffset.UtcNow.AddMinutes(-10).ToString("O"), new { });
        Check((await worker.SimulateAsync("QA", crossRule, default)).Count == 0, "expired evidence stays outside the configured window");
        await Seed("pfsense-suricata", "alert", "semantic-host", now, new { });
        Check((await worker.SimulateAsync("QA", crossRule, default)).Single().EventCount == 2, "only actual current security signals contribute to the combined incident");
        var availabilityRule = JsonSerializer.SerializeToElement(new { templateKey = "CHECKMK_SECURITY_DOWNTIME", sources = new[] { "checkmk", "wazuh", "pfsense-suricata" }, windowSeconds = 300, threshold = 2 });
        await Seed("checkmk", "availability", "canonical-host", now, new { hostName = "checkmk-alias", serviceName = "Host", checkmkState = "DOWN" });
        await Seed("pfsense-suricata", "firewall", "canonical-host", now, new { action = "block" });
        Check((await worker.SimulateAsync("QA", availabilityRule, default)).Count == 0, "availability and firewall traffic do not fabricate a security incident");
        await Seed("wazuh", "endpoint", "canonical-host", now, new { agentName = "endpoint-alias", authFailure = true });
        Check((await worker.SimulateAsync("QA", availabilityRule, default)).Single().EventCount == 2, "availability correlation uses canonical asset identity across source aliases");
        string Ago(int seconds) => DateTimeOffset.UtcNow.AddSeconds(-seconds).ToString("O");
        await Seed("checkmk", "availability", "recovered-host", Ago(40), new { hostName = "recovered-checkmk", serviceName = "Host", checkmkState = "DOWN" });
        await Seed("checkmk", "availability", "recovered-host", Ago(20), new { hostName = "renamed-checkmk", serviceName = "Host", checkmkState = "UP" });
        await Seed("wazuh", "endpoint", "recovered-host", Ago(10), new { agentName = "recovered-host", authFailure = true });
        Check(!(await worker.SimulateAsync("QA", availabilityRule, default)).Any(m => m.Group == "recovered-checkmk|Host"), "security after recovery cannot be attached to an old outage, even across Checkmk aliases");
        await Seed("checkmk", "availability", "late-security-host", Ago(80), new { hostName = "late-checkmk", serviceName = "PING", checkmkState = "CRIT" });
        await Seed("checkmk", "availability", "late-security-host", Ago(60), new { hostName = "late-checkmk", serviceName = "PING", checkmkState = "OK" });
        await Seed("wazuh", "endpoint", "late-security-host", Ago(70), new { agentName = "late-security-host", authFailure = true });
        Check((await worker.SimulateAsync("QA", availabilityRule, default)).Single(m => m.Group == "late-checkmk|PING").EventCount == 2, "late-delivered security during the outage still correlates after recovery");
        await Seed("checkmk", "availability", "ongoing-host", Ago(20), new { hostName = "ongoing-checkmk", serviceName = "Host", checkmkState = "DOWN" });
        await Seed("checkmk", "availability", "ongoing-host", Ago(10), new { hostName = "ongoing-checkmk", serviceName = "PING", checkmkState = "OK" });
        await Seed("wazuh", "endpoint", "ongoing-host", Ago(5), new { agentName = "ongoing-host", authFailure = true });
        Check((await worker.SimulateAsync("QA", availabilityRule, default)).Single(m => m.Group == "ongoing-checkmk|Host").EventCount == 2, "recovery of a different service cannot end a host outage");
        await Seed("checkmk", "availability", "warn-host", Ago(40), new { hostName = "warn-checkmk", serviceName = "PING", checkmkState = "CRIT" });
        await Seed("checkmk", "availability", "warn-host", Ago(20), new { hostName = "warn-checkmk", serviceName = "PING", checkmkState = "WARN" });
        await Seed("wazuh", "endpoint", "warn-host", Ago(10), new { agentName = "warn-host", authFailure = true });
        Check(!(await worker.SimulateAsync("QA", availabilityRule, default)).Any(m => m.Group == "warn-checkmk|PING"), "security after a service leaves critical state cannot reuse the critical interval");
        await Seed("checkmk", "availability", "lookback-host", Ago(20), new { hostName = "lookback-checkmk", serviceName = "Host", checkmkState = "DOWN" });
        await Seed("wazuh", "endpoint", "lookback-host", Ago(40), new { agentName = "lookback-host", authFailure = true });
        var shortLookback = JsonSerializer.SerializeToElement(new { templateKey = "CHECKMK_SECURITY_DOWNTIME", sources = new[] { "checkmk", "wazuh", "pfsense-suricata" }, windowSeconds = 300, threshold = 2, match = new { securityAlertWithinSeconds = 5 } });
        Check(!(await worker.SimulateAsync("QA", shortLookback, default)).Any(m => m.Group == "lookback-checkmk|Host"), "the configured security lookback is independent of the outer event window");
        await Seed("wazuh", "endpoint", "benign-host", now, new { authFailure = false, ruleGroups = new[] { "syslog", "sshd", "authentication_success" } });
        await Seed("pfsense-suricata", "alert", "benign-host", now, new { });
        Check(!(await worker.SimulateAsync("QA", crossRule, default)).Any(m => m.Group == "benign-host"), "successful SSH login cannot impersonate an endpoint security finding beside an IDS alert");
        await Seed("checkmk", "availability", "benign-outage", now, new { hostName = "benign-checkmk", serviceName = "Host", checkmkState = "DOWN" });
        await Seed("wazuh", "endpoint", "benign-outage", now, new { authFailure = false, ruleGroups = new[] { "pam", "authentication_success" } });
        Check(!(await worker.SimulateAsync("QA", availabilityRule, default)).Any(m => m.Group == "benign-checkmk|Host"), "normal session activity cannot fabricate a security-associated outage");
        await Seed("wazuh", "endpoint", "integrity-host", now, new { authFailure = false, ruleGroups = new[] { "syscheck" } });
        await Seed("pfsense-suricata", "alert", "integrity-host", now, new { });
        Check((await worker.SimulateAsync("QA", crossRule, default)).Single(m => m.Group == "integrity-host").EventCount == 2, "low-severity file integrity findings remain valid security evidence");
        // More than 5,000 events must still cross a configured threshold above the old cap.
        await Exec($"UPDATE correlation_rule SET enabled=false WHERE id='{id}'");
        await Exec("INSERT INTO raw_event(id,source,raw_payload) SELECT md5('volume-raw'||g)::uuid,'wazuh','{}'::jsonb FROM generate_series(1,6000)g; INSERT INTO normalized_event(raw_event_id,source,occurred_at,category,severity,title,fingerprint) SELECT md5('volume-raw'||g)::uuid,'wazuh',now(),'alert','high','Volume',repeat('2',64) FROM generate_series(1,6000)g");
        var highRule = rule.Replace("\"threshold\":1", "\"threshold\":6000");
        await ConsoleEndpoints.QueryAsync(c, "INSERT INTO correlation_rule(rule_key,name,description,enabled,rule_json) VALUES('QA_VOLUME','QA','Test',true,CAST(@json AS jsonb))", [("json", highRule)]);
        await worker.EvaluateCorrelationsAsync(); Check(await Count("SELECT count(*) FROM incident i JOIN correlation_rule r ON r.id=i.rule_id WHERE r.rule_key='QA_VOLUME'") == 1, "correlation evaluates evidence beyond previous 5000-event limit");

        await Exec("WITH raw AS (INSERT INTO raw_event(source,raw_payload) VALUES('retention-test','{}') RETURNING id) INSERT INTO normalized_event(raw_event_id,source,occurred_at,received_at,category,severity,title,fingerprint) SELECT id,'retention-test',now()-interval '10 days',now()-interval '10 days','alert','low','Expired unrelated',repeat('3',64) FROM raw");
        await Exec("WITH raw AS (INSERT INTO raw_event(source,raw_payload) VALUES('retention-protected','{}') RETURNING id), e AS (INSERT INTO normalized_event(raw_event_id,source,occurred_at,received_at,category,severity,title,fingerprint) SELECT id,'retention-protected',now()-interval '10 days',now()-interval '10 days','alert','low','Protected case evidence',repeat('4',64) FROM raw RETURNING id) INSERT INTO incident_event(incident_id,event_id) SELECT (SELECT id FROM incident LIMIT 1),id FROM e");
        await Exec("WITH raw AS (INSERT INTO raw_event(source,raw_payload) VALUES('retention-ai','{}') RETURNING id), e AS (INSERT INTO normalized_event(raw_event_id,source,occurred_at,received_at,category,severity,title,fingerprint) SELECT id,'retention-ai',now()-interval '10 days',now()-interval '10 days','alert','low','Protected AI evidence',repeat('5',64) FROM raw RETURNING id) INSERT INTO ai_analysis(model_name,model_version,prompt_version,input_event_ids,result_json) SELECT 'qa','qa','qa',ARRAY[id],'{}'::jsonb FROM e");
        Environment.SetEnvironmentVariable("AEGISSOC_RETENTION_DAYS","1");
        using(var retention=new RetentionWorker(db,NullLogger<RetentionWorker>.Instance)){
            await retention.StartAsync(default);
            for(var n=0;n<100 && await Count("SELECT count(*) FROM normalized_event WHERE source='retention-test'")>0;n++)await Task.Delay(50);
            await retention.StopAsync(default);
        }
        Check(await Count("SELECT count(*) FROM normalized_event WHERE source='retention-test'")==0,"retention removes expired unrelated events");
        Check(await Count("SELECT count(*) FROM normalized_event WHERE source IN ('retention-protected','retention-ai')")==2,"retention preserves case and AI evidence");
    }
}

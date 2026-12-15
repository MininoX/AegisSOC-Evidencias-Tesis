using Npgsql;
public sealed class RetentionWorker(string db, ILogger<RetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("AEGISSOC_RETENTION_DAYS"), out var days) || days <= 0) return;
        days = Math.Clamp(days, 1, 36500);
        do
        {
            try
            {
                await using var c = new NpgsqlConnection(db); await c.OpenAsync(ct); await using var tx = await c.BeginTransactionAsync(ct);
                // Preserve every record that participates in a case or AI analysis. Work in bounded batches.
                var rows = await ConsoleEndpoints.QueryAsync(c, "WITH candidates AS (SELECT e.id,e.raw_event_id FROM normalized_event e WHERE e.received_at<now()-(@days*interval '1 day') AND NOT EXISTS(SELECT 1 FROM incident_event ie WHERE ie.event_id=e.id) AND NOT EXISTS(SELECT 1 FROM ai_analysis a WHERE e.id=ANY(a.input_event_ids)) ORDER BY e.received_at LIMIT 1000), deleted AS (DELETE FROM normalized_event e USING candidates x WHERE e.id=x.id RETURNING e.raw_event_id) DELETE FROM raw_event r USING deleted d WHERE r.id=d.raw_event_id RETURNING r.id", [("days", days)], ct);
                if (rows.Count > 0) { await ConsoleEndpoints.QueryAsync(c, "INSERT INTO audit_log(actor,action,entity_type,details) VALUES('retention','retention.cleanup','event',jsonb_build_object('count',@count,'days',@days))", [("count", rows.Count), ("days", days)], ct); logger.LogInformation("Retention removed {Count} unrelated events older than {Days} days", rows.Count, days); }
                await tx.CommitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Retention cleanup failed"); }
            await Task.Delay(TimeSpan.FromHours(1), ct);
        } while (!ct.IsCancellationRequested);
    }
}

-- Allow an administrator to analyze selected events before correlation has
-- created an incident. Event UUIDs remain stored in input_event_ids.
ALTER TABLE ai_analysis ALTER COLUMN incident_id DROP NOT NULL;

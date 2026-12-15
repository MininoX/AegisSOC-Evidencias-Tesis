export type Role = "admin" | "operator" | "viewer";
export interface Session {
  expiresAt: string | null;
  user: { id: string; username: string; displayName: string; role: Role };
}
export interface ResourceConfig {
  key: string;
  title: string;
  subtitle: string;
  endpoint: string;
  icon: string;
  adminOnly?: boolean;
  readOnly?: boolean;
  columns: string[];
}

export type ExportFormat = "csv" | "json" | "pdf";
export interface PageResult<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
  statusCounts?: Partial<Record<string, number>> | null;
}
export interface RuleTemplate {
  key: string;
  name: string;
  sources: string[];
}
export interface AnalysisJob {
  id: string;
  state: "queued" | "running" | "completed" | "failed" | "cancelled";
  result: string | null;
  error: string | null;
  createdAt: string;
  updatedAt: string;
}
export interface IncidentWrite {
  title?: string;
  description?: string;
  severity?: string;
  status?: string;
  assignedTo?: string;
  resolution?: string;
  eventIds?: string[];
}
export interface AssetWrite {
  assetKey: string;
  hostname?: string;
  ipAddress?: string;
  assetType: string;
  criticality: string;
}

import { RouterLink } from "@angular/router";
import {
  ChangeDetectorRef,
  Component,
  NgZone,
  OnDestroy,
  OnInit,
} from "@angular/core";
import { DatePipe, NgTemplateOutlet } from "@angular/common";
import { RefreshRequest } from "../core/refresh-request";
import { AuthService } from "../core/auth.service";
import { formatTime24 } from "../core/presentation";
import { ApiService } from "../core/api.service";

interface Summary {
  openIncidents: number;
  criticalEvents24h: number;
  assetsMonitored: number;
  integrationsHealthy: number;
  integrationsEnabled: number;
  recentIncidents: Record<string, any>[];
  recentEvents: Record<string, any>[];
  sourceHealth: Record<string, any>[];
}

@Component({
  selector: "app-dashboard",
  standalone: true,
  imports: [DatePipe, NgTemplateOutlet, RouterLink],
  template: `
    <div class="page-head">
      <div>
        <div class="eyebrow">VISTA GENERAL</div>
        <h1>Centro de operaciones</h1>
        <p class="muted">
          Revisa los casos que requieren atención y la evidencia recibida.
        </p>
        <small class="muted" role="status" aria-live="polite"
          >Actualización automática cada 1 s · última respuesta:
          {{ lastUpdated || "pendiente" }}</small
        >
      </div>
      <button class="btn btn-quiet" [attr.aria-busy]="loading" (click)="load()">{{ loading ? "Actualizando…" : "↻ Actualizar ahora" }}</button>
    </div>
    @if (error) {
      <div class="notice notice-warn">
        <b>API sin datos disponibles</b
        ><span
          >{{ error }} Puedes reintentar la consulta o iniciar sesión
          nuevamente.</span
        >
      </div>
    }
    <div class="metric-grid">
      <a
        class="metric-card"
        routerLink="/incidents"
        [queryParams]="{ status: 'active' }"
        ><span class="metric-icon coral">◉</span
        ><span class="metric-label">Incidentes activos</span
        ><strong>{{ summary?.openIncidents ?? "—" }}</strong
        ><small>Abiertos, investigación o contención</small></a
      >
      <a
        class="metric-card"
        routerLink="/events"
        [queryParams]="{ severity: 'critical', from: dayAgo }"
        ><span class="metric-icon amber">⚠</span
        ><span class="metric-label">Eventos críticos</span
        ><strong>{{ summary?.criticalEvents24h ?? "—" }}</strong
        ><small>Recibidos durante las últimas 24 h</small></a
      >
      <a class="metric-card" routerLink="/assets"
        ><span class="metric-icon blue">▦</span
        ><span class="metric-label">Activos registrados</span
        ><strong>{{ summary?.assetsMonitored ?? "—" }}</strong
        ><small>Equipos o direcciones observados</small></a
      >
      @if (auth.hasRole("admin")) {
        <a class="metric-card" routerLink="/integrations">
          <ng-container [ngTemplateOutlet]="connectorMetric" />
        </a>
      } @else {
        <div class="metric-card">
          <ng-container [ngTemplateOutlet]="connectorMetric" />
        </div>
      }
      <ng-template #connectorMetric>
        <span class="metric-icon green">⇄</span>
        <span class="metric-label">Conectores operativos</span>
        <strong>{{
          summary
            ? summary.integrationsHealthy + " / " + summary.integrationsEnabled
            : "—"
        }}</strong>
        <small>Operativos / habilitados</small>
      </ng-template>
    </div>
    <div class="dashboard-grid">
      <section class="panel">
        <div class="panel-head">
          <div>
            <h2>Incidentes recientes</h2>
            <p>Casos abiertos primero, por severidad y tiempo sin atender</p>
          </div>
          <a routerLink="/incidents">Ver todos →</a>
        </div>
        @if (summary?.recentIncidents?.length) {
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th class="case-column">CASO</th>
                  <th>INCIDENTE</th>
                  <th>SEVERIDAD</th>
                  <th>ESTADO</th>
                  <th>ÚLTIMA ACTIVIDAD</th>
                </tr>
              </thead>
              <tbody>
                @for (row of summary?.recentIncidents; track row["id"]) {
                  <tr>
                    <td class="case-column">#{{ row["incidentNumber"] }}</td>
                    <td>
                      <a
                        routerLink="/incidents"
                        [queryParams]="{ id: row['id'] }"
                        >{{ row["title"] }}</a
                      >
                    </td>
                    <td>
                      <span [class]="'badge ' + row['severity']">{{
                        severityName(row["severity"])
                      }}</span>
                    </td>
                    <td>{{ statusName(row["status"]) }}</td>
                    <td>{{ row["lastSeen"] | date: "dd/MM/yyyy HH:mm" }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <div class="empty-state">
            <span>◉</span><b>Sin incidentes para mostrar</b
            ><small
              >Los incidentes aparecen al detectar una condición o crear un
              caso.</small
            >
          </div>
        }
      </section>
      <section class="panel">
        <div class="panel-head">
          <div>
            <h2>Estado de fuentes</h2>
            <p>Conectividad comprobada y última sincronización</p>
          </div>
          @if (auth.hasRole("admin")) { <a routerLink="/integrations">Gestionar →</a> }
        </div>
        @if (summary?.sourceHealth?.length) {
          @for (source of summary?.sourceHealth; track source["name"]) {
            <div class="source-row">
              <span class="source-icon">◈</span
              ><span class="source-name"
                ><b>{{ source["name"] }}</b
                ><small
                  >Revisión:
                  {{
                    source["lastSync"]
                      ? (source["lastSync"] | date: "HH:mm")
                      : "pendiente"
                  }}
                  · Evento:
                  {{
                    source["lastEventAt"]
                      ? (source["lastEventAt"] | date: "HH:mm")
                      : "sin eventos recibidos"
                  }}</small
                >
                @if (
                  source["lastInventoryCount"] !== null &&
                  source["lastInventoryCount"] !== undefined
                ) {
                  <small
                    >Inventario: {{ source["lastInventoryCount"] }}
                    {{ inventoryUnit(source) }}</small
                  >
                }
                @if (source["lastError"]) {
                  <small class="integration-error"
                    >Detalle: {{ source["lastError"] }}</small
                  >
                }</span
              ><span class="health"
                ><i [class]="sourceDotClass(source)"></i
                >{{ sourceStatus(source) }}</span
              >
            </div>
          }
        } @else {
          <div class="empty-state compact">
            <span>⇄</span>
            @if (auth.hasRole("admin")) {
              <b>Sin integraciones registradas</b>
              <small>Agrega una fuente desde Integraciones.</small>
            } @else {
              <b>Sin información de fuentes disponible</b>
            }
          </div>
        }
      </section>
    </div>
    <section class="panel dashboard-events">
      <div class="panel-head">
        <div>
          <h2>Eventos recientes</h2>
          <p>
            Evidencia recibida durante las últimas 24 horas; incluye alertas y
            estados de Checkmk
          </p>
        </div>
        <a routerLink="/events">Ver eventos →</a>
      </div>
      @if (summary?.recentEvents?.length) {
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>HORA</th>
                <th>FUENTE</th>
                <th>ACTIVO</th>
                <th>SEVERIDAD</th>
                <th>EVENTO</th>
              </tr>
            </thead>
            <tbody>
              @for (event of summary?.recentEvents; track event["id"]) {
                <tr>
                  <td>{{ event["occurredAt"] | date: "dd/MM/yyyy HH:mm" }}</td>
                  <td>{{ eventSourceName(event["source"]) }}</td>
                  <td>{{ event["assetKey"] || "—" }}</td>
                  <td>
                    <span [class]="'badge ' + event['severity']">{{
                      severityName(event["severity"])
                    }}</span>
                  </td>
                  <td>
                    <a
                      routerLink="/events"
                      [queryParams]="{ id: event['id'] }"
                      >{{ event["title"] }}</a
                    >
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <div class="empty-state compact">
          <span>◈</span><b>Sin eventos recientes</b
          ><small
            >La conectividad de una fuente no genera eventos por sí sola.</small
          >
        </div>
      }
    </section>
    <div class="footnote">
      La vista consulta la API cada 1 s; los colectores revisan cada tipo de fuente
      de forma independiente, según el intervalo del servidor. “Operativa” indica que la lectura está funcionando; la hora de
      evento muestra cuándo llegó la última evidencia.
    </div>
  `,
})
export class DashboardComponent implements OnInit, OnDestroy {
  dayAgo = new Date(Date.now() - 86400000)
    .toLocaleString("sv-SE")
    .slice(0, 16)
    .replace(" ", "T");
  summary: Summary | null = null;
  error = "";
  lastUpdated = "";
  private timer?: ReturnType<typeof setInterval>;
  private refreshRequest = new RefreshRequest(() => this.cdr.markForCheck());
  get loading() { return this.refreshRequest.loading; }
  private onVisibilityChange = (): void => {
    if (document.visibilityState === "visible")
      this.zone.run(() => this.load(true));
  };
  private onWindowFocus = (): void => this.zone.run(() => this.load(true));

  constructor(
    private api: ApiService,
    public auth: AuthService,
    private zone: NgZone,
    private cdr: ChangeDetectorRef,
  ) {}

  ngOnInit(): void {
    this.load();
    this.timer = setInterval(() => {
      if (document.visibilityState === "visible")
        this.zone.run(() => this.load(true));
    }, 1_000);
    document.addEventListener("visibilitychange", this.onVisibilityChange);
    window.addEventListener("focus", this.onWindowFocus);
  }

  ngOnDestroy(): void {
    this.refreshRequest.destroy();
    if (this.timer) clearInterval(this.timer);
    document.removeEventListener("visibilitychange", this.onVisibilityChange);
    window.removeEventListener("focus", this.onWindowFocus);
  }

  load(background = false): void {
    if (background && this.loading) return;
    this.error = "";
    this.refreshRequest.run(this.api.get<Summary>("dashboard", "summary"), {
      next: (value) => {
        this.summary = value;
        this.lastUpdated = formatTime24(new Date());
        this.cdr.markForCheck();
      },
      error: () => {
        this.error = "No fue posible actualizar el resumen. Reintenta; si persiste, revisa la conexión con el servidor.";
        this.cdr.markForCheck();
      },
    }, background);
  }

  sourceStatus(source: Record<string, any>): string {
    if (!source["enabled"]) return "Deshabilitada";
    switch (source["health"]) {
      case "healthy":
        return "Operativa";
      case "degraded":
        return "Degradada";
      case "offline":
        return "Sin conexión";
      default:
        return "Sin verificar";
    }
  }

  sourceDotClass(source: Record<string, any>): string {
    if (!source["enabled"]) return "idle";
    switch (source["health"]) {
      case "healthy":
        return "up";
      case "degraded":
        return "warn";
      case "offline":
        return "down";
      default:
        return "idle";
    }
  }

  inventoryUnit(source: Record<string, any>): string {
    return source["type"] === "vmware" ? "VMs" : "hosts";
  }

  eventSourceName(source: unknown): string {
    return (
      (
        {
          "pfsense-suricata": "pfSense / Suricata",
          wazuh: "Wazuh",
          checkmk: "Checkmk",
          vmware: "VMware",
        } as Record<string, string>
      )[String(source)] || String(source || "—")
    );
  }

  statusName(status: unknown): string {
    return (
      (
        {
          open: "Abierto",
          investigating: "En investigación",
          contained: "Contenido",
          resolved: "Resuelto",
          closed: "Cerrado",
        } as Record<string, string>
      )[String(status)] || String(status || "—")
    );
  }

  severityName(severity: unknown): string {
    return (
      (
        {
          critical: "Crítica",
          high: "Alta",
          medium: "Media",
          low: "Baja",
          informational: "Informativa",
        } as Record<string, string>
      )[String(severity)] || String(severity || "—")
    );
  }
}

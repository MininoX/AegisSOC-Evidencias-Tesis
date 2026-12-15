import { Component, OnDestroy, OnInit } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { Subscription, timeout } from "rxjs";
import { ApiService } from "../core/api.service";
import { AuthService } from "../core/auth.service";
import { apiError, display } from "../core/presentation";
@Component({
  selector: "app-reports",
  standalone: true,
  imports: [FormsModule],
  template: `
    <div class="page-head">
      <div>
        <div class="eyebrow">ANÁLISIS Y EVIDENCIA</div>
        <h1>Reportes</h1>
        <p class="muted">
          Revisa los resultados antes de descargar. Los tres formatos usan los
          mismos filtros.
        </p>
      </div>
    </div>
    <section class="panel">
      <div class="form-grid">
        <label
          >Contenido<select [(ngModel)]="kind" (ngModelChange)="reset()">
            @for (r of visibleReports; track r.key) {
              <option [value]="r.key">{{ r.name }}</option>
            }
          </select></label
        >
        <label
          >Buscar<input
            type="search"
            [(ngModel)]="search"
            (ngModelChange)="resetPreview()"
            placeholder="Título, nombre o identificador"
        /></label>
        <label
          >Desde<input
            type="date"
            [attr.max]="to || null"
            [(ngModel)]="from"
            (ngModelChange)="resetPreview()" /></label
        ><label
          >Hasta<input
            type="date"
            [attr.min]="from || null"
            [(ngModel)]="to"
            (ngModelChange)="resetPreview()"
        /></label>
        @if (kind === "events") {
          <label>Tipo de evento<select [(ngModel)]="category" (ngModelChange)="resetPreview()">
            <option value="">Todos</option>
            <option value="alert">Alertas de seguridad</option>
            <option value="firewall">Tráfico del firewall</option>
            <option value="endpoint">Seguridad de equipos</option>
            <option value="availability">Disponibilidad</option>
            <option value="virtualization">Virtualización</option>
          </select></label>
        }
        @if (kind !== "audit") {
          <label
            >Fuente<select
              [(ngModel)]="source"
              (ngModelChange)="loadAssets()"
            >
              <option value="">Todas</option>
              <option value="wazuh">Wazuh</option>
              <option value="pfsense-suricata">pfSense / Suricata</option>
              <option value="checkmk">Checkmk</option>
              <option value="vmware">VMware</option>
            </select></label
          >
          @if (kind !== "assets") {
          <label
            >Severidad<select [(ngModel)]="severity" (ngModelChange)="resetPreview()">
              <option value="">Todas</option>
              <option value="critical">Crítica</option>
              <option value="high">Alta</option>
              <option value="medium">Media</option>
              <option value="low">Baja</option>
              <option value="informational">Informativa</option>
              <option value="unknown">Sin clasificar</option>
            </select></label
          >
          }
          <label>Identificador exacto del activo
            <select [(ngModel)]="asset" (ngModelChange)="resetPreview()" [disabled]="assetsLoading">
              <option value="">{{ assetsLoading ? "Cargando activos…" : "Todos los activos" }}</option>
              @for (key of assets; track key) {
                <option [value]="key">{{ key }}</option>
              }
            </select>
            @if (assetError) {
              <small role="status">{{ assetError }}</small>
              <button class="btn btn-quiet" type="button" (click)="loadAssets()">Reintentar</button>
            } @else if (!assetsLoading && !assets.length) {
              <small>No hay activos disponibles para esta fuente.</small>
            }
          </label>
        }
      </div>
      <p class="filter-hint">
        Zona horaria: {{ timezone }}. {{ periodDescription }} El periodo incluye los días Desde y Hasta completos.
      </p>
      <div class="head-actions">
        <button class="btn btn-primary" [disabled]="busy" (click)="preview()">
          {{ busy ? "Consultando…" : "Vista previa" }}</button
        ><button class="btn btn-quiet" (click)="clear()">
          Limpiar filtros
        </button>
      </div>
    </section>
    @if (message) {
      <div
        class="notice"
        [class.notice-warn]="failed"
        [attr.role]="failed ? 'alert' : 'status'"
      >
        {{ message }}
      </div>
    }
    @if (previewed) {
      <section class="panel">
        <h2>{{ total }} registros coinciden</h2>
        <p class="muted">
          La vista previa muestra los primeros 10 resultados en orden de
          descarga, con los más recientes primero.
        </p>
        @if (rows.length) {
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  @for (key of columns; track key) {
                    <th>{{ key }}</th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (row of rows; track row["id"]) {
                  <tr>
                    @for (key of columns; track key) {
                      <td>{{ display(key, row[key]) }}</td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <p>No hay coincidencias con estos filtros.</p>
        }
        @if (total) {
          <div class="form-grid">
            <label>Desde el registro
              <input type="number" min="1" [max]="total" step="1"
                [(ngModel)]="recordFrom" [disabled]="busy" />
            </label>
            <label>Hasta el registro
              <input type="number" min="1" [max]="total" step="1"
                [(ngModel)]="recordTo" [disabled]="busy" />
            </label>
          </div>
          <p class="filter-hint">
            Elige cualquier intervalo dentro de los {{ total }} resultados.
            Ambos registros se incluyen. Máximo 5.000 registros por descarga.
          </p>
          @if (rangeError) {
            <p class="error-box" role="alert">{{ rangeError }}</p>
          }
        }
        <div class="report-actions">
          <button
            class="btn btn-quiet"
            [disabled]="busy || !total || !!rangeError"
            (click)="download('csv')"
          >
            Hoja de cálculo (CSV)</button
          ><button
            class="btn btn-quiet"
            [disabled]="busy || !total || !!rangeError"
            (click)="download('json')"
          >
            Datos (JSON)</button
          ><button
            class="btn btn-primary"
            [disabled]="busy || !total || !!rangeError"
            (click)="download('pdf')"
          >
            Documento (PDF)
          </button>
        </div>
        <p class="footnote">
          PDF incluye filtros, periodo, zona y conteo. JSON incluye metadatos y
          datos fieles. CSV aplica protección para reducir la interpretación de
          fórmulas al abrirlo en hojas de cálculo.
        </p>
      </section>
    }
  `,
})
export class ReportsComponent implements OnInit, OnDestroy {
  kind = "incidents";
  search = "";
  from = "";
  to = "";
  source = "";
  severity = "";
  category = "";
  asset = "";
  timezone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  message = "";
  failed = false;
  busy = false;
  previewed = false;
  rows: Record<string, any>[] = [];
  total = 0;
  recordFrom: number | null = null;
  recordTo: number | null = null;
  display = display;
  private subscriptions = new Subscription();
  private request?: Subscription;
  private assetsRequest?: Subscription;
  readonly exportLimit = 5000;
  assets: string[] = [];
  assetsLoading = false;
  assetError = "";
  reports = [
    { key: "incidents", name: "Incidentes y seguimiento" },
    { key: "events", name: "Eventos y evidencia" },
    { key: "assets", name: "Inventario de activos" },
    { key: "audit", name: "Actividad administrativa" },
  ];
  constructor(
    private api: ApiService,
    private auth: AuthService,
  ) {}
  ngOnInit() {
    this.loadAssets();
  }
  loadAssets() {
    this.resetPreview();
    this.asset = "";
    this.assets = [];
    this.assetError = "";
    this.assetsRequest?.unsubscribe();
    this.assetsLoading = this.kind !== "audit";
    if (!this.assetsLoading) return;
    this.assetsRequest = this.api.list<string>(`facets/${this.kind}/assets`, { source: this.source })
      .pipe(timeout(20000)).subscribe({
        next: (assets) => {
          this.assets = assets;
          this.assetsLoading = false;
        },
        error: (error) => {
          this.assetError = apiError(error, "No se pudo cargar la lista de activos.");
          this.assetsLoading = false;
        },
      });
  }
  get visibleReports() {
    return this.auth.hasRole("admin")
      ? this.reports
      : this.reports.map((r) => r.key === "audit" ? { ...r, name: "Mi actividad" } : r);
  }
  get columns() {
    return this.rows.length
      ? Object.keys(this.rows[0])
          .filter(
            (k) =>
              ![
                "id",
                "description",
                "metadata",
                "resolution",
                "details",
              ].includes(k),
          )
          .slice(0, 6)
      : [];
  }
  get periodDescription() {
    return (
      {
        events: "Periodo según fecha del evento.",
        incidents: "Periodo según última evidencia del caso.",
        assets: "Periodo según última observación del activo.",
        audit: "Periodo según fecha de la acción.",
      } as Record<string, string>
    )[this.kind];
  }
  get rangeError() {
    if (!this.total) return "";
    const { recordFrom: from, recordTo: to } = this;
    if (from === null || to === null || !Number.isSafeInteger(from) ||
        !Number.isSafeInteger(to) || from < 1 || to < from || to > this.total)
      return `Ingresa un intervalo válido entre 1 y ${this.total}.`;
    if (to - from + 1 > this.exportLimit) return "El intervalo puede incluir hasta 5.000 registros.";
    return "";
  }
  private query() {
    if (this.from && this.to && this.from > this.to)
      throw Error("Desde debe ser anterior o igual a Hasta.");
    return {
      search: this.search,
      fromDate: this.from,
      toDate: this.to,
      source: this.source,
      severity: this.kind === "assets" ? "" : this.severity,
      category: this.kind === "events" ? this.category : "",
      asset: this.asset,
      timezone: this.timezone,
    };
  }
  preview() {
    try {
      const q = this.query();
      this.busy = true;
      this.failed = false;
      this.message = "";
      this.request?.unsubscribe();
      this.request = this.api
        .browse(this.kind, { ...q, pageSize: "10" })
        .pipe(timeout(20000))
        .subscribe({
          next: (r) => {
            this.rows = r.items;
            this.total = r.total;
            this.recordFrom = r.total ? 1 : null;
            this.recordTo = Math.min(r.total, this.exportLimit) || null;
            this.previewed = true;
            this.busy = false;
          },
          error: (e) => {
            this.busy = false;
            this.failed = true;
            this.message = apiError(e);
          },
        });
    } catch (e: any) {
      this.failed = true;
      this.message = e.message;
    }
  }
  download(format: "csv" | "json" | "pdf") {
    const { recordFrom: from, recordTo: to, kind } = this;
    if (this.busy || !this.previewed || this.rangeError || from === null || to === null) return;
    try {
      const range = { recordFrom: String(from), recordTo: String(to) };
      const expectedCount = to - from + 1;
      this.busy = true;
      this.failed = false;
      this.message = "Generando reporte…";
      this.subscriptions.add(
        this.api.reportRange(kind, format, { ...this.query(), ...range }).subscribe({
          next: (r) => {
            this.busy = false;
            if (!r.body || r.headers.get("X-Export-Count") !== String(expectedCount) ||
                r.headers.get("X-Export-Truncated") !== "false") {
              this.failed = true;
              this.message = "El servidor devolvió un intervalo distinto. Actualiza la vista previa y vuelve a intentarlo.";
              return;
            }
            const url = URL.createObjectURL(r.body);
            const a = document.createElement("a");
            a.href = url;
            a.download = `aegissoc-${kind}-${new Date().toISOString().slice(0, 10)}-${from}-${to}.${format}`;
            a.click();
            setTimeout(() => URL.revokeObjectURL(url), 1000);
            this.message = `Reporte descargado: ${expectedCount} registros.`;
          },
          error: async (e) => {
            let detail = e.error;
            if (detail instanceof Blob) {
              try { detail = JSON.parse(await detail.text()); } catch { detail = null; }
            }
            this.busy = false;
            this.failed = true;
            this.message = apiError(
              { status: e.status, error: detail },
              e.status === 404 ? "La API de reportes necesita actualizarse. Vuelve a intentarlo tras reiniciar el servicio." :
                "No pudimos generar el reporte. Revisa los filtros y reintenta.",
            );
          },
        }),
      );
    } catch (e: any) {
      this.busy = false;
      this.failed = true;
      this.message = e.message;
    }
  }
  resetPreview() {
    this.previewed = false;
    this.request?.unsubscribe();
    this.busy = false;
  }
  reset() {
    this.source = this.severity = this.category = "";
    this.loadAssets();
    this.message = "";
  }
  clear() {
    this.search =
      this.from =
      this.to =
      this.source =
      this.severity =
      this.category =
        "";
    this.loadAssets();
    this.message = "";
  }
  ngOnDestroy() {
    this.assetsRequest?.unsubscribe();
    this.subscriptions.unsubscribe();
    this.request?.unsubscribe();
  }
}

import {
  Component,
  EventEmitter,
  Input,
  Output,
  OnChanges,
  OnDestroy,
} from "@angular/core";
import { NgTemplateOutlet } from "@angular/common";
import { FormsModule } from "@angular/forms";
import { RouterLink } from "@angular/router";
import { Subscription, timeout } from "rxjs";
import { ApiService } from "../core/api.service";
import { apiError, display, label } from "../core/presentation";
@Component({
  selector: "app-resource-detail",
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, RouterLink],
  template: `
    @if (data) {
      <dl class="detail-grid">
        @for (key of recordKeys; track key) {
          <div>
            <dt>{{ label(key) }}</dt>
            <dd
              [class]="
                key === 'severity' || key === 'criticality'
                  ? 'badge ' + record[key]
                  : ''
              "
            >
              {{ display(key, record[key]) }}
            </dd>
          </div>
        }
      </dl>
      @if (resource === "rules") {
        <section class="detail-section">
          <h3>Condición de detección</h3>
          <p>{{ ruleDescription }}</p>
          <p class="muted">
            Agrupación y criterios definidos por la plantilla. El umbral se
            aplica a los eventos de cada grupo.
          </p>
        </section>
      }
      @if (resource === "ai") {
        <section class="detail-section analysis-report-actions">
          @if (canExport) {
          <div class="head-actions">
            <button type="button" class="btn btn-primary" [disabled]="downloading" (click)="downloaded.emit()">
              {{ downloading ? "Descargando…" : "Descargar este informe en PDF" }}
            </button>
          </div>
          }
          @if (canEdit) {
            <label>Nombre del análisis<input [(ngModel)]="analysisTitle" maxlength="240" /></label>
            <button type="button" class="btn btn-quiet" [disabled]="busy || !analysisTitle.trim() || analysisTitle.trim() === record['title']"
              (click)="renamed.emit(analysisTitle.trim())">Guardar nombre</button>
          }
        </section>
        <section class="detail-section">
          <h3>Resumen del análisis</h3>
          <ng-container [ngTemplateOutlet]="analysisSummary"
            [ngTemplateOutletContext]="{ $implicit: record }" />
          @if (record["incidentId"]) {
            <a
              routerLink="/incidents"
              [queryParams]="{ id: record['incidentId'] }"
              (click)="navigated.emit()"
              >Abrir incidente relacionado →</a
            >
          }
          @if (canEdit) {
            <label
              >Observaciones del analista<textarea
                [(ngModel)]="reviewComment"
                rows="3"
                maxlength="4000"
              ></textarea>
            </label>
            <div class="head-actions">
              <button
                class="btn btn-primary"
                [disabled]="busy"
                (click)="
                  reviewed.emit({
                    decision: 'accepted',
                    comment: reviewComment,
                  })
                "
              >
                Aceptar análisis</button
              ><button
                class="btn btn-quiet"
                [disabled]="busy"
                (click)="
                  reviewed.emit({
                    decision: 'rejected',
                    comment: reviewComment,
                  })
                "
              >
                Rechazar</button
              ><button
                class="btn btn-quiet"
                [disabled]="busy"
                (click)="
                  reviewed.emit({ decision: 'edited', comment: reviewComment })
                "
              >
                Guardar observaciones
              </button>
            </div>
          }
        </section>
      }
      @if (resource === "events" || resource === "incidents") {
        @if (data["analysisPreview"]; as analysis) {
          <div class="detail-section">
            <button type="button" class="btn btn-primary" [attr.aria-expanded]="analysisExpanded"
              aria-controls="related-analysis-preview" (click)="analysisExpanded = !analysisExpanded">
              {{ analysisExpanded ? "Ocultar análisis" : "Ver análisis" }}
            </button>
            <section id="related-analysis-preview" [hidden]="!analysisExpanded" class="detail-section">
              @if (analysisExpanded) {
                <h3>{{ analysis["title"] || "Vista previa del análisis IA" }}</h3>
                <p class="muted">{{ display("createdAt", analysis["createdAt"]) }} · {{ analysis["modelName"] }}</p>
                <ng-container [ngTemplateOutlet]="analysisSummary"
                  [ngTemplateOutletContext]="{ $implicit: analysis }" />
                <a routerLink="/ai" [queryParams]="{ id: analysis['id'] }" (click)="navigated.emit()">
                  Abrir análisis completo →
                </a>
              }
            </section>
          </div>
        } @else if (canOperate) {
          <div class="detail-section head-actions">
            <button type="button" class="btn btn-primary" [disabled]="busy"
              (click)="analysisRequested.emit()">
              Generar análisis IA
            </button>
          </div>
        }
      }
      @if (resource === "events" && canOperate) {
        <section class="detail-section">
          <h3>Revisión de la alerta</h3>
          <label>Severidad asignada<select [(ngModel)]="triageSeverity">
            <option value="">Selecciona una severidad</option>
            @for (level of severityLevels; track level) {
              <option [value]="level">{{ display("severity", level) }}</option>
            }
          </select></label>
          <div class="head-actions">
            <button type="button" class="btn btn-quiet" [disabled]="busy || !!record['acknowledgedAt']"
              (click)="triaged.emit({ acknowledge: true })">
              {{ record["acknowledgedAt"] ? "Alerta reconocida" : "Reconocer alerta" }}
            </button>
            <button type="button" class="btn btn-primary" [disabled]="busy || !triageSeverity || triageSeverity === record['analystSeverity']"
              (click)="triaged.emit({ severity: triageSeverity })">Guardar clasificación</button>
          </div>
        </section>
      }
      @if (resource === "incidents" && canOperate) {
        <section class="detail-section">
          <h3>Vincular evidencia</h3>
          <label>Buscar eventos<input type="search" [(ngModel)]="evidenceSearch"
            placeholder="Título o identificador" (ngModelChange)="clearEvidenceResults()" /></label>
          <button type="button" class="btn btn-quiet" [disabled]="evidenceLoading || !evidenceSearch.trim()"
            (click)="findEvidence()">Buscar</button>
          @if (evidenceError) { <p role="status">{{ evidenceError }}</p> }
          @if (evidenceResults.length) {
            <label>Evento<select [(ngModel)]="evidenceId">
              <option value="">Selecciona un evento</option>
              @for (event of evidenceResults; track event["id"]) {
                <option [value]="event['id']">{{ event["title"] }} · {{ display("occurredAt", event["occurredAt"]) }}</option>
              }
            </select></label>
            <button type="button" class="btn btn-primary" [disabled]="busy || !evidenceId"
              (click)="evidenceAdded.emit(evidenceId)">Vincular evento</button>
          }
        </section>
      }
      @if (resource === "incidents" && canEdit) {
        <section class="detail-section">
          <h3>Siguiente paso</h3>
          <div class="head-actions">
            @for (action of incidentActions; track action.status) {
              <button
                class="btn btn-quiet"
                [disabled]="busy || record['status'] === action.status"
                (click)="statusChanged.emit(action.status)"
              >
                {{ action.title }}
              </button>
            }
          </div>
          <p class="muted">
            Para documentar la resolución, usa Editar y completa el campo
            Resolución.
          </p>
        </section>
      }
      @if (data["events"]) {
        <section class="detail-section">
          <h3>Evidencia relacionada</h3>
          <p class="muted">
            {{
              data["eventCount"] !== undefined
                ? "Se muestran hasta 200 de " + data["eventCount"] + " eventos."
                : "Hasta 100 eventos recientes."
            }}
          </p>
          @for (event of data["events"]; track event["id"]) {
            <a
              class="related-row"
              routerLink="/events"
              [queryParams]="{ id: event['id'] }"
              (click)="navigated.emit()"
              ><span class="badge" [class]="'badge ' + event['severity']">{{
                display("severity", event["severity"])
              }}</span
              ><span
                >{{ event["title"]
                }}<small
                  >{{ display("source", event["source"]) }} ·
                  {{ display("occurredAt", event["occurredAt"]) }}</small
                ></span
              ><span>→</span></a
            >
          } @empty {
            <p>No hay eventos asociados.</p>
          }
        </section>
      }
      @if (data["incidents"]) {
        <section class="detail-section">
          <h3>Incidentes relacionados</h3>
          @for (incident of data["incidents"]; track incident["id"]) {
            <a
              class="related-row"
              routerLink="/incidents"
              [queryParams]="{ id: incident['id'] }"
              (click)="navigated.emit()"
              >#{{ incident["incidentNumber"] }} · {{ incident["title"] }} ·
              {{ display("status", incident["status"]) }} →</a
            >
          } @empty {
            <p>No hay incidentes asociados.</p>
          }
        </section>
      }
      @if (resource === "incidents") {
        <section class="detail-section">
          <h3>Bitácora del caso</h3>
          @if (canOperate) {
            <label
              >Agregar comentario<textarea
                [(ngModel)]="comment"
                rows="3"
                maxlength="4000"
                placeholder="Observación, comprobación realizada o siguiente paso"
              ></textarea></label
            ><button
              class="btn btn-primary"
              [disabled]="busy || !comment.trim()"
              (click)="commented.emit(comment); comment = ''"
            >
              Agregar comentario
            </button>
          }
          @for (entry of data["comments"]; track entry["id"]) {
            <article class="timeline-entry">
              <b>{{ entry["actor"] }}</b
              ><small>{{ display("createdAt", entry["createdAt"]) }}</small>
              <p>{{ entry["body"] }}</p>
            </article>
          }
          @for (entry of data["timeline"]; track $index) {
            <article class="timeline-entry">
              <b>{{ actionName(entry["action"]) }}</b
              ><small
                >{{ entry["actor"] }} ·
                {{ display("createdAt", entry["createdAt"]) }}</small
              >
            </article>
          }
        </section>
        @if (data["analyses"]?.length) {
          <section class="detail-section">
            <h3>Análisis IA relacionados</h3>
            @for (a of data["analyses"]; track a["id"]) {
              <a
                class="related-row"
                routerLink="/ai"
                [queryParams]="{ id: a['id'] }"
                (click)="navigated.emit()"
                >{{ a["title"] || a["modelName"] }} ·
                {{ display("createdAt", a["createdAt"]) }} →</a
              >
            }
          </section>
        }
      }
      @if (data["telemetry"]?.length) {
        <section class="detail-section">
          <h3>Diagnóstico de recepción</h3>
          @for (t of data["telemetry"]; track $index) {
            <p>
              Bytes pendientes: {{ t["backlogBytes"] }} · Errores de formato
              acumulados: {{ t["parseErrors"] }}
            </p>
            <small>{{ display("updatedAt", t["updatedAt"]) }}</small>
          }
        </section>
      }
      @if (data["evidence"]) {
        <section class="detail-section">
          @if (networkFields.length) {
            <h3>Conexión observada</h3>
            <dl class="detail-grid">
              @for (key of networkFields; track key) {
                <div><dt>{{ label(key) }}</dt><dd>{{ display(key, normalized[key]) }}</dd></div>
              }
            </dl>
          }
          <h3>Descripción del evento</h3>
          <p>
            {{
              data["evidence"]["description"] || "Sin descripción adicional."
            }}
          </p>
          <details>
            <summary>Evidencia original y normalizada</summary>
            <pre>{{ json(data["evidence"]) }}</pre>
          </details>
        </section>
      }
      <details class="detail-section">
        <summary>Información técnica del registro</summary>
        <pre>{{ json(record) }}</pre>
      </details>
    }
    <ng-template #analysisSummary let-analysis>
      @let ai = analysisResult(analysis["resultJson"]);
      <p>{{ ai["summary"] || "Sin resumen disponible." }}</p>
      @for (section of aiSections; track section.key) {
        @if (ai[section.key]?.length) {
          <h4>{{ section.title }}</h4>
          <ul>
            @for (item of ai[section.key]; track $index) {
              <li>{{ item }}</li>
            }
          </ul>
        }
      }
      <p class="muted">
        Confianza declarada por el modelo: {{ confidence(ai["confidence"]) }}. Requiere
        revisión humana; no ejecuta acciones.
      </p>
    </ng-template>
  `,
})
export class ResourceDetailComponent implements OnChanges, OnDestroy {
  ngOnChanges(changes: any) {
    if (changes.data) {
      this.analysisExpanded = false;
      this.analysisTitle = this.record["title"] || "";
      this.reviewComment = this.record["analystComment"] || "";
      this.comment = "";
      this.triageSeverity = this.record["analystSeverity"] || "";
      this.evidenceSearch = "";
      this.clearEvidenceResults();
    }
  }
  @Input() data: Record<string, any> | null = null;
  @Input() resource = "";
  @Input() canEdit = false;
  @Input() canOperate = false;
  @Input() canExport = false;
  analysisExpanded = false;
  @Output() analysisRequested = new EventEmitter<void>();
  @Output() triaged = new EventEmitter<{ acknowledge?: true; severity?: string }>();
  @Output() evidenceAdded = new EventEmitter<string>();
  readonly severityLevels = ["informational", "low", "medium", "high", "critical", "unknown"];
  triageSeverity = "";
  evidenceSearch = "";
  evidenceId = "";
  evidenceError = "";
  evidenceLoading = false;
  evidenceResults: Record<string, any>[] = [];
  private evidenceRequest?: Subscription;

  constructor(private api: ApiService) {}

  clearEvidenceResults() {
    this.evidenceRequest?.unsubscribe();
    this.evidenceResults = [];
    this.evidenceId = "";
    this.evidenceError = "";
    this.evidenceLoading = false;
  }
  findEvidence() {
    this.clearEvidenceResults();
    this.evidenceLoading = true;
    this.evidenceRequest = this.api.browse("events", { search: this.evidenceSearch.trim(), pageSize: "25" })
      .pipe(timeout(20000)).subscribe({
        next: ({ items }) => {
          this.evidenceResults = items;
          this.evidenceLoading = false;
          if (!items.length) this.evidenceError = "No se encontraron eventos.";
        },
        error: (error) => {
          this.evidenceLoading = false;
          this.evidenceError = apiError(error);
        },
      });
  }
  ngOnDestroy() {
    this.evidenceRequest?.unsubscribe();
  }
  @Input() busy = false;
  @Input() downloading = false;
  @Output() downloaded = new EventEmitter<void>();
  @Output() renamed = new EventEmitter<string>();
  analysisTitle = "";
  @Output() commented = new EventEmitter<string>();
  @Output() statusChanged = new EventEmitter<string>();
  @Output() reviewed = new EventEmitter<{
    decision: string;
    comment: string;
  }>();
  @Output() navigated = new EventEmitter<void>();
  display = display;
  label = label;
  json = (v: unknown) => JSON.stringify(v, null, 2);
  comment = "";
  reviewComment = "";
  aiSections = [
    { key: "findings", title: "Hallazgos" },
    { key: "recommendations", title: "Recomendaciones para revisión" },
    { key: "limitations", title: "Limitaciones" },
  ];
  incidentActions = [
    { status: "investigating", title: "Investigar" },
    { status: "contained", title: "Marcar contenido" },
    { status: "resolved", title: "Resolver" },
    { status: "closed", title: "Cerrar caso" },
  ];
  get record() {
    return this.data?.["record"] || {};
  }
  get normalized(): Record<string, any> {
    const value = this.data?.["evidence"]?.["normalizedData"];
    try { return typeof value === "string" ? JSON.parse(value) : value || {}; }
    catch { return {}; }
  }
  get networkFields() {
    return ["srcIp", "srcPort", "dstIp", "dstPort", "protocol", "signatureId", "classification", "action"]
      .filter(key => this.normalized[key] !== undefined && this.normalized[key] !== null);
  }
  get recordKeys() {
    return Object.keys(this.record).filter(
      (k) =>
        ![
          "id",
          "resultJson",
          "inputEventIds",
          "ruleJson",
          "config",
          "metadata",
          ...(this.resource === "assets" ? ["criticality"] : []),
          "incidentId",
        ].includes(k),
    );
  }
  analysisResult(v: unknown): Record<string, any> {
    try {
      const result = typeof v === "string" ? JSON.parse(v) : v;
      return result && typeof result === "object" ? result : {};
    } catch {
      return { summary: v };
    }
  }
  confidence(value: unknown) {
    const n = typeof value === "number" ? value : NaN;
    return Number.isFinite(n) && n >= 0 && n <= 1
      ? `${Math.round(n * 100)}%`
      : "No disponible";
  }
  get ruleDescription() {
    let r = this.record["ruleJson"] || {};
    if (typeof r === "string") r = JSON.parse(r);
    return `Cuando la plantilla ${r.templateKey || this.record["ruleKey"]} reúna ${r.threshold ?? 1} evento(s) en ${r.windowSeconds ?? 300} segundos, generará “${r.incident?.title || this.record["name"]}” con severidad ${display("severity", r.incident?.severity)}. Las repeticiones se agrupan durante ${r.deduplicateSeconds ?? 900} segundos.`;
  }
  actionName(action: string) {
    return (
      (
        {
          "incident.create": "Caso creado",
          "incident.update": "Caso actualizado",
          "incident.close": "Caso cerrado",
          "incident.comment": "Comentario agregado",
          "incident.evidence.add": "Evidencia vinculada",
          "rule.fire": "Detección automática",
        } as Record<string, string>
      )[action] || action
    );
  }
}

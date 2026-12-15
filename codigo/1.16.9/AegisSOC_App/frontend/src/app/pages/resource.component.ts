import { ChangeDetectorRef, Component, OnDestroy, OnInit } from "@angular/core";
import { ActivatedRoute, Router, RouterLink } from "@angular/router";
import { FormsModule } from "@angular/forms";
import { Subscription, combineLatest, timeout } from "rxjs";
import { RefreshRequest } from "../core/refresh-request";
import { AnalysisTracker } from "../core/analysis-tracker.service";
import { ApiService } from "../core/api.service";
import { AuthService } from "../core/auth.service";
import { AnalysisJob, ResourceConfig } from "../core/models";
import { RESOURCES } from "../core/resources";
import { apiError, display, label, isoDate, formatTime24 } from "../core/presentation";
import { DialogComponent } from "../shared/dialog.component";
import { ResourceFormComponent } from "../shared/resource-form.component";
import { ResourceDetailComponent } from "../shared/resource-detail.component";
@Component({
  selector: "app-resource",
  standalone: true,
  imports: [
    FormsModule,
    RouterLink,
    DialogComponent,
    ResourceFormComponent,
    ResourceDetailComponent,
  ],
  templateUrl: "./resource.component.html",
  styleUrl: "./resource.component.scss",
})
export class ResourceComponent implements OnInit, OnDestroy {
  auditActor = "";
  auditUsers: string[] = [];
  aiTitle = "";
  downloadingId = "";
  sessionTimeoutSeconds = 1800;
  sessionNeverExpires = false;
  sessionSettingsDirty = false;
  sessionSettingsLoaded = false;
  sessionSaving = false;
  sessionError = "";
  sources: string[] = [];
  config?: ResourceConfig;
  rows: Record<string, any>[] = [];
  total = 0;
  page = 1;
  pageSize = 50;
  search = "";
  severity = "";
  category = "";
  source = "";
  status = "";
  readonly incidentTabs = ["investigating", "open", "contained", "resolved", "closed", "active", "analyzed"];
  readonly eventTabs = ["", "analyzed"];
  statusCounts: Partial<Record<string, number>> | null = null;
  readonly periodBounds = [
    { key: "from", label: "Desde" },
    { key: "to", label: "Hasta" },
  ] as const;
  periodTimeError = "";
  from = "";
  to = "";
  asset = "";
  sort = "";
  direction = "desc";
  error = "";
  notice = "";
  simulation = "";
  private refreshRequest = new RefreshRequest(() => this.cdr.markForCheck());
  get loading() { return this.refreshRequest.loading; }
  lastUpdated = "";
  modal: "" | "create" | "edit" | "detail" | "ai" | "delete" = "";
  record: Record<string, any> = {};
  detail: Record<string, any> | null = null;
  templates: any[] = [];
  sites: { id: string; name: string; organization: string }[] = [];
  formError = "";
  saving = false;
  detailLoading = false;
  exporting = false;
  aiMode = "event";
  choices: Record<string, any>[] = [];
  choice = "";
  choiceSearch = "";
  aiChoiceLoading = false;
  exportFormat: "csv" | "json" | "pdf" = "csv";
  display = display;
  label = label;
  private subscriptions = new Subscription();
  private detailSub?: Subscription;
  private facetsSub?: Subscription;
  private choicesSub?: Subscription;
  private timer?: ReturnType<typeof setInterval>;
  private searchTimer?: ReturnType<typeof setTimeout>;
  private currentKey = "";
  private detailId = "";
  private focus = () => {
    if (document.visibilityState === "visible" && !this.modal) this.refresh(true);
  };
  constructor(
    private route: ActivatedRoute,
    private router: Router,
    private api: ApiService,
    private analyses: AnalysisTracker,
    public auth: AuthService,
    private cdr: ChangeDetectorRef,
  ) {}
  get canEdit() {
    return !this.config?.readOnly && (
      this.auth.hasRole("admin") ||
      (this.config?.key === "incidents" && this.auth.hasRole("operator"))
    );
  }
  canEditRow(row: Record<string, any>) {
    return this.canEdit && (this.config?.key !== "incidents" ||
      row["severity"] !== "critical" || this.auth.hasRole("admin"));
  }
  get canExport() {
    return this.auth.hasRole("operator") && this.config?.key !== "settings";
  }
  get canAnalyse() {
    return this.auth.hasRole("operator") && this.config?.key === "ai";
  }
  get canAnalyseDetail() {
    const resource = this.config?.key;
    return !!this.detail && !this.detail["analysisPreview"] && this.auth.hasRole("operator") &&
      (resource === "events" || resource === "incidents");
  }
  get hasSeverity() {
    return ["events", "incidents"].includes(this.config?.key || "");
  }
  get hasSource() {
    return ["events", "incidents", "assets"].includes(this.config?.key || "");
  }
  get hasPeriod() {
    return ["events", "incidents", "assets", "ai", "audit"].includes(
      this.config?.key || "",
    );
  }
  get maxPage() {
    return Math.max(1, Math.ceil(this.total / this.pageSize));
  }
  get activeFilters() {
    return !!(
      this.auditActor ||
      this.search ||
      this.severity ||
      this.category ||
      this.source ||
      this.status ||
      this.from ||
      this.to ||
      this.asset
    );
  }
  get visibleColumns() {
    return (
      this.config?.columns.filter(
        (k) =>
          ![
            "resultJson",
            "lastError",
            "endpoint",
            "description",
            "promptVersion",
            "incidentId",
          ].includes(k),
      ) || []
    );
  }
  ngOnInit() {
    this.subscriptions.add(
      combineLatest([
        this.route.data,
        this.route.paramMap,
        this.route.queryParamMap,
      ]).subscribe(([data, params, q]) => {
        const key = String(data["key"] || params.get("resource"));
        const changed = key !== this.currentKey;
        if (changed) {
          this.close(false);
          this.currentKey = key;
          this.config = key === "audit" && !this.auth.hasRole("admin")
            ? { ...RESOURCES[key], title: "Mi auditoría", subtitle: "Registro de tus acciones en la consola.", adminOnly: false }
            : RESOURCES[key];
          this.rows = [];
          this.total = 0;
          this.error = "";
          this.notice = "";
          this.sources = [];
          this.sessionSettingsDirty = false;
          this.sessionSettingsLoaded = false;
          this.sessionError = "";
        }
        this.auditActor = key === "audit" && this.auth.hasRole("admin") ? q.get("actor") || "" : "";
        if (changed && key === "audit" && this.auth.hasRole("admin")) {
          this.subscriptions.add(this.api.list<{ actor: string }>("admin/audit/users").subscribe({
            next: users => { this.auditUsers = users.map(user => user.actor); this.cdr.markForCheck(); },
            error: () => { this.auditUsers = []; },
          }));
        }
        this.search = q.get("search") || "";
        this.source = q.get("source") || "";
        this.severity = this.hasSeverity ? q.get("severity") || "" : "";
        this.category = key === "events" ? q.get("category") || "" : "";
        const requestedStatus = q.get("status") || "";
        this.status = key === "incidents"
          ? (this.incidentTabs.includes(requestedStatus) ? requestedStatus : "investigating")
          : key === "events" && this.eventTabs.includes(requestedStatus) ? requestedStatus : "";
        this.asset = q.get("asset") || "";
        this.periodTimeError = "";
        this.from = q.get("from") || "";
        this.to = q.get("to") || "";
        this.page = Math.max(1, Number(q.get("page")) || 1);
        this.sort = q.get("sort") || "";
        this.direction = q.get("direction") || "desc";
        this.refresh();
        const id = q.get("id");
        if (id && id !== this.detailId) {
          this.detailId = id;
          this.view({ id });
        } else if (!id && this.modal === "detail") {
          this.modal = "";
          this.detailId = "";
        }
      }),
    );
    this.timer = setInterval(this.focus, 1000);
    window.addEventListener("focus", this.focus);
    document.addEventListener("visibilitychange", this.focus);
    if (this.auth.hasRole("admin")) {
      if (["users", "assets", "incidents"].includes(this.currentKey))
        this.subscriptions.add(this.api.list<{ id: string; name: string; organization: string }>("admin/sites").subscribe({
          next: (sites) => { this.sites = sites; this.cdr.markForCheck(); },
          error: (e) => { this.error = apiError(e); this.cdr.markForCheck(); },
        }));
      this.subscriptions.add(
        this.api
          .list<any>("rule-templates")
          .subscribe({ next: (t) => (this.templates = t) }),
      );
    }
  }
  ngOnDestroy() {
    this.subscriptions.unsubscribe();
    this.refreshRequest.destroy();
    this.detailSub?.unsubscribe();
    this.facetsSub?.unsubscribe();
    this.choicesSub?.unsubscribe();
    if (this.timer) clearInterval(this.timer);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    window.removeEventListener("focus", this.focus);
    document.removeEventListener("visibilitychange", this.focus);
  }
  query(): Record<string, string> {
    return {
      actor: this.config?.key === "audit" && this.auth.hasRole("admin") ? this.auditActor : "",
      search: this.search,
      source: this.source,
      severity: this.hasSeverity ? this.severity : "",
      category: this.config?.key === "events" ? this.category : "",
      status: this.status,
      statusCounts: this.config?.key === "incidents" ? "true" : "",
      asset: this.asset,
      from: isoDate(this.from),
      to: isoDate(this.to),
      page: String(this.page),
      pageSize: String(this.pageSize),
      sort: this.sort,
      direction: this.direction,
    };
  }
  refresh(background = false) {
    if (!this.config || (background && this.loading)) return;
    let query: Record<string, string>;
    try {
      query = this.query();
      if (this.from && this.to && new Date(this.from) > new Date(this.to))
        throw Error("La fecha Desde debe ser anterior a Hasta.");
    } catch (e: any) {
      this.error = e.message;
      return;
    }
    if (!background && this.hasSource) {
      this.facetsSub?.unsubscribe();
      const key = this.config.key;
      this.facetsSub = this.api.list<string>("facets/" + key + "/sources").pipe(timeout(20000)).subscribe({
        next: sources => { if (this.config?.key === key) { this.sources = sources; this.cdr.markForCheck(); } },
        error: () => { /* Keep the last known source choices if only facets fail. */ },
      });
    }
    this.error = "";
    this.refreshRequest.run(this.api.browse(this.config.key, query), {
      next: (result) => {
        this.rows = result.items;
        if (this.config?.key === "settings" && !this.sessionSettingsDirty && !this.sessionSaving) {
          const setting = result.items.find(row => row["id"] === "SESSION_TIMEOUT_SECONDS");
          if (setting) {
            const seconds = Number(setting["value"]);
            this.sessionNeverExpires = seconds === 0;
            this.sessionTimeoutSeconds = seconds || 1800;
            this.sessionSettingsLoaded = true;
          }
        }
        this.total = result.total;
        this.statusCounts = result.statusCounts ?? null;
        this.lastUpdated = formatTime24(new Date());
        this.cdr.markForCheck();
      },
      error: (e) => {
        this.error = apiError(e);
        this.cdr.markForCheck();
      },
    }, background);
  }
  saveSessionSettings() {
    if (this.sessionSaving || !this.sessionSettingsLoaded) return;
    const seconds = this.sessionNeverExpires ? 0 : this.sessionTimeoutSeconds;
    this.sessionError = "";
    if (!Number.isInteger(seconds) || seconds < 0 || seconds > 31536000 || (!this.sessionNeverExpires && seconds === 0)) {
      this.sessionError = "Introduce segundos enteros entre 1 y 31536000, o selecciona Sin expiración.";
      return;
    }
    this.sessionSaving = true;
    this.subscriptions.add(this.api.update("admin/settings", "session", { timeoutSeconds: seconds }).subscribe({
      next: () => {
        this.sessionSaving = false;
        this.sessionSettingsDirty = false;
        this.notice = seconds === 0 ? "Sesiones sin expiración por inactividad." : `Tiempo de sesión guardado: ${seconds} segundos.`;
        this.refresh();
        this.cdr.markForCheck();
      },
      error: e => {
        this.sessionSaving = false;
        this.sessionError = apiError(e);
        this.cdr.markForCheck();
      },
    }));
  }
  setPeriod(bound: "from" | "to", date: string, time: string) {
    const clock = time.trim() || "00:00";
    if (date && !/^(?:[01]\d|2[0-3]):[0-5]\d$/.test(clock)) {
      this.periodTimeError = "Ingresa la hora en formato de 24 horas (HH:mm).";
      return;
    }
    this.periodTimeError = "";
    this[bound] = date ? `${date}T${clock}` : "";
    this.applyFilters();
  }
  applyFilters(debounce = false) {
    if (this.searchTimer) clearTimeout(this.searchTimer);
    const update = () => {
      this.page = 1;
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: {
          actor: this.auditActor || null,
          search: this.search || null,
          source: this.source || null,
          severity: this.severity || null,
          category: this.category || null,
          status: this.status || null,
          asset: this.asset || null,
          from: this.from || null,
          to: this.to || null,
          page: null,
          sort: this.sort || null,
          direction: this.direction,
        },
        replaceUrl: true,
      });
    };
    if (debounce) this.searchTimer = setTimeout(update, 300);
    else update();
  }
  selectStatus(status: string) {
    if (this.status === status) return;
    this.status = status;
    this.applyFilters();
  }
  clearFilters() {
    this.periodTimeError = "";
    this.auditActor = "";
    this.search =
      this.source =
      this.severity =
      this.category =
      this.from =
      this.to =
      this.asset =
        "";
    this.applyFilters();
  }
  goPage(n: number) {
    if (n < 1 || n > this.maxPage) return;
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { page: n },
      queryParamsHandling: "merge",
    });
  }
  sortBy(key: string) {
    this.direction =
      this.sort === key && this.direction === "asc" ? "desc" : "asc";
    this.sort = key;
    this.applyFilters();
  }
  openCreate() {
    this.record = {};
    this.formError = "";
    this.simulation = "";
    this.modal = this.config?.key === "ai" ? "ai" : "create";
    if (this.modal === "ai") { this.aiTitle = ""; this.loadChoices(); }
  }
  edit(row: Record<string, any>) {
    this.record = { ...row };
    this.formError = "";
    this.simulation = "";
    this.modal = "edit";
  }
  openDetail(row: Record<string, any>) {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { id: row["id"] },
      queryParamsHandling: "merge",
    });
  }
  view(row: Record<string, any>) {
    if (!this.config) return;
    this.record = row;
    this.detail = null;
    this.detailLoading = true;
    this.formError = "";
    this.modal = "detail";
    this.detailSub?.unsubscribe();
    this.detailSub = this.api
      .get<Record<string, any>>("details/" + this.config.key, String(row["id"]))
      .subscribe({
        next: (d) => {
          this.detail = d;
          this.record = d["record"];
          this.detailLoading = false;
          this.cdr.markForCheck();
        },
        error: (e) => {
          this.formError = apiError(e);
          this.detailLoading = false;
          this.cdr.markForCheck();
        },
      });
  }
  close(updateUrl = true) {
    if (this.saving) return;
    this.modal = "";
    this.formError = "";
    this.detailSub?.unsubscribe();
    this.detailId = "";
    if (updateUrl && this.route.snapshot.queryParamMap.has("id"))
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { id: null },
        queryParamsHandling: "merge",
        replaceUrl: true,
      });
  }
  save(data: Record<string, any>) {
    if (!this.config || this.saving) return;
    this.saving = true;
    this.formError = "";
    const op =
      this.modal === "edit"
        ? this.api.update(this.config.endpoint, String(this.record["id"]), data)
        : this.api.create(this.config.endpoint, data);
    this.subscriptions.add(
      op.subscribe({
        next: () => {
          this.saving = false;
          this.close();
          this.notice = "Los cambios se guardaron correctamente.";
          this.refresh();
          this.cdr.markForCheck();
        },
        error: (e) => {
          this.saving = false;
          this.formError = apiError(e);
          this.cdr.markForCheck();
        },
      }),
    );
  }
  simulate(data: Record<string, any>) {
    if (this.saving) return;
    this.saving = true;
    this.formError = "";
    this.subscriptions.add(
      this.api.create<any>("rules/simulate", data).subscribe({
        next: (r) => {
          this.saving = false;
          this.simulation = `${r.groups} grupo(s) cumplen la condición. ${r.explanation}`;
        },
        error: (e) => {
          this.saving = false;
          this.formError = apiError(e);
        },
      }),
    );
  }
  testConnection(row: Record<string, any>) {
    if (this.saving) return;
    this.saving = true;
    this.subscriptions.add(
      this.api
        .create<any>("integrations/" + row["id"] + "/test", {})
        .subscribe({
          next: (r) => {
            this.saving = false;
            this.notice = r.message;
            this.refresh();
          },
          error: (e) => {
            this.saving = false;
            this.error = apiError(e);
            this.refresh();
          },
        }),
    );
  }
  requestRemove(row: Record<string, any>) {
    this.record = row;
    this.modal = "delete";
    this.formError = "";
  }
  remove() {
    if (!this.config || this.saving) return;
    this.saving = true;
    this.subscriptions.add(
      this.api
        .remove(this.config.endpoint, String(this.record["id"]))
        .subscribe({
          next: () => {
            this.saving = false;
            this.close();
            this.notice =
              this.config?.key === "incidents"
                ? "El caso se cerró."
                : "Registro eliminado.";
            this.refresh();
          },
          error: (e) => {
            this.saving = false;
            this.formError = apiError(e);
          },
        }),
    );
  }
  triage(data: { acknowledge?: true; severity?: string }) {
    this.detailAction(
      this.api.update("events/" + this.record["id"], "triage", data),
      "Revisión de la alerta guardada.",
    );
  }
  addEvidence(eventId: string) {
    this.detailAction(
      this.api.create("incidents/" + this.record["id"] + "/evidence", { eventIds: [eventId] }),
      "Evidencia vinculada.",
    );
  }
  changeStatus(status: string) {
    this.detailAction(
      this.api.update("incidents", String(this.record["id"]), { status }),
      "Estado del caso actualizado.",
    );
  }
  comment(body: string) {
    this.detailAction(
      this.api.create("incidents/" + this.record["id"] + "/comments", { body }),
      "Comentario agregado.",
    );
  }
  review(data: { decision: string; comment: string }) {
    this.detailAction(
      this.api.update("ai/analyses/" + this.record["id"], "review", data),
      "Revisión del análisis guardada.",
    );
  }
  private detailAction(op: any, message: string) {
    if (this.saving) return;
    this.saving = true;
    this.subscriptions.add(
      op.subscribe({
        next: () => {
          this.saving = false;
          this.notice = message;
          this.view(this.record);
          this.refresh();
        },
        error: (e: any) => {
          this.saving = false;
          this.formError = apiError(e);
        },
      }),
    );
  }
  renameAnalysis(title: string) {
    this.detailAction(this.api.update("ai/analyses/" + this.record["id"], "title", { title }), "Nombre del análisis guardado.");
  }
  downloadRecord(row: Record<string, any>) {
    if (!this.config || !this.canExport || this.downloadingId) return;
    const resource = this.config.key;
    const id = String(row["id"]);
    this.downloadingId = id;
    this.subscriptions.add(this.api.recordPdf(resource, id).subscribe({
      next: blob => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        const title = String(row["title"] || resource).replace(/[^\p{L}\p{N}_-]+/gu, "-").slice(0,80);
        link.download = `aegissoc-${title}-${id.slice(0,8)}.pdf`;
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        this.downloadingId = "";
        this.cdr.markForCheck();
      },
      error: e => {
        this.downloadingId = "";
        this.formError = apiError(e);
        this.error = this.formError;
        this.cdr.markForCheck();
      },
    }));
  }
  download() {
    if (!this.config || !this.canExport || this.exporting) return;
    this.exporting = true;
    this.error = "";
    this.subscriptions.add(
      this.api
        .export(this.config.key, this.exportFormat, {
          ...this.query(),
          timezone: Intl.DateTimeFormat().resolvedOptions().timeZone,
        })
        .subscribe({
          next: (response) => {
            const url = URL.createObjectURL(response.body!);
            const a = document.createElement("a");
            a.href = url;
            a.download = `aegissoc-${this.config!.key}-${new Date().toISOString().slice(0, 10)}.${this.exportFormat}`;
            a.click();
            setTimeout(() => URL.revokeObjectURL(url), 1000);
            this.notice =
              response.headers.get("X-Export-Truncated") === "true"
                ? `Descarga parcial: ${response.headers.get("X-Export-Count")} de ${response.headers.get("X-Total-Count")} registros. Acota los filtros para descargar el resto.`
                : `Descargados ${response.headers.get("X-Export-Count")} registros con los filtros actuales.`;
            this.exporting = false;
          },
          error: (e) => {
            this.error = apiError(
              e,
              "No pudimos generar la descarga. Revisa el periodo y reintenta.",
            );
            this.exporting = false;
          },
        }),
    );
  }
  loadChoices() {
    this.choicesSub?.unsubscribe();
    this.choice = "";
    this.aiChoiceLoading = true;
    this.choicesSub = this.api
      .browse(this.aiMode === "event" ? "events" : "incidents", {
        search: this.choiceSearch,
        pageSize: "50",
      })
      .subscribe({
        next: (r) => {
          this.choices = r.items;
          this.aiChoiceLoading = false;
        },
        error: (e) => {
          this.aiChoiceLoading = false;
          this.formError = apiError(e);
        },
      });
  }
  generateAi() {
    if (!this.canAnalyse || !this.choice) return;
    const title = this.aiTitle.trim();
    const selected = this.choices.find((record) => record["id"] === this.choice);
    this.queueAnalysis(
      this.aiMode === "event" ? { eventIds: [this.choice], title } : { incidentId: this.choice, title },
      title || this.defaultAnalysisTitle(this.aiMode === "event", selected?.["title"]),
    );
  }
  analyseDetail() {
    if (!this.canAnalyseDetail || typeof this.record["id"] !== "string") return;
    const id = this.record["id"];
    const event = this.config?.key === "events";
    this.queueAnalysis(event ? { eventIds: [id] } : { incidentId: id },
      this.defaultAnalysisTitle(event, this.record["title"]));
  }
  private defaultAnalysisTitle(event: boolean, title?: string) {
    return title ? `${event ? "Evento" : "Incidente"} · ${title}`.slice(0, 240) : "Análisis IA";
  }
  private queueAnalysis(
    payload: ({ eventIds: string[] } | { incidentId: string }) & { title?: string },
    title: string,
  ) {
    if (this.saving) return;
    this.saving = true;
    this.formError = "";
    this.subscriptions.add(
      this.api
        .create<Pick<AnalysisJob, "id" | "state" | "createdAt">>("ai/analyses/generate", payload)
        .subscribe({
          next: (job) => {
            this.saving = false;
            this.close();
            this.notice = "";
            this.analyses.track(job, title);
          },
          error: (e) => {
            this.saving = false;
            this.formError = apiError(e);
          },
        }),
    );
  }
}

import {
  Component,
  EventEmitter,
  Input,
  OnChanges,
  Output,
} from "@angular/core";
import { FormsModule } from "@angular/forms";
import { label } from "../core/presentation";
interface Field {
  key: string;
  title: string;
  type: "text" | "password" | "number" | "select" | "checkbox" | "textarea";
  required?: boolean;
  min?: number;
  max?: number;
  options?: { value: string; title: string }[];
  help?: string;
  disabled?: boolean;
}
const option = (value: string, title: string) => ({ value, title });
const severity = [
  option("critical", "Crítica"),
  option("high", "Alta"),
  option("medium", "Media"),
  option("low", "Baja"),
  option("informational", "Informativa"),
];
@Component({
  selector: "app-resource-form",
  standalone: true,
  imports: [FormsModule],
  template: ` <form #form="ngForm" (ngSubmit)="submit(form.valid === true)">
    <div class="form-grid">
      @for (field of fields; track field.key) {
        <label [class.form-wide]="field.type === 'textarea'"
          ><span>{{ field.title }}{{ field.required ? " *" : "" }}</span>
          @if (field.type === "select") {
            <select
              [name]="field.key"
              [(ngModel)]="values[field.key]"
              [required]="!!field.required"
              [disabled]="!!field.disabled"
              (ngModelChange)="changed(field.key)"
            >
              @for (o of field.options; track o.value) {
                <option [value]="o.value">{{ o.title }}</option>
              }
            </select>
          } @else if (field.type === "textarea") {
            <textarea
              [name]="field.key"
              [(ngModel)]="values[field.key]"
              [required]="!!field.required"
              rows="3"
              maxlength="4000"
            ></textarea>
          } @else if (field.type === "checkbox") {
            <input
              type="checkbox"
              [name]="field.key"
              [(ngModel)]="values[field.key]"
            />
          } @else {
            <input
              [type]="field.type"
              [name]="field.key"
              [(ngModel)]="values[field.key]"
              [required]="!!field.required"
              [disabled]="!!field.disabled"
              [min]="field.min ?? null"
              [max]="field.max ?? null"
              [minlength]="field.type === 'password' ? 14 : 1"
              [maxlength]="field.type === 'password' ? 256 : 500"
              [autocomplete]="
                field.type === 'password' ? 'new-password' : 'off'
              "
            />
          }
          @if (field.help) {
            <small>{{ field.help }}</small>
          }
        </label>
      }
      @if (hasSiteField) {
        <label>Organización y sede
          <select name="siteId" [(ngModel)]="values['siteId']" [required]="resource === 'users'">
            <option value="">{{ resource === "users" ? "Selecciona una sede" : "Sin sede asignada" }}</option>
            @for (site of sites; track site.id) {
              <option [value]="site.id">{{ site.organization }} · {{ site.name }}</option>
            }
          </select>
        </label>
      }
    </div>
    @if (resource === "rules") {
      <div class="notice">
        <b>Qué detectará esta regla</b
        ><span
          >{{ templateName }}. Al reunir {{ values["threshold"] }} evento(s) en
          {{ values["windowSeconds"] }} segundos, creará “{{
            values["incidentTitle"]
          }}”. La agrupación y la condición pertenecen a la plantilla.</span
        >
      </div>
    }
    @if (resource === "integrations") {
      <p class="muted">
        Las credenciales se gestionan en el host del servicio. Editar esta
        fuente no cambia el modelo o la dirección efectiva de generación IA:
        consulta Configuración.
      </p>
    }
    @if (localError || error) {
      <p class="error-box" role="alert">{{ localError || error }}</p>
    }
    @if (resource === "rules") {
      <button
        type="button"
        class="btn btn-quiet"
        [disabled]="busy || form.invalid"
        (click)="submit(form.valid === true, true)"
      >
        Simular con evidencia reciente
      </button>
      @if (simulation) {
        <p role="status">{{ simulation }}</p>
      }
    }
    <div class="modal-actions">
      <button
        type="button"
        class="btn btn-quiet"
        [disabled]="busy"
        (click)="cancelled.emit()"
      >
        Cancelar</button
      ><button class="btn btn-primary" [disabled]="busy || form.invalid">
        {{
          busy ? "Guardando…" : editing ? "Guardar cambios" : "Crear registro"
        }}
      </button>
    </div>
  </form>`,
})
export class ResourceFormComponent implements OnChanges {
  @Input() allowCritical = true;
  @Input() sites: { id: string; name: string; organization: string }[] = [];
  get hasSiteField() {
    return this.sites.length > 0 &&
      ((this.resource === "users" && this.values["role"] !== "admin") ||
        this.resource === "assets" || (this.resource === "incidents" && !this.editing));
  }
  @Input() resource = "";
  @Input() record: Record<string, any> = {};
  @Input() editing = false;
  @Input() templates: any[] = [];
  @Input() busy = false;
  @Input() error = "";
  @Input() simulation = "";
  @Output() simulated = new EventEmitter<Record<string, any>>();
  @Output() saved = new EventEmitter<Record<string, any>>();
  @Output() cancelled = new EventEmitter<void>();
  fields: Field[] = [];
  values: Record<string, any> = {};
  localError = "";
  templateName = "";
  ngOnChanges(changes: any) {
    if (!changes["resource"] && !changes["record"] && !changes["templates"])
      return;
    this.localError = "";
    this.values = { ...this.record, siteId: this.record["siteId"] ?? "" };
    const text = (key: string, required = false, help = ""): Field => ({
      key,
      title: label(key),
      type: "text",
      required,
      help,
    });
    const select = (key: string, options: Field["options"]): Field => ({
      key,
      title: label(key),
      type: "select",
      options,
      required: true,
    });
    const area = (key: string): Field => ({
      key,
      title: label(key),
      type: "textarea",
    });
    const enabled: Field = {
      key: "enabled",
      title: "Habilitada",
      type: "checkbox",
    };
    switch (this.resource) {
      case "incidents":
        this.values = { severity: "medium", status: "open", ...this.values };
        this.fields = [
          text("title", true),
          select("severity", this.allowCritical ? severity : severity.filter((item) => item.value !== "critical")),
          ...(this.editing
            ? [
                select("status", [
                  option("open", "Abierto"),
                  option("investigating", "En investigación"),
                  option("contained", "Contenido"),
                  option("resolved", "Resuelto"),
                  option("closed", "Cerrado"),
                ]),
              ]
            : []),
          text(
            "assignedTo",
            false,
            "Nombre o identificador de quien atenderá el caso.",
          ),
          area("description"),
          ...(this.editing ? [area("resolution")] : []),
        ];
        break;
      case "assets":
        this.values = {
          assetType: "host",
          ...this.values,
        };
        this.fields = [
          text(
            "assetKey",
            true,
            "Identificador estable recibido desde las fuentes.",
          ),
          text("hostname"),
          text(
            "ipAddress",
            false,
            "IPv4 o IPv6, sin máscara salvo que represente una red.",
          ),
          select("assetType", [
            option("host", "Equipo"),
            option("server", "Servidor"),
            option("vm", "Máquina virtual"),
            option("network", "Dirección de red"),
            option("unknown", "Sin clasificar"),
          ]),
        ];
        break;
      case "users":
        this.values = { role: "viewer", enabled: true, ...this.values };
        this.fields = [
          { ...text("username", true), disabled: this.editing },
          text("displayName", true),
          select("role", [
            option("viewer", "Solo lectura: consultar datos"),
            option("operator", "Operador SOC: gestionar casos y reportes"),
            option(
              "admin",
              "Administrador: cambiar configuración y gestionar casos",
            ),
          ]),
          {
            key: "password",
            title: this.editing ? "Nueva contraseña (opcional)" : "Contraseña",
            type: "password",
            required: !this.editing,
            help: "Mínimo 14 caracteres. Usa una contraseña única.",
          },
          { ...enabled, title: "Cuenta habilitada" },
        ];
        break;
      case "integrations": {
        const cfg =
          typeof this.record["config"] === "string"
            ? JSON.parse(this.record["config"])
            : this.record["config"] || {};
        this.values = {
          type: "checkmk",
          enabled: false,
          ...this.values,
          logFile: cfg.logFile || cfg.alertsFile || "",
          minimumLevel: cfg.minimumLevel ?? 3,
        };
        this.fields = [
          text("name", true),
          {
            ...select("type", [
              option("checkmk", "Checkmk"),
              option("wazuh", "Wazuh"),
              option("pfsense-suricata", "pfSense / Suricata"),
              option("vmware", "VMware"),
              option("ollama", "Ollama"),
            ]),
            disabled: this.editing,
          },
          text("endpoint", true),
          enabled,
          ...(["wazuh", "pfsense-suricata"].includes(this.values["type"])
            ? [text("logFile", false, "Ruta de lectura en el servidor CentOS.")]
            : []),
        ];
        break;
      }
      case "rules": {
        let rule = this.record["ruleJson"] || {};
        if (typeof rule === "string") rule = JSON.parse(rule);
        this.values = {
          ruleKey: this.record["ruleKey"] || "",
          name: this.record["name"] || "",
          description: this.record["description"] || "",
          enabled: this.record["enabled"] ?? true,
          templateKey:
            rule.templateKey ||
            this.record["ruleKey"] ||
            this.templates[0]?.key,
          windowSeconds: rule.windowSeconds ?? 300,
          threshold: rule.threshold ?? 1,
          deduplicateSeconds: rule.deduplicateSeconds ?? 900,
          incidentTitle: rule.incident?.title || "Nuevo incidente",
          incidentSeverity: rule.incident?.severity || "high",
          incidentStatus: rule.incident?.status || "open",
        };
        this.fields = [
          {
            ...text("ruleKey", true, "Identificador único para esta regla."),
            disabled: this.editing,
          },
          text("name", true),
          area("description"),
          {
            key: "templateKey",
            title: "Plantilla de detección",
            type: "select",
            required: true,
            options: this.templates.map((t) => option(t.key, t.name)),
          },
          ...[
            {
              key: "windowSeconds",
              title: "Ventana de observación (segundos)",
              min: 10,
              max: 86400,
            },
            {
              key: "threshold",
              title: "Cantidad mínima de eventos",
              min: 1,
              max: 100000,
            },
            {
              key: "deduplicateSeconds",
              title: "Agrupar repeticiones durante (segundos)",
              min: 10,
              max: 604800,
            },
          ].map((f) => ({ ...f, type: "number" as const, required: true })),
          {
            ...text("incidentTitle", true),
            title: "Título del incidente que se creará",
          },
          {
            ...select("incidentSeverity", severity),
            title: "Severidad del incidente",
          },
          {
            ...select("incidentStatus", [
              option("open", "Abierto"),
              option("investigating", "En investigación"),
              option("contained", "Contenido"),
            ]),
            title: "Estado inicial",
          },
          enabled,
        ];
        this.changed("templateKey");
        break;
      }
    }
  }
  changed(key: string) {
    if (key === "templateKey")
      this.templateName =
        this.templates.find((t) => t.key === this.values["templateKey"])
          ?.name || "";
    if (key === "type" && this.resource === "integrations") {
      this.record = { ...this.values };
      this.ngOnChanges({ record: true });
    }
  }
  submit(valid: boolean, simulate = false) {
    if (!valid || this.busy) return;
    let data = { ...this.values };
    if (this.resource === "users" && !data["password"]) delete data["password"];
    if (this.hasSiteField) data["siteId"] = data["siteId"] || null;
    else delete data["siteId"];
    if (this.resource === "rules") {
      const t = this.templates.find((t) => t.key === data["templateKey"]);
      data = {
        ruleKey: data["ruleKey"],
        name: data["name"],
        description: data["description"],
        enabled: data["enabled"],
        version: this.record["version"] || "1",
        ruleJson: {
          schemaVersion: 1,
          templateKey: data["templateKey"],
          sources: t?.sources,
          windowSeconds: Number(data["windowSeconds"]),
          threshold: Number(data["threshold"]),
          deduplicateSeconds: Number(data["deduplicateSeconds"]),
          incident: {
            title: data["incidentTitle"],
            severity: data["incidentSeverity"],
            status: data["incidentStatus"],
          },
        },
      };
    }
    if (this.resource === "integrations") {
      let cfg = this.record["config"] || {};
      if (typeof cfg === "string") cfg = JSON.parse(cfg);
      data = {
        name: data["name"],
        type: data["type"],
        endpoint: data["endpoint"],
        enabled: data["enabled"],
        config: {
          ...cfg,
          ...(data["logFile"] ? { logFile: data["logFile"] } : {}),
        },
      };
    }
    if (simulate) this.simulated.emit(data);
    else this.saved.emit(data);
  }
}

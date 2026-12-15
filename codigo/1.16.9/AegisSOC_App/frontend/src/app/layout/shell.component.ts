import { Component, HostListener, OnDestroy, computed, signal } from "@angular/core";
import {
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from "@angular/router";
import { Subscription, timer } from "rxjs";
import { AuthService } from "../core/auth.service";
import { AnalysisTracker } from "../core/analysis-tracker.service";
import { display, formatTime24 } from "../core/presentation";
import { RESOURCES } from "../core/resources";
@Component({
  selector: "app-shell",
  standalone: true,
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: ` <div class="app-shell">
    <a href="#main-content" class="skip-link">Saltar al contenido</a
    ><button
      class="mobile-menu-toggle"
      aria-label="Abrir o cerrar menú"
      aria-controls="main-menu"
      [attr.aria-expanded]="menuOpen"
      (click)="menuOpen = !menuOpen"
    >
      ☰
    </button>
    @if (menuOpen) {
      <button
        class="menu-overlay"
        aria-label="Cerrar menú"
        (click)="menuOpen = false"
      ></button>
    }
    <aside id="main-menu" class="sidebar" [class.sidebar-open]="menuOpen">
      <a class="brand" routerLink="/dashboard"
        ><img class="brand-logo" src="/logo_blanco.png" alt="AegisSOC" width="2420" height="1572" /></a
      >
      <nav aria-label="Navegación principal">
        @for (group of groups; track group.name) {
          @if (group.name !== "PLATAFORMA" || auth.hasRole("admin")) {
            <div class="nav-label">{{ group.name }}</div>
            @for (item of group.items; track item.path) {
              @if (item.path !== "/reports" || auth.hasRole("operator")) {
                <a
                  class="nav-link"
                  [routerLink]="item.path"
                  routerLinkActive="active"
                  ariaCurrentWhenActive="page"
                  (click)="menuOpen = false"
                  ><span aria-hidden="true">{{ item.icon }}</span
                  >{{ item.name }}</a
                >
              }
            }
          }
        }
        @if (auth.session()?.user?.role === "operator") {
          <a class="nav-link" routerLink="/audit" routerLinkActive="active" ariaCurrentWhenActive="page"
            (click)="menuOpen = false"><span aria-hidden="true">≡</span>Mi auditoría</a>
        }
        @if (auth.hasRole("admin")) {
          <div class="nav-label">ADMINISTRACIÓN</div>
          <a
            class="nav-link"
            routerLink="/admin/users"
            routerLinkActive="active"
            ariaCurrentWhenActive="page"
            (click)="menuOpen = false"
            ><span aria-hidden="true">♙</span>Usuarios y roles</a
          ><a
            class="nav-link"
            routerLink="/admin/audit"
            routerLinkActive="active"
            ariaCurrentWhenActive="page"
            (click)="menuOpen = false"
            ><span aria-hidden="true">≡</span>Auditoría</a
          ><a
            class="nav-link"
            routerLink="/admin/settings"
            routerLinkActive="active"
            ariaCurrentWhenActive="page"
            (click)="menuOpen = false"
            ><span aria-hidden="true">⚙</span>Configuración</a
          >
        }
      </nav>
      <div class="sidebar-foot">
        <time [attr.datetime]="clock().toISOString()">
          <b class="sidebar-clock">{{ clockTime() }}</b>
          <small>{{ clockDate() }}</small>
        </time>
      </div>
    </aside>
    <main class="main-area">
      <header class="topbar">
        <div class="breadcrumb">
          <a routerLink="/dashboard">AegisSOC</a
          ><span aria-hidden="true">/</span><span>{{ pageTitle }}</span>
        </div>
        <div class="profile">
          <span class="avatar" aria-hidden="true">{{ initials }}</span
          ><span class="profile-name"
            ><b>{{ auth.session()?.user?.displayName }}</b
            ><small>{{
              display("role", auth.session()?.user?.role)
            }}</small></span
          ><button
            class="btn btn-quiet"
            [disabled]="auth.loggingOut()"
            (click)="auth.logout()"
          >
            {{ auth.loggingOut() ? "Cerrando…" : "Salir" }}
          </button>
        </div>
      </header>
      <section id="main-content" class="content" tabindex="-1">
        @if (auth.logoutError()) {
          <div class="notice notice-warn" role="alert">
            {{ auth.logoutError() }}
          </div>
        }
        <router-outlet />
      </section>
      @if (analyses.jobs().length) {
        <footer class="analysis-footer" aria-label="Seguimiento del análisis IA">
          <small>✳ Análisis IA</small>
          <ol class="analysis-queue">
            @for (job of analyses.jobs(); track job.id) {
              <li class="analysis-footer-row">
                <div class="analysis-footer-status" role="status">
                  <strong>{{ job.title }}</strong>
                  <span>{{ display("state", job.state) }}</span>
                  @if (job.state === "running") {
                    <progress aria-label="Análisis en curso"></progress>
                  } @else if (job.state === "completed") {
                    <span>100 %</span>
                  }
                  @if (job.error) {
                    <small>{{ job.error }}</small>
                  }
                </div>
                @if (analyses.isActive(job)) {
                  <button type="button" class="btn analysis-cancel"
                    [disabled]="analyses.cancelling().includes(job.id)"
                    [attr.aria-label]="'Cancelar ' + job.title" title="Cancelar análisis"
                    (click)="analyses.cancel(job.id)">×</button>
                } @else {
                  @if (job.resultId) {
                    <a class="btn btn-primary" routerLink="/ai" [queryParams]="{ id: job.resultId }">Abrir resultado</a>
                  }
                  <button type="button" class="btn analysis-dismiss" (click)="analyses.dismiss(job.id)">Cerrar</button>
                }
              </li>
            }
          </ol>
          @if (analyses.error()) { <small role="alert">{{ analyses.error() }}</small> }
        </footer>
      }
    </main>
  </div>`,
})
export class ShellComponent implements OnDestroy {
  menuOpen = false;
  pageTitle = "Resumen";
  readonly clock = signal(new Date());
  readonly clockTime = computed(() => formatTime24(this.clock()));
  readonly clockDate = computed(() => this.clock().toLocaleDateString("es-CL", {
    weekday: "long", day: "numeric", month: "long", year: "numeric",
  }));
  private subscriptions = new Subscription();
  groups = [
    {
      name: "MONITOREO",
      items: [
        { path: "/dashboard", name: "Resumen", icon: "⌂" },
        { path: "/events", name: "Eventos", icon: "◈" },
        { path: "/assets", name: "Activos", icon: "▦" },
      ],
    },
    {
      name: "INVESTIGACIÓN",
      items: [
        { path: "/incidents", name: "Incidentes", icon: "◉" },
        { path: "/ai", name: "Asistente IA", icon: "✳" },
        { path: "/reports", name: "Reportes", icon: "▤" },
      ],
    },
    {
      name: "PLATAFORMA",
      items: [
        { path: "/integrations", name: "Fuentes de datos", icon: "⇄" },
        { path: "/rules", name: "Reglas de detección", icon: "⌘" },
      ],
    },
  ];
  display = display;
  constructor(
    public auth: AuthService,
    public analyses: AnalysisTracker,
    router: Router,
  ) {
    const update = () => {
      const path =
        router.url.split("?")[0].split("/").filter(Boolean).pop() ||
        "dashboard";
      this.pageTitle =
        RESOURCES[path]?.title ||
        (
          { dashboard: "Resumen", reports: "Reportes" } as Record<
            string,
            string
          >
        )[path] ||
        "Centro de operaciones";
      this.menuOpen = false;
    };
    update();
    this.subscriptions.add(
      router.events.subscribe((e) => {
        if (e instanceof NavigationEnd) update();
      }),
    );
    this.subscriptions.add(timer(1000, 1000).subscribe(() => this.clock.set(new Date())));
  }
  @HostListener("document:keydown.escape") escape() {
    this.menuOpen = false;
  }
  get initials() {
    return (this.auth.session()?.user.displayName || "AU")
      .split(" ")
      .map((x) => x[0])
      .slice(0, 2)
      .join("")
      .toUpperCase();
  }
  ngOnDestroy() {
    this.subscriptions.unsubscribe();
  }
}

import { Routes } from "@angular/router";
import { authenticatedGuard, adminGuard, operatorGuard } from "./core/guards";
import { LoginComponent } from "./pages/login.component";
import { ShellComponent } from "./layout/shell.component";
import { DashboardComponent } from "./pages/dashboard.component";
import { ResourceComponent } from "./pages/resource.component";
import { ReportsComponent } from "./pages/reports.component";
export const routes: Routes = [
  { path: "login", component: LoginComponent },
  {
    path: "",
    component: ShellComponent,
    canActivate: [authenticatedGuard],
    children: [
      { path: "dashboard", component: DashboardComponent },
      { path: "reports", component: ReportsComponent, canActivate: [operatorGuard] },
      {
        path: "admin/users",
        component: ResourceComponent,
        canActivate: [adminGuard],
        data: { key: "users" },
      },
      {
        path: "admin/audit",
        component: ResourceComponent,
        canActivate: [adminGuard],
        data: { key: "audit" },
      },
      {
        path: "admin/settings",
        component: ResourceComponent,
        canActivate: [adminGuard],
        data: { key: "settings" },
      },
      { path: "audit", component: ResourceComponent, canActivate: [operatorGuard], data: { key: "audit" } },
      ...["events", "incidents", "assets", "ai"].map(
        (key) => ({ path: key, component: ResourceComponent, data: { key } }),
      ),
      ...["integrations", "rules"].map(
        (key) => ({ path: key, component: ResourceComponent, canActivate: [adminGuard], data: { key } }),
      ),
      { path: "", pathMatch: "full", redirectTo: "dashboard" },
    ],
  },
  { path: "**", redirectTo: "dashboard" },
];

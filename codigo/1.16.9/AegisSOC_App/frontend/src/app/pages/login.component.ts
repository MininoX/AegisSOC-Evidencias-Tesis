import { Component } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { Router } from "@angular/router";
import { AuthService } from "../core/auth.service";
@Component({
  selector: "app-login",
  standalone: true,
  imports: [FormsModule],
  template: `<main class="login-page">
    <div class="login-glow"></div>
    <section class="login-card">
      <a class="brand login-brand"
        ><img class="brand-logo" src="/logo_color.png" alt="AegisSOC" width="2420" height="1572" /></a
      >
      <div class="eyebrow">CENTRO DE OPERACIONES</div>
      <h1>Inicia sesión</h1>
      <p class="muted">Accede a la consola de monitoreo y gestión.</p>
      <form (ngSubmit)="submit()">
        <label
          >Usuario<input
            name="username"
            autocomplete="username"
            [(ngModel)]="username"
            required
            placeholder="usuario" /></label
        ><label
          >Contraseña<input
            name="password"
            type="password"
            autocomplete="current-password"
            [(ngModel)]="password"
            required
            placeholder="••••••••••"
        /></label>
        @if (error) {
          <div class="error-box">{{ error }}</div>
        }
        <button class="btn btn-primary full" [disabled]="busy">
          {{ busy ? "Verificando…" : "Entrar a AegisSOC" }}
        </button>
      </form>
      <div class="login-security">
        <span>▣</span> Acceso con sesión protegida
      </div>
      <small class="login-note"
        >No existe una cuenta predeterminada. El administrador inicial debe
        crearse en el servidor.</small
      >
    </section>
    <footer>AEGISSOC · LABORATORIO DE CIBERSEGURIDAD</footer>
  </main>`,
})
export class LoginComponent {
  username = "";
  password = "";
  error = "";
  busy = false;
  constructor(
    private auth: AuthService,
    private router: Router,
  ) {}
  submit() {
    this.busy = true;
    this.error = "";
    this.auth.login(this.username, this.password).subscribe({
      next: () => {
        this.busy = false;
        void this.router.navigateByUrl("/dashboard");
      },
      error: (e) => {
        this.busy = false;
        this.error =
          e?.status === 401
            ? "Usuario o contraseña incorrectos."
            : e?.status === 429
              ? "Demasiados intentos. Espera un minuto y vuelve a intentarlo."
              : e?.status === 0
                ? "No se pudo contactar el servidor. Comprueba tu conexión y reintenta."
                : "No fue posible iniciar sesión. Contacta al administrador.";
      },
    });
  }
}

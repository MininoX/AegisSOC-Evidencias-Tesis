import { Injectable, signal } from "@angular/core";
import { HttpClient, HttpHeaders } from "@angular/common/http";
import { Router } from "@angular/router";
import { Observable, catchError, map, of, switchMap, tap } from "rxjs";
import { Role, Session } from "./models";

const SESSION_KEY = "aegissoc.session";
@Injectable({ providedIn: "root" })
export class AuthService {
  private readonly current = signal<Session | null>(null);
  private verifiedAt = 0;
  readonly session = this.current.asReadonly();
  constructor(
    private http: HttpClient,
    private router: Router,
  ) {}
  checkSession(): Observable<Session | null> {
    if (this.current() && Date.now() - this.verifiedAt < 30000)
      return of(this.current());
    return this.http
      .get<Session>("/api/v1/auth/me", { withCredentials: true })
      .pipe(
        map((s) => {
          this.current.set(s);
          this.verifiedAt = Date.now();
          sessionStorage.setItem(
            SESSION_KEY,
            JSON.stringify({ user: s.user, expiresAt: s.expiresAt }),
          );
          return s;
        }),
        catchError(() => {
          sessionStorage.removeItem(SESSION_KEY);
          this.current.set(null);
          return of(null);
        }),
      );
  }
  login(username: string, password: string): Observable<Session> {
    return this.http.get("/api/v1/auth/csrf", { withCredentials: true }).pipe(
      switchMap(() =>
        this.http.post<Session>(
          "/api/v1/auth/login",
          { username, password },
          { withCredentials: true },
        ),
      ),
      tap((s) => {
        sessionStorage.setItem(
          SESSION_KEY,
          JSON.stringify({ user: s.user, expiresAt: s.expiresAt }),
        );
        this.current.set(s);
        this.verifiedAt = Date.now();
      }),
    );
  }
  readonly logoutError = signal("");
  readonly loggingOut = signal(false);
  expire(): void {
    sessionStorage.removeItem(SESSION_KEY);
    this.current.set(null);
    this.verifiedAt = 0;
  }
  logout(): void {
    if (this.loggingOut()) return;
    this.loggingOut.set(true);
    this.logoutError.set("");
    this.http
      .get<{ csrfToken: string }>("/api/v1/auth/csrf", {
        withCredentials: true,
      })
      .pipe(
        switchMap(({ csrfToken }) =>
          this.http.post(
            "/api/v1/auth/logout",
            {},
            {
              withCredentials: true,
              headers: new HttpHeaders({ "X-XSRF-TOKEN": csrfToken }),
            },
          ),
        ),
      )
      .subscribe({
        next: () => {
          this.expire();
          this.loggingOut.set(false);
          void this.router.navigateByUrl("/login");
        },
        error: (e) => {
          this.loggingOut.set(false);
          if (e.status === 401) {
            this.expire();
            void this.router.navigateByUrl("/login");
          } else
            this.logoutError.set(
              "No pudimos cerrar la sesión. Reintenta antes de abandonar este equipo.",
            );
        },
      });
  }
  hasRole(role: Role): boolean {
    const s = this.current();
    return !!s && (s.user.role === "admin" || s.user.role === role);
  }
}

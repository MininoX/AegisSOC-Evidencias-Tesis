import { CanActivateFn, Router } from "@angular/router";
import { inject } from "@angular/core";
import { AuthService } from "./auth.service";
import { map } from "rxjs";
export const authenticatedGuard: CanActivateFn = () => {
  const auth = inject(AuthService),
    router = inject(Router);
  return auth
    .checkSession()
    .pipe(map((s) => (s ? true : router.parseUrl("/login"))));
};
export const adminGuard: CanActivateFn = () => {
  const auth = inject(AuthService),
    router = inject(Router);
  return auth
    .checkSession()
    .pipe(
      map((s) =>
        s?.user.role === "admin" ? true : router.parseUrl("/dashboard"),
      ),
    );
};

export const operatorGuard: CanActivateFn = () => {
  const auth = inject(AuthService), router = inject(Router);
  return auth.checkSession().pipe(
    map((session) =>
      session && auth.hasRole("operator") ? true : router.parseUrl("/dashboard"),
    ),
  );
};

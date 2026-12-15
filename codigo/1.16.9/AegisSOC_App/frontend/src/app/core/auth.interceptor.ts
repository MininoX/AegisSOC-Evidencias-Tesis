import { HttpInterceptorFn } from "@angular/common/http";
import { inject } from "@angular/core";
import { Router } from "@angular/router";
import { catchError, throwError, from, switchMap } from "rxjs";
import { PublicIpService } from "./public-ip.service";
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const router = inject(Router);
  const publicIp = inject(PublicIpService);
  if (!req.url.startsWith("/api/")) return next(req);
  return from(publicIp.get()).pipe(
    switchMap(ip => next(req.clone({ withCredentials: true,
      setHeaders: ip ? { "X-Client-Public-IP": ip } : {},
    }))),
    catchError((error) => {
      if (
        error.status === 401 &&
        req.url.startsWith("/api/") &&
        !req.url.includes("/auth/")
      )
        void router.navigate(["/login"], {
          queryParams: { reason: "expired" },
        });
      return throwError(() => error);
    }),
  );
};

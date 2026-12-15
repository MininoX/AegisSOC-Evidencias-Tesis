import { PageResult, ExportFormat } from "./models";
import { Injectable } from "@angular/core";
import {
  HttpClient,
  HttpHeaders,
  HttpParams,
  HttpResponse,
} from "@angular/common/http";
import { Observable } from "rxjs";
import { switchMap } from "rxjs/operators";
@Injectable({ providedIn: "root" })
export class ApiService {
  constructor(private http: HttpClient) {}
  private withFreshCsrf<T>(
    send: (token: string) => Observable<T>,
  ): Observable<T> {
    return this.http
      .get<{ csrfToken: string }>("/api/v1/auth/csrf")
      .pipe(switchMap((result) => send(result.csrfToken)));
  }
  private csrfHeaders(token: string): HttpHeaders {
    return new HttpHeaders({ "X-XSRF-TOKEN": token });
  }
  list<T>(path: string, query: Record<string, string> = {}): Observable<T[]> {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(query)) if (v) p = p.set(k, v);
    return this.http.get<T[]>(`/api/v1/${path}`, { params: p });
  }
  get<T>(path: string, id: string): Observable<T> {
    return this.http.get<T>(`/api/v1/${path}/${encodeURIComponent(id)}`);
  }
  create<T>(path: string, data: unknown): Observable<T> {
    return this.withFreshCsrf((token) =>
      this.http.post<T>(`/api/v1/${path}`, data, {
        headers: this.csrfHeaders(token),
      }),
    );
  }
  update<T>(path: string, id: string, data: unknown): Observable<T> {
    return this.withFreshCsrf((token) =>
      this.http.put<T>(`/api/v1/${path}/${encodeURIComponent(id)}`, data, {
        headers: this.csrfHeaders(token),
      }),
    );
  }
  remove(path: string, id: string): Observable<void> {
    return this.withFreshCsrf((token) =>
      this.http.delete<void>(`/api/v1/${path}/${encodeURIComponent(id)}`, {
        headers: this.csrfHeaders(token),
      }),
    );
  }
  browse(
    resource: string,
    query: Record<string, string> = {},
  ): Observable<PageResult<Record<string, any>>> {
    return this.http.get<PageResult<Record<string, any>>>(
      `/api/v1/browse/${resource}`,
      { params: query },
    );
  }
  export(
    resource: string,
    format: ExportFormat,
    query: Record<string, string> = {},
  ): Observable<HttpResponse<Blob>> {
    return this.http.get(`/api/v1/exports/${resource}`, {
      params: { ...query, format },
      responseType: "blob",
      observe: "response",
    });
  }
  recordPdf(resource: string, id: string): Observable<Blob> {
    return this.http.get(`/api/v1/exports/${resource}/${encodeURIComponent(id)}`, {
      params: { timezone: Intl.DateTimeFormat().resolvedOptions().timeZone },
      responseType: "blob",
    });
  }
  reportRange(
    path: string,
    format: ExportFormat,
    query: Record<string, string> = {},
  ): Observable<HttpResponse<Blob>> {
    return this.http.get(`/api/v1/reports/${path}/range`, {
      params: { ...query, format },
      responseType: "blob",
      observe: "response",
    });
  }
}

import { Injectable, computed, effect, signal } from "@angular/core";
import { EMPTY, Subject, catchError, filter, merge, switchMap, timer } from "rxjs";
import { ApiService } from "./api.service";
import { AuthService } from "./auth.service";
import { AnalysisJob } from "./models";
import { apiError } from "./presentation";

type TrackedAnalysis = Pick<AnalysisJob, "id" | "state" | "createdAt"> & {
  title: string;
  resultId?: string;
  error?: string;
};

@Injectable({ providedIn: "root" })
export class AnalysisTracker {
  private readonly current = signal<TrackedAnalysis[]>([]);
  readonly jobs = this.current.asReadonly();
  readonly cancelling = signal<string[]>([]);
  readonly error = signal("");
  private readonly refresh = new Subject<void>();
  private readonly dismissed = new Set<string>();
  private readonly owner = computed(() => {
    const user = this.auth.session()?.user;
    return user && user.role !== "viewer" ? `${user.id}:${user.role}` : "";
  });

  constructor(private api: ApiService, private auth: AuthService) {
    effect((cleanup) => {
      const owner = this.owner();
      this.current.set([]);
      this.cancelling.set([]);
      this.error.set("");
      this.dismissed.clear();
      if (!owner) return;

      const ticks = timer(0, 3000).pipe(
        filter((tick) => tick === 0 || this.current().some((job) => this.isActive(job))),
      );
      const poll = merge(ticks, this.refresh).pipe(
        switchMap(() => {
          const jobs = this.current();
          const active = jobs.filter((job) => this.isActive(job));
          const finished = jobs.filter((job) => !this.isActive(job));
          const tracked = [...active, ...finished].slice(0, 32).map((job) => job.id).join(",");
          return this.api.list<TrackedAnalysis>("ai/jobs", { tracked }).pipe(
            catchError(() => EMPTY),
          );
        }),
      ).subscribe((jobs) => {
        this.current.set(jobs.filter((job) => !this.dismissed.has(job.id)));
      });
      cleanup(() => poll.unsubscribe());
    });
  }

  track(job: Pick<AnalysisJob, "id" | "state" | "createdAt">, title: string) {
    this.current.update((jobs) => jobs.some((entry) => entry.id === job.id) ? jobs : [...jobs, { ...job, title }]);
    this.refresh.next();
  }

  isActive(job: TrackedAnalysis) {
    return job.state === "queued" || job.state === "running";
  }

  cancel(id: string) {
    const owner = this.owner();
    if (!owner || this.cancelling().includes(id)) return;
    this.error.set("");
    this.cancelling.update((ids) => [...ids, id]);
    this.api.remove("ai/jobs", id).subscribe({
      next: () => {
        if (this.owner() !== owner) return;
        this.cancelling.update((ids) => ids.filter((entry) => entry !== id));
        this.current.update((jobs) => jobs.map((job) => job.id === id ? { ...job, state: "cancelled" } : job));
        this.refresh.next();
      },
      error: (error) => {
        if (this.owner() !== owner) return;
        this.cancelling.update((ids) => ids.filter((entry) => entry !== id));
        this.error.set(apiError(error, "No se pudo cancelar el análisis."));
        this.refresh.next();
      },
    });
  }

  dismiss(id: string) {
    this.dismissed.add(id);
    this.current.update((jobs) => jobs.filter((job) => job.id !== id));
    this.error.set("");
  }
}

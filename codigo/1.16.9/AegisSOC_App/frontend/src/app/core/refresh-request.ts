import { Observable, PartialObserver, Subscription, finalize, timeout } from "rxjs";

// Manual requests replace stale work; timer/focus requests never interrupt it.
export class RefreshRequest {
  loading = false;
  private request?: Subscription;
  constructor(private changed: () => void, private timeoutMs = 20000) {}

  run<T>(source: Observable<T>, observer: PartialObserver<T>, background = false): void {
    if (background && this.loading) return;
    this.request?.unsubscribe();
    this.loading = true;
    this.changed();
    this.request = source.pipe(
      timeout(this.timeoutMs),
      finalize(() => { this.loading = false; this.changed(); }),
    ).subscribe(observer);
  }

  destroy(): void { this.request?.unsubscribe(); }
}

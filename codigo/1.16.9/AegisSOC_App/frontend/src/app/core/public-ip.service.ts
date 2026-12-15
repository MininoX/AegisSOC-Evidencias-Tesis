import { Injectable } from "@angular/core";

@Injectable({ providedIn: "root" })
export class PublicIpService {
  private pending?: Promise<string>;
  private expires = 0;

  get(): Promise<string> {
    if (!this.pending || Date.now() >= this.expires) {
      this.expires = Date.now() + 5 * 60 * 1000;
      this.pending = this.lookup();
    }
    return this.pending;
  }

  private async lookup(): Promise<string> {
    try {
      const response = await fetch("https://api64.ipify.org?format=json", {
        credentials: "omit", referrerPolicy: "no-referrer", cache: "no-store",
        signal: AbortSignal.timeout(1500),
      });
      if (!response.ok) return "";
      const result = await response.json();
      return typeof result.ip === "string" && /^[0-9a-fA-F:.]{3,45}$/.test(result.ip) ? result.ip : "";
    } catch {
      // An unavailable external service must never prevent SOC operations.
      this.expires = Date.now() + 30 * 1000;
      return "";
    }
  }
}

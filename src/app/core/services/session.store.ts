import { HttpBackend, HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface StoredSession {
  access_token: string;
  refresh_token: string;
  expires_at: string;
  user: { id: string; email: string };
}

const STORAGE_KEY = 'netrufy.session';
const REFRESH_MARGIN_MS = 60_000;

/**
 * Holds the signed-in session (JWT + refresh token) and keeps it fresh. It uses HttpBackend,
 * which skips the interceptors, so the auth interceptor can depend on it without a cycle.
 */
@Injectable({ providedIn: 'root' })
export class SessionStore {
  private readonly http = new HttpClient(inject(HttpBackend));
  private readonly _session = signal<StoredSession | null>(this.read());
  private refreshing: Promise<StoredSession | null> | null = null;

  readonly session = this._session.asReadonly();

  constructor() {
    // Keep tabs in step: signing in or out in one tab applies to all of them.
    globalThis.addEventListener?.('storage', (event: StorageEvent) => {
      if (event.key === STORAGE_KEY) this._session.set(this.read());
    });
  }

  set(session: StoredSession | null) {
    if (session) localStorage.setItem(STORAGE_KEY, JSON.stringify(session));
    else localStorage.removeItem(STORAGE_KEY);
    this._session.set(session);
  }

  /** A usable access token, refreshed first if it is about to expire. Null when signed out. */
  async accessToken(): Promise<string | null> {
    const session = this._session();
    if (!session) return null;
    if (Date.parse(session.expires_at) - Date.now() > REFRESH_MARGIN_MS) return session.access_token;
    return (await this.refresh())?.access_token ?? null;
  }

  /** Swaps the refresh token for a new session. Concurrent callers share one request. */
  refresh(): Promise<StoredSession | null> {
    this.refreshing ??= this.doRefresh().finally(() => { this.refreshing = null; });
    return this.refreshing;
  }

  private async doRefresh(): Promise<StoredSession | null> {
    const current = this._session();
    if (!current) return null;
    try {
      const next = await firstValueFrom(this.http.post<StoredSession>(`${environment.apiUrl}/api/auth/refresh`, {
        refresh_token: current.refresh_token,
      }));
      this.set(next);
      return next;
    } catch {
      // Another tab may have refreshed first and stored a newer session.
      const stored = this.read();
      if (stored && stored.refresh_token !== current.refresh_token) {
        this._session.set(stored);
        return stored;
      }
      this.set(null);
      return null;
    }
  }

  private read(): StoredSession | null {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      return raw ? JSON.parse(raw) as StoredSession : null;
    } catch {
      return null;
    }
  }
}

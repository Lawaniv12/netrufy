import { HttpClient, HttpErrorResponse, HttpInterceptorFn, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, from, switchMap, throwError } from 'rxjs';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { SessionStore } from './session.store';

export interface ApiError {
  message: string;
  status: number;
}

/** Same { data, error } shape the Supabase client returned, so callers handle results the same way. */
export interface ApiResult<T> {
  data: T | null;
  error: ApiError | null;
}

type Params = Record<string, string | number | boolean | null | undefined>;

/** Calls the ASP.NET API. Paths start with /api/…; the auth interceptor adds the token. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  get<T>(path: string, params?: Params) {
    return this.run(this.http.get<T>(this.url(path), { params: this.params(params) }));
  }

  post<T = { ok: boolean }>(path: string, body: unknown = {}) {
    return this.run(this.http.post<T>(this.url(path), body));
  }

  put<T = { ok: boolean }>(path: string, body: unknown = {}) {
    return this.run(this.http.put<T>(this.url(path), body));
  }

  patch<T = { ok: boolean }>(path: string, body: unknown = {}) {
    return this.run(this.http.patch<T>(this.url(path), body));
  }

  delete<T = { ok: boolean }>(path: string) {
    return this.run(this.http.delete<T>(this.url(path)));
  }

  private url(path: string) {
    return `${environment.apiUrl}${path}`;
  }

  private params(params?: Params) {
    let result = new HttpParams();
    for (const [key, value] of Object.entries(params ?? {})) {
      if (value !== null && value !== undefined && value !== '') result = result.set(key, String(value));
    }
    return result;
  }

  private async run<T>(request: Observable<T>): Promise<ApiResult<T>> {
    try {
      return { data: await firstValueFrom(request), error: null };
    } catch (error) {
      return { data: null, error: toApiError(error) };
    }
  }
}

export function toApiError(error: unknown): ApiError {
  if (error instanceof HttpErrorResponse) {
    const body = error.error as { error?: unknown; title?: unknown } | null;
    const message = typeof body?.error === 'string' ? body.error
      : error.status === 0 ? 'Could not reach the server. Check your connection and try again.'
      : typeof body?.title === 'string' ? body.title
      : 'Something went wrong. Please try again.';
    return { message, status: error.status };
  }
  return { message: error instanceof Error ? error.message : 'Something went wrong. Please try again.', status: 0 };
}

/** Adds the bearer token to API calls, and retries once with a refreshed token after a 401. */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const sessions = inject(SessionStore);
  const isApi = request.url.startsWith(`${environment.apiUrl}/api/`);
  if (!isApi || request.url.includes('/api/auth/refresh')) return next(request);

  const withToken = (token: string | null) =>
    token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

  return from(sessions.accessToken()).pipe(
    switchMap((token) => next(withToken(token)).pipe(
      catchError((error: unknown) => {
        if (!(error instanceof HttpErrorResponse) || error.status !== 401 || !token) return throwError(() => error);
        return from(sessions.refresh()).pipe(switchMap((session) =>
          session ? next(withToken(session.access_token)) : throwError(() => error)));
      }),
    )),
  );
};

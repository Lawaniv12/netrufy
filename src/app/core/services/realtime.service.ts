import { Injectable, effect, inject, untracked } from '@angular/core';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { environment } from '../../../environments/environment';
import { SessionStore } from './session.store';

/** Events the API pushes. Each one only says "something changed"; screens reload through the API. */
export type RealtimeEvent =
  | 'conversations_changed'
  | 'message_created'
  | 'reference_received'
  | 'application_created'
  /** Fired after a dropped connection comes back, since events may have been missed meanwhile. */
  | 'reconnected';

const SERVER_EVENTS: RealtimeEvent[] = ['conversations_changed', 'message_created', 'reference_received', 'application_created'];

type Handler = (payload: Record<string, string>) => void;

/** Live updates over SignalR (replaces Supabase Realtime channels). Connected while signed in. */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private readonly sessions = inject(SessionStore);
  private readonly handlers = new Map<RealtimeEvent, Set<Handler>>();
  private connection: HubConnection | null = null;
  private connectedUser: string | null = null;

  constructor() {
    effect(() => {
      const userId = this.sessions.session()?.user.id ?? null;
      untracked(() => void this.connectAs(userId));
    });
  }

  /** Subscribe to an event. Call the returned function to unsubscribe (e.g. in ngOnDestroy). */
  on(event: RealtimeEvent, handler: Handler): () => void {
    if (!this.handlers.has(event)) this.handlers.set(event, new Set());
    this.handlers.get(event)!.add(handler);
    return () => this.handlers.get(event)?.delete(handler);
  }

  private async connectAs(userId: string | null) {
    if (userId === this.connectedUser) return;
    this.connectedUser = userId;
    const previous = this.connection;
    this.connection = null;
    if (previous) await previous.stop().catch(() => undefined);
    if (!userId) return;

    const connection = new HubConnectionBuilder()
      .withUrl(`${environment.apiUrl}/hubs/notifications`, {
        accessTokenFactory: async () => (await this.sessions.accessToken()) ?? '',
      })
      .withAutomaticReconnect()
      .configureLogging(environment.production ? LogLevel.None : LogLevel.Warning)
      .build();
    for (const event of SERVER_EVENTS) connection.on(event, (payload: Record<string, string>) => this.emit(event, payload));
    connection.onreconnected(() => this.emit('reconnected', {}));
    this.connection = connection;
    try {
      await connection.start();
    } catch {
      // Live updates are a nicety; screens still work (and refresh on navigation) without them.
    }
  }

  private emit(event: RealtimeEvent, payload: Record<string, string>) {
    for (const handler of this.handlers.get(event) ?? []) handler(payload ?? {});
  }
}

import { Injectable, inject, signal } from '@angular/core';
import { HttpTransportType, HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { AuthService } from './auth';
import { Alert, FloorUpdate } from './models';

export type ConnectionStatus = 'connecting' | 'live' | 'reconnecting' | 'offline';

export interface FloorHubHandlers {
  /** The full floor, received after every (re)connection. */
  snapshot(update: FloorUpdate): void;
  /** Only what changed, pushed by the server twice a second. */
  delta(update: FloorUpdate): void;
  /** Every open alert, pushed whenever one of them changes. */
  alerts?(alerts: Alert[]): void;
}

/**
 * The SignalR connection to the live floor feed. Reconnects forever with back-off, and asks for a fresh snapshot
 * after every reconnection so nothing missed while offline stays wrong on screen.
 */
@Injectable({ providedIn: 'root' })
export class FloorHub {
  readonly status = signal<ConnectionStatus>('connecting');
  private readonly auth = inject(AuthService);

  private connection?: HubConnection;
  private retryTimer?: ReturnType<typeof setTimeout>;
  private stopped = false;

  async connect(handlers: FloorHubHandlers, url = '/hubs/floor'): Promise<void> {
    this.stopped = false;
    const connection = new HubConnectionBuilder()
      // WebSockets straight away, without the negotiate request: behind a load balancer without sticky sessions,
      // negotiating with one API instance and then connecting to another would fail.
      .withUrl(url, { skipNegotiation: true, transport: HttpTransportType.WebSockets })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => backoff(ctx.previousRetryCount) })
      .configureLogging(LogLevel.Warning)
      .build();
    this.connection = connection;

    connection.on('FloorDelta', (update: FloorUpdate) => handlers.delta(update));
    connection.on('AlertsChanged', (alerts: Alert[]) => handlers.alerts?.(alerts));
    connection.onreconnecting(() => this.status.set('reconnecting'));
    connection.onreconnected(() => void this.loadSnapshot(handlers));
    connection.onclose(() => {
      if (!this.stopped) {
        this.status.set('offline');
        this.scheduleStart(handlers, 0);
      }
    });

    await this.start(handlers, 0);
  }

  async disconnect(): Promise<void> {
    this.stopped = true;
    clearTimeout(this.retryTimer);
    await this.connection?.stop();
  }

  private async start(handlers: FloorHubHandlers, attempt: number): Promise<void> {
    if (this.stopped || !this.connection) {
      return;
    }
    try {
      if (this.connection.state === HubConnectionState.Disconnected) {
        this.status.set(attempt === 0 ? 'connecting' : 'reconnecting');
        await this.connection.start();
      }
      await this.loadSnapshot(handlers);
    } catch {
      // Automatic reconnect only covers connections that were once established; retry the first one ourselves.
      this.status.set('offline');
      // A refused connection may mean the session ended, which this connection cannot tell apart; ask the API.
      void this.auth.recheck();
      this.scheduleStart(handlers, attempt + 1);
    }
  }

  private scheduleStart(handlers: FloorHubHandlers, attempt: number): void {
    clearTimeout(this.retryTimer);
    this.retryTimer = setTimeout(() => void this.start(handlers, attempt), backoff(attempt));
  }

  private async loadSnapshot(handlers: FloorHubHandlers): Promise<void> {
    const snapshot = await this.connection!.invoke<FloorUpdate>('GetSnapshot');
    handlers.snapshot(snapshot);
    this.status.set('live');
  }
}

/** 0 s, 1 s, 2 s, 4 s … capped at 15 s. */
export function backoff(previousAttempts: number): number {
  return previousAttempts === 0 ? 0 : Math.min(15_000, 1_000 * 2 ** (previousAttempts - 1));
}

import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { FloorApi } from '../core/floor-api';
import { FloorHub } from '../core/floor-hub';
import { Alert, FloorLayout, FloorTotals, FloorUpdate, MachineSnapshot } from '../core/models';
import { SectionView, SelectedMachine, alertsByMachine, buildSections, indexMachines, sortAlerts } from './floor-view';

export type { SectionView, SelectedMachine, TileView } from './floor-view';

export interface SpeedPoint {
  /** Epoch milliseconds. */
  t: number;
  /** Speed as a fraction of rated speed. */
  ratio: number;
}

/** How much speed history is kept per machine for the detail sparkline. */
export const HISTORY_WINDOW_MS = 3 * 60_000;

/**
 * State of the live floor page, as signals. The layout comes from the REST API once; machine states come from the
 * SignalR feed as a snapshot and then deltas. Unchanged machines keep the same object, so only the tiles that
 * actually changed re-render.
 */
@Injectable()
export class FloorStore {
  private readonly api = inject(FloorApi);
  private readonly hub = inject(FloorHub);

  readonly layout = signal<FloorLayout | null>(null);
  readonly loadError = signal<string | null>(null);
  readonly totals = signal<FloorTotals | null>(null);
  readonly machines = signal<ReadonlyMap<number, MachineSnapshot>>(new Map());
  readonly selectedId = signal<number | null>(null);
  readonly alerts = signal<Alert[]>([]);
  /** The API instance serving this page, from the last snapshot. */
  readonly servedBy = signal<string | null>(null);
  readonly connection = this.hub.status;
  /** Ticks every second so durations such as "stopped for 2 min" stay current. */
  readonly now = signal(Date.now());

  private snapshotAt = 0;
  private readonly speedHistory = new Map<number, SpeedPoint[]>();
  private readonly historyVersion = signal(0);

  private readonly machineIndex = computed(() => indexMachines(this.layout()));

  readonly machineCount = computed(() => this.machineIndex().size);

  /** Open alerts, most urgent first: critical before warning, unacknowledged before acknowledged, newest first. */
  readonly sortedAlerts = computed(() => sortAlerts(this.alerts()));

  private readonly alertsByMachine = computed(() => alertsByMachine(this.sortedAlerts()));

  readonly sections = computed<SectionView[]>(() =>
    buildSections(this.layout(), this.machines(), this.sortedAlerts()),
  );

  readonly selected = computed<SelectedMachine | null>(() => {
    const id = this.selectedId();
    const entry = id === null ? undefined : this.machineIndex().get(id);
    return entry ? { ...entry, live: this.machines().get(entry.machine.id) } : null;
  });

  readonly selectedAlerts = computed<Alert[]>(() => {
    const id = this.selectedId();
    return id === null ? [] : (this.alertsByMachine().get(id) ?? []);
  });

  readonly selectedHistory = computed<SpeedPoint[]>(() => {
    this.historyVersion();
    const id = this.selectedId();
    return id === null ? [] : [...(this.speedHistory.get(id) ?? [])];
  });

  constructor() {
    const ticker = setInterval(() => this.now.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(ticker);
      void this.hub.disconnect();
    });
  }

  async start(): Promise<void> {
    this.loadError.set(null);
    try {
      this.layout.set(await firstValueFrom(this.api.getLayout()));
    } catch (error) {
      this.loadError.set(error instanceof Error ? error.message : 'The floor layout could not be loaded.');
      return;
    }
    await this.hub.connect({
      snapshot: (update) => this.applySnapshot(update),
      delta: (update) => this.applyDelta(update),
      alerts: (alerts) => this.alerts.set(alerts),
    });
  }

  select(id: number | null): void {
    this.selectedId.update((current) => (current === id ? null : id));
  }

  applySnapshot(update: FloorUpdate): void {
    this.snapshotAt = Date.parse(update.totals.at);
    this.machines.set(new Map(update.machines.map((m) => [m.id, m])));
    this.totals.set(update.totals);
    if (update.alerts) {
      this.alerts.set(update.alerts);
    }
    if (update.servedBy) {
      this.servedBy.set(update.servedBy);
    }
    this.recordSpeeds(update.machines, this.snapshotAt);
  }

  /** Applies an alert the API returned after an action, before the hub's push arrives. */
  updateAlert(alert: Alert): void {
    this.alerts.update((alerts) =>
      alert.resolvedAt ? alerts.filter((a) => a.id !== alert.id) : alerts.map((a) => (a.id === alert.id ? alert : a)),
    );
  }

  applyDelta(update: FloorUpdate): void {
    const at = Date.parse(update.totals.at);
    // A delta computed before the snapshot we already hold would roll machines back.
    if (at <= this.snapshotAt) {
      return;
    }
    if (update.machines.length > 0) {
      const next = new Map(this.machines());
      for (const machine of update.machines) {
        next.set(machine.id, machine);
      }
      this.machines.set(next);
      this.recordSpeeds(update.machines, at);
    }
    this.totals.set(update.totals);
  }

  private recordSpeeds(machines: MachineSnapshot[], at: number): void {
    const index = this.machineIndex();
    const cutoff = at - HISTORY_WINDOW_MS;
    for (const snapshot of machines) {
      const rated = index.get(snapshot.id)?.machine.ratedSpeed;
      if (!rated) {
        continue;
      }
      const points = this.speedHistory.get(snapshot.id) ?? [];
      points.push({ t: at, ratio: snapshot.speed / rated });
      while (points.length > 0 && points[0].t < cutoff) {
        points.shift();
      }
      this.speedHistory.set(snapshot.id, points);
    }
    this.historyVersion.update((v) => v + 1);
  }
}

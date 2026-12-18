import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { FloorApi } from '../core/floor-api';
import { FloorHub } from '../core/floor-hub';
import { Alert, FloorLayout, FloorTotals, FloorUpdate, MachineLayout, MachineSnapshot, SectionLayout } from '../core/models';

export interface TileView {
  layout: MachineLayout;
  live: MachineSnapshot | undefined;
  /** The machine's most severe open alert. */
  alert: Alert | undefined;
}

export interface SectionView {
  layout: SectionLayout;
  /** Position in the process, 1 = blow room. */
  step: number;
  tiles: TileView[];
  running: number;
  idle: number;
  stopped: number;
  offline: number;
  efficiency: number | null;
  /** Open alerts about the whole section, such as humidity. */
  alerts: Alert[];
}

export interface SpeedPoint {
  /** Epoch milliseconds. */
  t: number;
  /** Speed as a fraction of rated speed. */
  ratio: number;
}

export interface SelectedMachine {
  machine: MachineLayout;
  section: SectionLayout;
  live: MachineSnapshot | undefined;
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
  readonly connection = this.hub.status;
  /** Ticks every second so durations such as "stopped for 2 min" stay current. */
  readonly now = signal(Date.now());

  private snapshotAt = 0;
  private readonly speedHistory = new Map<number, SpeedPoint[]>();
  private readonly historyVersion = signal(0);

  private readonly machineIndex = computed(() => {
    const index = new Map<number, { machine: MachineLayout; section: SectionLayout }>();
    for (const section of this.layout()?.sections ?? []) {
      for (const machine of section.machines) {
        index.set(machine.id, { machine, section });
      }
    }
    return index;
  });

  readonly machineCount = computed(() => this.machineIndex().size);

  /** Open alerts, most urgent first: critical before warning, unacknowledged before acknowledged, newest first. */
  readonly sortedAlerts = computed(() =>
    [...this.alerts()].sort(
      (a, b) =>
        rank(a) - rank(b) || Date.parse(b.raisedAt) - Date.parse(a.raisedAt),
    ),
  );

  private readonly alertsByMachine = computed(() => {
    const byMachine = new Map<number, Alert[]>();
    for (const alert of this.sortedAlerts()) {
      if (alert.machineId !== null) {
        byMachine.set(alert.machineId, [...(byMachine.get(alert.machineId) ?? []), alert]);
      }
    }
    return byMachine;
  });

  readonly sections = computed<SectionView[]>(() => {
    const live = this.machines();
    return (this.layout()?.sections ?? []).map((section, i) => {
      const view: SectionView = {
        layout: section,
        step: i + 1,
        tiles: section.machines.map((machine) => ({
          layout: machine,
          live: live.get(machine.id),
          alert: this.alertsByMachine().get(machine.id)?.[0],
        })),
        running: 0,
        idle: 0,
        stopped: 0,
        offline: 0,
        efficiency: null,
        alerts: this.sortedAlerts().filter((a) => a.machineId === null && a.sectionCode === section.code),
      };
      let efficiencySum = 0;
      for (const tile of view.tiles) {
        const state = tile.live?.state ?? 'offline';
        view[state]++;
        if (state !== 'offline') {
          efficiencySum += tile.live!.efficiency;
        }
      }
      const reporting = view.tiles.length - view.offline;
      view.efficiency = reporting > 0 ? efficiencySum / reporting : null;
      return view;
    });
  });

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

function rank(alert: Alert): number {
  return (alert.severity === 'critical' ? 0 : 2) + (alert.acknowledgedAt ? 1 : 0);
}

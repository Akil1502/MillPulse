import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { FloorLayout, ReplayData } from '../core/models';
import { SelectedMachine, alertsByMachine, buildSections, indexMachines } from '../floor/floor-view';
import { ReplayEngine } from './replay-engine';

export const SPEEDS = [1, 5, 15, 60] as const;
export type Speed = (typeof SPEEDS)[number];

/** How often the playhead moves while playing. */
const TICK_MS = 100;

/**
 * A replay being watched: where the playhead is, whether it is playing and how fast, and the floor at that moment,
 * as the same signals the live floor page uses.
 */
@Injectable()
export class ReplayStore {
  readonly layout = signal<FloorLayout | null>(null);
  readonly data = signal<ReplayData | null>(null);
  /** Seconds from the start of the shift. */
  readonly position = signal(0);
  readonly playing = signal(false);
  readonly speed = signal<Speed>(15);
  readonly selectedId = signal<number | null>(null);

  readonly engine = computed(() => {
    const layout = this.layout();
    const data = this.data();
    return layout && data && data.minutes > 0 ? new ReplayEngine(layout, data) : null;
  });

  readonly duration = computed(() => this.engine()?.duration ?? 0);
  readonly frame = computed(() => this.engine()?.frameAt(this.position()) ?? null);
  readonly alerts = computed(() => this.engine()?.alertsAt(this.position()) ?? []);
  /** The replay's clock, in epoch milliseconds: what "now" was at the playhead. */
  readonly now = computed(() => this.engine()?.clock(this.position()) ?? 0);

  private readonly machineIndex = computed(() => indexMachines(this.layout()));
  readonly machineCount = computed(() => this.machineIndex().size);

  readonly sections = computed(() =>
    buildSections(this.layout(), this.frame()?.machines ?? new Map(), this.alerts()),
  );

  readonly selected = computed<SelectedMachine | null>(() => {
    const id = this.selectedId();
    const entry = id === null ? undefined : this.machineIndex().get(id);
    return entry ? { ...entry, live: this.frame()?.machines.get(entry.machine.id) } : null;
  });

  readonly selectedAlerts = computed(() => {
    const id = this.selectedId();
    return id === null ? [] : (alertsByMachine(this.alerts()).get(id) ?? []);
  });

  private timer?: ReturnType<typeof setInterval>;
  private lastTick = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopTimer());
  }

  /** Loads a shift, with the playhead at `seconds` (clamped to the replay). */
  load(layout: FloorLayout, data: ReplayData, seconds = 0): void {
    this.pause();
    this.layout.set(layout);
    this.data.set(data);
    this.selectedId.set(null);
    this.seek(seconds);
  }

  play(): void {
    if (this.playing() || !this.engine()) {
      return;
    }
    if (this.position() >= this.duration()) {
      this.position.set(0);
    }
    this.playing.set(true);
    this.lastTick = performance.now();
    this.timer = setInterval(() => this.tick(), TICK_MS);
  }

  pause(): void {
    this.playing.set(false);
    this.stopTimer();
  }

  toggle(): void {
    if (this.playing()) {
      this.pause();
    } else {
      this.play();
    }
  }

  seek(seconds: number): void {
    this.position.set(Math.min(Math.max(0, seconds), this.duration()));
  }

  skip(seconds: number): void {
    this.seek(this.position() + seconds);
  }

  select(id: number | null): void {
    this.selectedId.update((current) => (current === id ? null : id));
  }

  private tick(): void {
    const now = performance.now();
    const elapsed = (now - this.lastTick) / 1000;
    this.lastTick = now;
    const next = this.position() + elapsed * this.speed();
    if (next >= this.duration()) {
      this.position.set(this.duration());
      this.pause();
    } else {
      this.position.set(next);
    }
  }

  private stopTimer(): void {
    clearInterval(this.timer);
    this.timer = undefined;
  }
}

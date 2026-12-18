import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { friendlyMessage } from '../core/floor-api';
import { formatClock, formatDate } from '../core/format';
import { FloorLayout, ReplayData, ShiftSummary } from '../core/models';
import { AlertFeed } from '../floor/alert-feed';
import { KpiStrip } from '../floor/kpi-strip';
import { MachineDrawer } from '../floor/machine-drawer';
import { SectionPanel } from '../floor/section-panel';
import { ReplayStore, SPEEDS, Speed } from './replay-store';
import { ReplayTimeline } from './replay-timeline';

/** Seconds to start before an alert when the replay is opened at one, to see what led up to it. */
const LEAD_IN_SECONDS = 120;

/** A past shift, replayed on the same floor map as the live view, with a timeline to scrub through it. */
@Component({
  selector: 'mp-replay-page',
  imports: [RouterLink, KpiStrip, AlertFeed, SectionPanel, MachineDrawer, ReplayTimeline],
  providers: [ReplayStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './replay-page.html',
  styleUrl: './replay-page.scss',
  host: { '(document:keydown)': 'onKey($event)' },
})
export class ReplayPage {
  protected readonly store = inject(ReplayStore);
  private readonly router = inject(Router);

  /** From the query string: a shift by date and name, or any instant in a shift (`at`), and a start position (`t`). */
  readonly date = input<string>();
  readonly shift = input<string>();
  readonly at = input<string>();
  readonly t = input<string>();

  protected readonly speeds = SPEEDS;
  protected readonly shiftNames = ['A', 'B', 'C'];

  protected readonly layout = httpResource<FloorLayout>(() => '/api/floor');
  protected readonly recent = httpResource<ShiftSummary[]>(() => '/api/reports/shifts?count=9');

  protected readonly request = computed(() => {
    const at = this.at();
    if (at) {
      return `/api/replay?at=${encodeURIComponent(at)}`;
    }
    const date = this.date();
    const shift = this.shift();
    if (date && shift) {
      return `/api/replay?date=${date}&shift=${shift}`;
    }
    const latest = this.recent.hasValue() ? this.recent.value()[0] : undefined;
    return latest ? `/api/replay?date=${latest.date}&shift=${latest.shift}` : undefined;
  });

  protected readonly replay = httpResource<ReplayData>(() => this.request());

  protected readonly error = computed(() => {
    const error = this.replay.error() ?? this.layout.error();
    return error ? friendlyMessage(error) : null;
  });

  protected readonly data = computed(() => (this.replay.hasValue() ? this.replay.value() : undefined));
  protected readonly timeZone = computed(() => (this.layout.hasValue() ? this.layout.value().timeZone : 'Asia/Kolkata'));
  protected readonly empty = computed(() => {
    const data = this.data();
    return data !== undefined && (!data.hasData || data.minutes === 0);
  });

  protected readonly clock = computed(() => {
    const now = this.store.now();
    return now
      ? new Intl.DateTimeFormat('en-IN', {
          hour: '2-digit',
          minute: '2-digit',
          second: '2-digit',
          hour12: false,
          timeZone: this.timeZone(),
        }).format(new Date(now))
      : '—';
  });

  protected readonly title = computed(() => {
    const data = this.data();
    return data
      ? `Shift ${data.shift} · ${formatDate(data.date)} · ${formatClock(data.start, this.timeZone())}–${formatClock(data.end, this.timeZone())}`
      : '';
  });

  constructor() {
    // Load each replay into the store once both it and the layout have arrived.
    effect(() => {
      const data = this.data();
      if (!data || !this.layout.hasValue()) {
        return;
      }
      const layout = this.layout.value();
      untracked(() => this.store.load(layout, data, this.startPosition(data)));
    });
  }

  protected isSelected(item: ShiftSummary): boolean {
    const data = this.data();
    return data?.date === item.date && data.shift === item.shift;
  }

  protected go(date: string, shift: string): void {
    if (date && shift) {
      void this.router.navigate([], { queryParams: { date, shift } });
    }
  }

  protected setSpeed(speed: Speed): void {
    this.store.speed.set(speed);
  }

  protected onKey(event: KeyboardEvent): void {
    const target = event.target as HTMLElement | null;
    if (event.key !== ' ' || target?.closest('input, select, textarea, button, a')) {
      return;
    }
    event.preventDefault();
    this.store.toggle();
  }

  private startPosition(data: ReplayData): number {
    const t = Number(untracked(this.t));
    if (Number.isFinite(t) && t > 0) {
      return t;
    }
    const at = untracked(this.at);
    if (at) {
      return (Date.parse(at) - Date.parse(data.start)) / 1000 - LEAD_IN_SECONDS;
    }
    // Otherwise the first minute with data, rather than an empty floor.
    const firsts = data.machines.map((m) => m.efficiency.findIndex((e) => e !== null)).filter((i) => i >= 0);
    return firsts.length > 0 ? Math.min(...firsts) * 60 : 0;
  }
}

import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { formatClock, formatDecimal } from '../core/format';
import { ALERT_TITLES, Alert } from '../core/models';

const HEIGHT = 56;

/**
 * The whole shift at a glance behind the replay's playhead: how many machines were broken down minute by minute,
 * when there was no data, and when alerts were raised. A range input on top does the scrubbing, so it works with
 * the keyboard and screen readers as well as a mouse.
 */
@Component({
  selector: 'mp-replay-timeline',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="frame">
      <p class="scale" aria-hidden="true"><span>{{ maxLabel() }} down</span><span>0</span></p>
      <div class="plot">
        <svg [attr.viewBox]="'0 0 ' + minutes() + ' ' + height" preserveAspectRatio="none" aria-hidden="true">
          @for (gap of gaps(); track gap.from) {
            <rect class="gap" [attr.x]="gap.from" y="0" [attr.width]="gap.to - gap.from" [attr.height]="height" />
          }
          <path class="area" [attr.d]="areaPath()" />
          <path class="line" [attr.d]="linePath()" />
        </svg>

        <div class="hours" aria-hidden="true">
          @for (hour of hours(); track hour.minute) {
            <span class="hour" [style.left.%]="(hour.minute / minutes()) * 100"></span>
          }
        </div>

        @if (hover(); as h) {
          <div class="hover" [style.left.%]="(h.minute / minutes()) * 100" aria-hidden="true">
            <span class="tip" [class.flip]="h.minute > minutes() * 0.75">
              {{ h.clock }} · {{ h.text }}
            </span>
          </div>
        }

        <div class="playhead" [style.left.%]="(position() / duration()) * 100" aria-hidden="true"></div>

        <input
          type="range"
          min="0"
          [max]="duration()"
          step="60"
          [value]="position()"
          aria-label="Replay position"
          [attr.aria-valuetext]="clock(position())"
          (input)="seek.emit(+$any($event.target).value)"
          (pointermove)="track($event)"
          (pointerleave)="hover.set(null)"
        />
      </div>

      <div class="marks">
        @for (mark of marks(); track mark.alert.id) {
          <button
            type="button"
            class="mark"
            [attr.data-severity]="mark.alert.severity"
            [style.left.%]="(mark.seconds / duration()) * 100"
            [attr.aria-label]="'Go to ' + describe(mark.alert)"
            [title]="describe(mark.alert)"
            (click)="seek.emit(Math.max(0, mark.seconds - 30))"
          ></button>
        }
      </div>

      <div class="labels" aria-hidden="true">
        @for (hour of hours(); track hour.minute) {
          <span [style.left.%]="(hour.minute / minutes()) * 100">{{ hour.label }}</span>
        }
      </div>
    </div>
  `,
  styles: `
    :host {
      display: block;
    }
    .frame {
      display: grid;
      grid-template-columns: 52px 1fr;
      grid-template-rows: 12px ${HEIGHT}px 18px;
      column-gap: 8px;
    }
    .scale {
      grid-row: 2;
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      margin: 0;
      font-size: 11px;
      color: var(--muted);
      text-align: right;
      font-variant-numeric: tabular-nums;
    }
    .plot {
      position: relative;
      grid-column: 2;
      grid-row: 2;
      border-bottom: 1px solid var(--border);
    }
    .plot:focus-within {
      outline: 2px solid var(--brand);
      outline-offset: 3px;
      border-radius: 2px;
    }
    svg {
      position: absolute;
      inset: 0;
      width: 100%;
      height: 100%;
    }
    .gap {
      fill: color-mix(in srgb, var(--offline) 22%, transparent);
    }
    .area {
      fill: color-mix(in srgb, var(--stopped) 14%, transparent);
    }
    .line {
      fill: none;
      stroke: var(--stopped);
      stroke-width: 2px;
      stroke-linejoin: round;
      vector-effect: non-scaling-stroke;
    }
    .hour {
      position: absolute;
      top: 0;
      bottom: 0;
      width: 1px;
      background: var(--border);
    }
    .playhead {
      position: absolute;
      top: -6px;
      bottom: -2px;
      width: 2px;
      margin-left: -1px;
      background: var(--text);
      pointer-events: none;
    }
    .playhead::before {
      content: '';
      position: absolute;
      top: 0;
      left: -4px;
      width: 10px;
      height: 10px;
      border-radius: 50%;
      background: var(--text);
      box-shadow: 0 0 0 2px var(--surface);
    }
    .hover {
      position: absolute;
      top: 0;
      bottom: 0;
      width: 1px;
      background: var(--muted);
      pointer-events: none;
    }
    .tip {
      position: absolute;
      bottom: calc(100% + 6px);
      left: 6px;
      padding: 4px 8px;
      border-radius: 6px;
      border: 1px solid var(--border);
      background: var(--surface-2);
      font-size: 12px;
      white-space: nowrap;
    }
    .tip.flip {
      left: auto;
      right: 6px;
    }
    input {
      position: absolute;
      inset: -6px 0 -2px;
      width: 100%;
      height: calc(100% + 8px);
      margin: 0;
      opacity: 0;
      cursor: ew-resize;
    }
    .marks {
      position: relative;
      grid-column: 2;
      grid-row: 1;
    }
    .mark {
      position: absolute;
      top: 0;
      width: 12px;
      height: 10px;
      margin-left: -6px;
      padding: 0;
      border: 0;
      background: var(--idle);
      clip-path: polygon(50% 100%, 0 0, 100% 0);
      cursor: pointer;
    }
    .mark[data-severity='critical'] {
      background: var(--stopped);
    }
    .mark:focus-visible {
      outline: 2px solid var(--brand);
      clip-path: none;
      border-radius: 2px;
    }
    .labels {
      position: relative;
      grid-column: 2;
      grid-row: 3;
      font-size: 11px;
      color: var(--muted);
      font-variant-numeric: tabular-nums;
    }
    .labels span {
      position: absolute;
      top: 4px;
      transform: translateX(-50%);
    }
  `,
})
export class ReplayTimeline {
  /** Average machines broken down in each minute. */
  readonly breakdowns = input.required<number[]>();
  /** Minutes with no data from any machine. */
  readonly noData = input.required<boolean[]>();
  readonly marks = input.required<{ seconds: number; alert: Alert }[]>();
  /** Seconds from the start of the shift. */
  readonly position = input.required<number>();
  readonly duration = input.required<number>();
  readonly start = input.required<string>();
  readonly timeZone = input.required<string>();
  readonly seek = output<number>();

  protected readonly height = HEIGHT;
  protected readonly Math = Math;
  protected readonly hover = signal<{ minute: number; clock: string; text: string } | null>(null);

  protected readonly minutes = computed(() => Math.max(1, this.breakdowns().length));
  private readonly max = computed(() => Math.max(5, Math.ceil(Math.max(0, ...this.breakdowns()))));
  protected readonly maxLabel = computed(() => String(this.max()));

  private readonly points = computed(() =>
    this.breakdowns().map((value, m) => `${m + 0.5},${(HEIGHT - (value / this.max()) * (HEIGHT - 2)).toFixed(2)}`),
  );
  protected readonly linePath = computed(() => (this.points().length ? 'M' + this.points().join('L') : ''));
  protected readonly areaPath = computed(() =>
    this.points().length ? `M0.5,${HEIGHT}L${this.points().join('L')}L${this.minutes() - 0.5},${HEIGHT}Z` : '',
  );

  protected readonly gaps = computed(() => {
    const gaps: { from: number; to: number }[] = [];
    this.noData().forEach((empty, m) => {
      if (!empty) {
        return;
      }
      const last = gaps.at(-1);
      if (last && last.to === m) {
        last.to = m + 1;
      } else {
        gaps.push({ from: m, to: m + 1 });
      }
    });
    return gaps;
  });

  /** Gridlines every hour from the start of the shift, which always starts on the hour in the plant's time. */
  protected readonly hours = computed(() => {
    const start = Date.parse(this.start());
    const result: { minute: number; label: string }[] = [];
    for (let minute = 0; minute <= this.minutes(); minute += 60) {
      result.push({ minute, label: formatClock(new Date(start + minute * 60_000), this.timeZone()) });
    }
    return result;
  });

  protected clock(seconds: number): string {
    const at = new Date(Date.parse(this.start()) + seconds * 1000);
    return new Intl.DateTimeFormat('en-IN', {
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hour12: false,
      timeZone: this.timeZone(),
    }).format(at);
  }

  protected describe(alert: Alert): string {
    const subject = alert.machineCode ?? alert.sectionName;
    return `${formatClock(alert.raisedAt, this.timeZone())}: ${subject}, ${ALERT_TITLES[alert.rule].toLowerCase()}`;
  }

  protected track(event: PointerEvent): void {
    const target = event.currentTarget as HTMLElement;
    const box = target.getBoundingClientRect();
    if (box.width <= 0) {
      return;
    }
    const minute = Math.min(this.minutes() - 1, Math.max(0, Math.floor(((event.clientX - box.left) / box.width) * this.minutes())));
    const value = this.breakdowns()[minute] ?? 0;
    this.hover.set({
      minute: minute + 0.5,
      clock: formatClock(new Date(Date.parse(this.start()) + minute * 60_000), this.timeZone()),
      text: this.noData()[minute] ? 'no data' : `${formatDecimal(value)} machines down`,
    });
  }
}

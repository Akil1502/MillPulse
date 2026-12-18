import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { formatShare } from '../core/format';

export interface HourSeries {
  /** "one" or "two": which of the two compared shifts, and so which series colour. */
  key: 'one' | 'two';
  label: string;
  /** OEE per hour of the shift, as a fraction; null where there was no data. */
  values: (number | null)[];
}

const W = 800;
const H = 200;

/**
 * OEE hour by hour for two shifts on one 0–100% scale: lines with a marker per hour, a hover column per hour, and
 * the same numbers as a table.
 */
@Component({
  selector: 'mp-hour-lines',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="chart">
      <div class="axis" aria-hidden="true">
        @for (tick of ticks; track tick) {
          <span [style.bottom.%]="tick * 100">{{ tick * 100 }}%</span>
        }
      </div>
      <div class="plot">
        @for (tick of ticks; track tick) {
          <div class="grid" [style.bottom.%]="tick * 100" aria-hidden="true"></div>
        }
        <svg [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" aria-hidden="true">
          @for (s of series(); track s.key) {
            <path [attr.class]="'line ' + s.key" [attr.d]="path(s.values)" />
          }
        </svg>
        @for (s of series(); track s.key) {
          @for (value of s.values; track $index) {
            @if (value !== null) {
              <span
                [attr.class]="'dot ' + s.key"
                [style.left.%]="x($index)"
                [style.bottom.%]="clamp(value) * 100"
                aria-hidden="true"
              ></span>
            }
          }
        }
        @for (end of ends(); track end.key) {
          <span class="end" [style.left.%]="end.x" [style.bottom.%]="end.y" aria-hidden="true">
            <i [attr.class]="'key ' + end.key"></i>{{ end.label }}
          </span>
        }
        <div class="columns" role="list" aria-label="OEE by hour of the shift">
          @for (label of labels(); track $index; let hour = $index) {
            <div
              class="column"
              role="listitem"
              tabindex="0"
              [attr.aria-label]="describe($index)"
              (mouseenter)="active.set($index)"
              (mouseleave)="active.set(null)"
              (focus)="active.set($index)"
              (blur)="active.set(null)"
            >
              @if (active() === $index) {
                <div class="cross" aria-hidden="true"></div>
                <div class="tip" role="tooltip" [class.flip]="$index >= labels().length / 2">
                  <strong>{{ label }}</strong>
                  @for (s of series(); track s.key) {
                    <span><i [attr.class]="'key ' + s.key"></i>{{ s.label }}: {{ share(s.values[hour]) }}</span>
                  }
                </div>
              }
            </div>
          }
        </div>
      </div>
      <div class="labels" aria-hidden="true">
        @for (label of labels(); track $index) {
          <span [style.left.%]="x($index)">{{ label }}</span>
        }
      </div>
    </div>

    <details>
      <summary>Show as table</summary>
      <table>
        <thead>
          <tr>
            <th scope="col">Hour</th>
            @for (s of series(); track s.key) {
              <th scope="col">{{ s.label }}</th>
            }
          </tr>
        </thead>
        <tbody>
          @for (label of labels(); track $index; let hour = $index) {
            <tr>
              <th scope="row">{{ label }}</th>
              @for (s of series(); track s.key) {
                <td>{{ share(s.values[hour]) }}</td>
              }
            </tr>
          }
        </tbody>
      </table>
    </details>
  `,
  styles: `
    :host {
      display: block;
    }
    .chart {
      display: grid;
      grid-template-columns: 40px 1fr;
      grid-template-rows: 200px auto;
      column-gap: 8px;
    }
    .axis {
      position: relative;
      font-size: 11px;
      color: var(--muted);
      font-variant-numeric: tabular-nums;
    }
    .axis span {
      position: absolute;
      right: 0;
      transform: translateY(50%);
    }
    .plot {
      position: relative;
      margin: 0 12px;
    }
    .grid {
      position: absolute;
      left: -12px;
      right: -12px;
      height: 1px;
      background: var(--border);
    }
    svg {
      position: absolute;
      inset: 0;
      width: 100%;
      height: 100%;
      overflow: visible;
    }
    .line {
      fill: none;
      stroke-width: 2px;
      stroke-linejoin: round;
      stroke-linecap: round;
      vector-effect: non-scaling-stroke;
    }
    .line.one {
      stroke: var(--series-1);
    }
    .line.two {
      stroke: var(--series-2);
    }
    .dot {
      position: absolute;
      width: 9px;
      height: 9px;
      margin: 0 0 -4.5px -4.5px;
      border-radius: 50%;
      box-shadow: 0 0 0 2px var(--surface);
      pointer-events: none;
    }
    .one {
      background: var(--series-1);
    }
    .two {
      background: var(--series-2);
    }
    .columns {
      position: absolute;
      inset: 0 -12px;
      display: grid;
      grid-template-columns: repeat(var(--n), 1fr);
    }
    .column {
      position: relative;
      outline-offset: -2px;
    }
    .column:focus-visible {
      outline: 2px solid var(--text);
      border-radius: 4px;
    }
    .cross {
      position: absolute;
      top: 0;
      bottom: 0;
      left: 50%;
      width: 1px;
      background: var(--muted);
    }
    .tip {
      position: absolute;
      top: 8px;
      left: calc(50% + 10px);
      z-index: 3;
      display: flex;
      flex-direction: column;
      gap: 3px;
      padding: 8px 10px;
      border-radius: 6px;
      background: var(--surface-2);
      border: 1px solid var(--border);
      font-size: 12px;
      white-space: nowrap;
      pointer-events: none;
    }
    .tip.flip {
      left: auto;
      right: calc(50% + 10px);
    }
    .key {
      display: inline-block;
      width: 10px;
      height: 3px;
      margin-right: 6px;
      vertical-align: middle;
      border-radius: 2px;
    }
    .end {
      position: absolute;
      transform: translate(-100%, -50%);
      margin-left: -10px;
      padding: 1px 6px;
      border-radius: 4px;
      background: color-mix(in srgb, var(--surface) 85%, transparent);
      font-size: 11px;
      font-weight: 600;
      white-space: nowrap;
      pointer-events: none;
    }
    .labels {
      position: relative;
      grid-column: 2;
      height: 22px;
      margin: 6px 12px 0;
      font-size: 11px;
      color: var(--muted);
    }
    .labels span {
      position: absolute;
      transform: translateX(-50%);
      white-space: nowrap;
    }
    details {
      margin-top: 8px;
      font-size: 13px;
    }
    summary {
      cursor: pointer;
      color: var(--muted);
    }
    table {
      margin-top: 8px;
      border-collapse: collapse;
      font-variant-numeric: tabular-nums;
    }
    th,
    td {
      padding: 4px 16px 4px 0;
      text-align: right;
    }
    th:first-child {
      text-align: left;
      font-weight: 400;
    }
    thead th {
      color: var(--muted);
      font-weight: 500;
    }
  `,
  host: { '[style.--n]': 'labels().length' },
})
export class HourLines {
  readonly series = input.required<HourSeries[]>();
  readonly labels = input.required<string[]>();

  protected readonly ticks = [0, 0.5, 1];
  protected readonly width = W;
  protected readonly height = H;
  protected readonly active = signal<number | null>(null);

  private readonly count = computed(() => Math.max(2, this.labels().length));

  /** Each line named at its last point; two ends close together are pushed apart. */
  protected readonly ends = computed(() => {
    const ends = this.series()
      .map((s) => {
        const last = s.values.reduce<number>((found, v, i) => (v === null ? found : i), -1);
        return last < 0 ? null : { key: s.key, label: s.label, x: this.x(last), y: this.clamp(s.values[last]!) * 100 };
      })
      .filter((e) => e !== null);
    if (ends.length === 2 && Math.abs(ends[0].y - ends[1].y) < 10) {
      const [low, high] = ends[0].y <= ends[1].y ? [ends[0], ends[1]] : [ends[1], ends[0]];
      const middle = (low.y + high.y) / 2;
      low.y = middle - 5;
      high.y = middle + 5;
    }
    for (const end of ends) {
      end.y = Math.min(94, Math.max(6, end.y));
    }
    return ends;
  });

  /** Horizontal position of an hour, as a percentage of the plot. */
  protected x(index: number): number {
    return (index / (this.count() - 1)) * 100;
  }

  protected clamp(value: number): number {
    return Math.min(1, Math.max(0, value));
  }

  /** A line through the hours that have data; a gap where an hour has none. */
  protected path(values: (number | null)[]): string {
    let d = '';
    let pen = false;
    values.forEach((value, i) => {
      if (value === null) {
        pen = false;
        return;
      }
      const px = ((i / (this.count() - 1)) * W).toFixed(1);
      const py = (H - this.clamp(value) * H).toFixed(1);
      d += `${pen ? 'L' : 'M'}${px},${py}`;
      pen = true;
    });
    return d;
  }

  protected share(value: number | null | undefined): string {
    return formatShare(value);
  }

  protected describe(index: number): string {
    return `${this.labels()[index]}: ` + this.series().map((s) => `${s.label} ${formatShare(s.values[index])}`).join(', ');
  }
}

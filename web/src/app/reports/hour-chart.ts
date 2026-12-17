import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { formatClock, formatDecimal, formatPercent, formatShare } from '../core/format';
import { HourReport } from '../core/models';

/**
 * OEE for each hour of the shift as columns on a 0–100% scale, with the shift's overall OEE as a reference line.
 * Hours without data (later in a running shift) are left empty. A table of the same numbers sits underneath.
 */
@Component({
  selector: 'mp-hour-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="chart">
      <div class="axis" aria-hidden="true">
        @for (tick of ticks; track tick) {
          <span [style.bottom.%]="tick * 100">{{ percentTick(tick) }}</span>
        }
      </div>
      <div class="plot">
        @for (tick of ticks; track tick) {
          <div class="grid" [style.bottom.%]="tick * 100" aria-hidden="true"></div>
        }
        @if (average() !== null) {
          <div class="reference" [style.bottom.%]="average()! * 100" aria-hidden="true">
            <span>Shift {{ percent(average()!) }}</span>
          </div>
        }
        <div class="columns" role="list" aria-label="OEE by hour">
          @for (hour of hours(); track hour.hour) {
            <div
              class="column"
              role="listitem"
              tabindex="0"
              [attr.aria-label]="describe(hour)"
              (mouseenter)="active.set(hour.hour)"
              (mouseleave)="active.set(null)"
              (focus)="active.set(hour.hour)"
              (blur)="active.set(null)"
            >
              @if (hour.oee !== null) {
                <div class="bar" [style.height.%]="clamp(hour.oee) * 100"></div>
              }
              @if (active() === hour.hour) {
                <div class="tip" role="tooltip" [class.flip]="$index >= hours().length / 2">
                  <strong>{{ range(hour) }}</strong>
                  @if (hour.oee !== null) {
                    <span>OEE {{ percent(hour.oee) }}</span>
                    <span>Availability {{ share(hour.availability) }}</span>
                    <span>Yarn {{ kg(hour.yarnKg) }} kg</span>
                  } @else {
                    <span>No data yet</span>
                  }
                </div>
              }
            </div>
          }
        </div>
      </div>
      <div class="labels" aria-hidden="true">
        @for (hour of hours(); track hour.hour) {
          <span [class.empty]="hour.oee === null">{{ clock(hour.start) }}</span>
        }
      </div>
    </div>

    <details>
      <summary>Show as table</summary>
      <table>
        <thead>
          <tr><th scope="col">Hour</th><th scope="col">OEE</th><th scope="col">Availability</th><th scope="col">Yarn (kg)</th></tr>
        </thead>
        <tbody>
          @for (hour of hours(); track hour.hour) {
            <tr>
              <th scope="row">{{ range(hour) }}</th>
              <td>{{ share(hour.oee) }}</td>
              <td>{{ share(hour.availability) }}</td>
              <td>{{ hour.oee === null ? '—' : kg(hour.yarnKg) }}</td>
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
      grid-template-rows: 180px auto;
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
    }
    .grid {
      position: absolute;
      left: 0;
      right: 0;
      height: 1px;
      background: var(--border);
    }
    .reference {
      position: absolute;
      left: 0;
      right: 0;
      z-index: 1;
      border-top: 1.5px dashed var(--muted);
      pointer-events: none;
    }
    .reference span {
      position: absolute;
      right: 0;
      bottom: 4px;
      padding: 0 4px;
      font-size: 11px;
      color: var(--muted);
      background: var(--surface);
    }
    .columns {
      position: absolute;
      inset: 0;
      display: grid;
      grid-template-columns: repeat(var(--count, 8), 1fr);
    }
    .column {
      position: relative;
      display: flex;
      align-items: flex-end;
      justify-content: center;
      outline-offset: -2px;
    }
    .column:focus-visible {
      outline: 2px solid var(--text);
      border-radius: 4px;
    }
    .column:hover .bar,
    .column:focus .bar {
      filter: brightness(1.15);
    }
    .bar {
      width: min(24px, 60%);
      border-radius: 4px 4px 0 0;
      background: var(--series-1);
    }
    .tip {
      position: absolute;
      top: 0;
      left: calc(50% + 18px);
      z-index: 3;
      display: flex;
      flex-direction: column;
      gap: 2px;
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
      right: calc(50% + 18px);
    }
    .labels {
      grid-column: 2;
      display: grid;
      grid-template-columns: repeat(var(--count, 8), 1fr);
      margin-top: 6px;
      font-size: 11px;
      color: var(--muted);
      text-align: center;
      font-variant-numeric: tabular-nums;
    }
    .labels .empty {
      opacity: 0.5;
    }
    details {
      margin-top: 12px;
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
  host: { '[style.--count]': 'hours().length' },
})
export class HourChart {
  readonly hours = input.required<HourReport[]>();
  readonly timeZone = input.required<string>();
  /** The whole shift's OEE, drawn as a reference line. */
  readonly average = input<number | null>(null);

  protected readonly ticks = [0, 0.5, 1];
  protected readonly active = signal<number | null>(null);

  protected clamp(value: number): number {
    return Math.min(1, Math.max(0, value));
  }

  protected percentTick(value: number): string {
    return `${value * 100}%`;
  }

  protected percent(value: number): string {
    return formatPercent(value);
  }

  protected share(value: number | null): string {
    return formatShare(value);
  }

  protected kg(value: number): string {
    return formatDecimal(value);
  }

  protected clock(iso: string): string {
    return formatClock(iso, this.timeZone());
  }

  protected range(hour: HourReport): string {
    const end = new Date(Date.parse(hour.start) + 3_600_000);
    return `${this.clock(hour.start)}–${formatClock(end, this.timeZone())}`;
  }

  protected describe(hour: HourReport): string {
    return hour.oee === null
      ? `${this.range(hour)}: no data yet`
      : `${this.range(hour)}: OEE ${formatPercent(hour.oee)}, availability ${formatShare(hour.availability)}, yarn ${formatDecimal(hour.yarnKg)} kg`;
  }
}

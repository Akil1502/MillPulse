import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { formatDecimal, formatPercent } from '../core/format';
import { ALERT_TITLES, Alert } from '../core/models';
import { MachineTile } from './machine-tile';
import { SectionView } from './floor-store';

@Component({
  selector: 'mp-section-panel',
  imports: [MachineTile],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="panel" [attr.aria-labelledby]="headingId()">
      <header>
        <span class="step" aria-hidden="true">{{ section().step }}</span>
        <div class="titles">
          <h2 [id]="headingId()">{{ section().layout.name }}</h2>
          <p class="kind">{{ section().tiles.length }} × {{ section().layout.kindLabel }}</p>
        </div>
        <p class="efficiency" [class.low]="isLow()" title="Average efficiency of the machines reporting">
          {{ efficiency() }}
        </p>
      </header>

      @if (section().alerts.length > 0) {
        <ul class="alerts" aria-label="Section alerts">
          @for (alert of section().alerts; track alert.id) {
            <li [attr.data-severity]="alert.severity">
              @if (alert.severity === 'critical') {
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M8 2h8l6 6v8l-6 6H8l-6-6V8z" /><path d="M12 7v6M12 16.5v.5" /></svg>
              } @else {
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2.5l10.5 18.5h-21z" /><path d="M12 9.5v5M12 17.5v.5" /></svg>
              }
              <span>{{ titles[alert.rule] }}: {{ reading(alert) }}</span>
              <span class="visually-hidden">({{ alert.severity }})</span>
            </li>
          }
        </ul>
      }

      <div class="grid" role="group" [attr.aria-label]="section().layout.name + ' machines'" [style.--columns]="section().layout.columns">
        @for (tile of section().tiles; track tile.layout.id) {
          <mp-machine-tile
            [machine]="tile.layout"
            [live]="tile.live"
            [selected]="tile.layout.id === selectedId()"
            [alert]="tile.alert"
            (pick)="pick.emit($event)"
          />
        }
      </div>

      <footer>
        <span class="count running">{{ section().running }} running</span>
        @if (section().idle > 0) {
          <span class="count idle">{{ section().idle }} planned</span>
        }
        @if (section().stopped > 0) {
          <span class="count stopped">{{ section().stopped }} down</span>
        }
        @if (section().offline > 0) {
          <span class="count offline">{{ section().offline }} offline</span>
        }
      </footer>
    </section>
  `,
  styles: `
    .panel {
      display: flex;
      flex-direction: column;
      gap: 12px;
      height: 100%;
      padding: 14px;
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: var(--radius);
    }
    header {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .step {
      display: grid;
      place-items: center;
      flex: none;
      width: 22px;
      height: 22px;
      border-radius: 50%;
      font: 600 11px/1 var(--mono);
      color: var(--brand);
      border: 1px solid color-mix(in srgb, var(--brand) 45%, transparent);
    }
    .titles {
      flex: 1;
      min-width: 0;
    }
    h2 {
      margin: 0;
      font-size: 14px;
      font-weight: 600;
      white-space: nowrap;
    }
    .kind {
      margin: 2px 0 0;
      font-size: 12px;
      color: var(--muted);
    }
    .efficiency {
      margin: 0;
      font: 600 15px/1 var(--mono);
      font-variant-numeric: tabular-nums;
      color: var(--running);
    }
    .efficiency.low {
      color: var(--idle);
    }
    .alerts {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .alerts li {
      display: flex;
      align-items: center;
      gap: 5px;
      padding: 3px 8px;
      border-radius: 6px;
      font-size: 12px;
      font-weight: 600;
      border: 1px solid color-mix(in srgb, var(--sev) 55%, transparent);
      background: color-mix(in srgb, var(--sev) 12%, transparent);
      --sev: var(--idle);
    }
    .alerts li[data-severity='critical'] {
      --sev: var(--stopped);
    }
    .alerts svg {
      width: 14px;
      height: 14px;
      color: var(--sev);
    }
    .alerts path {
      fill: none;
      stroke: currentColor;
      stroke-width: 2.4;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .grid {
      display: grid;
      grid-template-columns: repeat(var(--columns), var(--tile-size, 28px));
      gap: 4px;
    }
    footer {
      display: flex;
      flex-wrap: wrap;
      gap: 4px 12px;
      margin-top: auto;
      font-size: 12px;
      color: var(--muted);
    }
    .count::before {
      content: '';
      display: inline-block;
      width: 8px;
      height: 8px;
      margin-right: 5px;
      border-radius: 2px;
      vertical-align: 0;
    }
    .running::before {
      background: var(--running);
    }
    .idle::before {
      background: var(--idle);
    }
    .stopped::before {
      background: var(--stopped);
    }
    .offline::before {
      border: 1px dashed var(--offline);
    }
  `,
})
export class SectionPanel {
  readonly section = input.required<SectionView>();
  readonly selectedId = input<number | null>(null);
  readonly pick = output<number>();

  protected readonly headingId = computed(() => `section-${this.section().layout.code}`);
  protected readonly efficiency = computed(() => {
    const value = this.section().efficiency;
    return value === null ? '—' : formatPercent(value);
  });
  protected readonly isLow = computed(() => (this.section().efficiency ?? 1) < 0.85);
  protected readonly titles = ALERT_TITLES;

  /** The alert's reading in a few characters, for the chip. */
  protected reading(alert: Alert): string {
    switch (alert.rule) {
      case 'humidity':
        return `${formatDecimal(alert.value)}% RH`;
      case 'endBreaks':
        return `${formatDecimal(alert.value)}× normal`;
      default:
        return alert.message;
    }
  }
}

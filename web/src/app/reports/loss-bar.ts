import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { formatDecimal, formatPercent } from '../core/format';
import { Oee } from '../core/models';

interface Part {
  key: string;
  label: string;
  hours: number;
  share: number;
}

/**
 * Where the planned machine-hours went, as one tall segmented bar: fully productive time, then the three OEE
 * losses. Each block prints its share when there is room; the legend gives the hours.
 */
@Component({
  selector: 'mp-loss-bar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="bar" role="list" [attr.aria-label]="'Planned time: ' + plannedLabel() + ' machine-hours'">
      @for (part of parts(); track part.key) {
        @if (part.share > 0) {
          <div
            class="part"
            role="listitem"
            tabindex="0"
            [attr.data-part]="part.key"
            [style.flex-grow]="part.hours"
            [attr.aria-label]="describe(part)"
            (mouseenter)="active.set(part.key)"
            (mouseleave)="active.set(null)"
            (focus)="active.set(part.key)"
            (blur)="active.set(null)"
          >
            @if (part.share >= 0.07) {
              <span class="share" aria-hidden="true">{{ percent(part.share) }}</span>
            }
            @if (active() === part.key) {
              <span class="tip" role="tooltip">{{ describe(part) }}</span>
            }
          </div>
        }
      }
    </div>
    <ul class="legend">
      @for (part of parts(); track part.key) {
        <li [attr.data-part]="part.key">
          <span class="swatch" aria-hidden="true"></span>
          <span class="name">{{ part.label }}</span>
          <span class="hours">{{ hours(part.hours) }} h</span>
        </li>
      }
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }
    .bar {
      display: flex;
      gap: 2px;
      height: 28px;
    }
    .part {
      position: relative;
      flex-basis: 0;
      min-width: 2px;
      border-radius: 4px;
      background: var(--part-color);
      outline-offset: 2px;
    }
    .part:focus-visible {
      outline: 2px solid var(--text);
    }
    [data-part='productive'] {
      --part-color: var(--series-1);
    }
    [data-part='stops'] {
      --part-color: var(--series-2);
    }
    [data-part='speed'] {
      --part-color: var(--series-3);
    }
    [data-part='waste'] {
      --part-color: var(--series-4);
    }
    .share {
      position: absolute;
      left: 8px;
      top: 50%;
      transform: translateY(-50%);
      font-size: 12px;
      font-weight: 600;
      color: var(--on-series);
      white-space: nowrap;
    }
    .tip {
      position: absolute;
      bottom: calc(100% + 8px);
      left: 50%;
      transform: translateX(-50%);
      z-index: 2;
      padding: 6px 10px;
      border-radius: 6px;
      background: var(--surface-2);
      border: 1px solid var(--border);
      color: var(--text);
      font-size: 12px;
      white-space: nowrap;
      pointer-events: none;
    }
    .legend {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 20px;
      margin: 12px 0 0;
      padding: 0;
      list-style: none;
      font-size: 13px;
    }
    .legend li {
      display: flex;
      align-items: center;
      gap: 6px;
    }
    .swatch {
      width: 10px;
      height: 10px;
      border-radius: 3px;
      background: var(--part-color);
    }
    .name {
      color: var(--muted);
    }
    .hours {
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class LossBar {
  readonly oee = input.required<Oee>();
  protected readonly active = signal<string | null>(null);

  protected readonly parts = computed<Part[]>(() => {
    const o = this.oee();
    const raw = [
      { key: 'productive', label: 'Fully productive', hours: o.fullyProductiveHours },
      { key: 'stops', label: 'Lost to stops', hours: o.downtimeLossHours },
      // Running faster than rated would make this negative; it is not a loss, so it is drawn as nothing.
      { key: 'speed', label: 'Lost to slow running', hours: Math.max(0, o.speedLossHours) },
      { key: 'waste', label: 'Lost to waste', hours: o.qualityLossHours },
    ];
    const total = raw.reduce((sum, p) => sum + p.hours, 0);
    return raw.map((p) => ({ ...p, share: total > 0 ? p.hours / total : 0 }));
  });

  protected readonly plannedLabel = computed(() => formatDecimal(this.oee().plannedHours));

  protected percent(share: number): string {
    return formatPercent(share);
  }

  protected hours(value: number): string {
    return formatDecimal(value);
  }

  protected describe(part: Part): string {
    return `${part.label}: ${formatDecimal(part.hours)} machine-hours, ${formatPercent(part.share)} of planned time`;
  }
}

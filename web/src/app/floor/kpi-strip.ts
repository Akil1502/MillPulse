import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { formatDecimal, formatInteger, formatPercent } from '../core/format';
import { FloorTotals } from '../core/models';

/** The headline numbers a plant manager checks first. */
@Component({
  selector: 'mp-kpi-strip',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dl class="kpis">
      <div class="kpi">
        <dt>Plant efficiency</dt>
        <dd>
          <span class="value" [class.warn]="efficiencyLow()">{{ efficiency() }}</span>
          <span class="note">{{ efficiencyNote() }}</span>
        </dd>
      </div>
      <div class="kpi">
        <dt>Machines running</dt>
        <dd>
          <span class="value">{{ totals()?.running ?? '—' }}<small> / {{ machineCount() }}</small></span>
          <span class="mix" aria-hidden="true">
            <span class="seg running" [style.flex-grow]="totals()?.running ?? 0"></span>
            <span class="seg idle" [style.flex-grow]="totals()?.idle ?? 0"></span>
            <span class="seg stopped" [style.flex-grow]="totals()?.stopped ?? 0"></span>
            <span class="seg offline" [style.flex-grow]="totals()?.offline ?? 0"></span>
          </span>
        </dd>
      </div>
      <div class="kpi">
        <dt>Breakdowns now</dt>
        <dd>
          <span class="value" [class.alert]="(totals()?.stopped ?? 0) > 0">{{ totals()?.stopped ?? '—' }}</span>
          <span class="note">{{ totals()?.idle ?? 0 }} on planned stops</span>
        </dd>
      </div>
      <div class="kpi">
        <dt>Yarn output</dt>
        <dd>
          <span class="value">{{ yarnRate() }}<small> kg/h</small></span>
          <span class="note">at the ring frames</span>
        </dd>
      </div>
      <div class="kpi">
        <dt>Shift {{ totals()?.shiftName ?? '' }} production</dt>
        <dd>
          <span class="value">{{ shiftYarn() }}<small> kg</small></span>
          <span class="note">yarn spun this shift</span>
        </dd>
      </div>
    </dl>
  `,
  styles: `
    .kpis {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(170px, 1fr));
      gap: 12px;
      margin: 0;
    }
    .kpi {
      padding: 14px 16px;
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: var(--radius);
    }
    dt {
      font-size: 12px;
      color: var(--muted);
      letter-spacing: 0.02em;
    }
    dd {
      display: flex;
      flex-direction: column;
      gap: 6px;
      margin: 6px 0 0;
    }
    .value {
      font: 600 26px/1.1 var(--font);
    }
    .value small {
      font-size: 13px;
      font-weight: 500;
      color: var(--muted);
    }
    .value.warn {
      color: var(--idle);
    }
    .value.alert {
      color: var(--stopped);
    }
    .note {
      font-size: 12px;
      color: var(--muted);
    }
    .mix {
      display: flex;
      height: 6px;
      gap: 2px;
      border-radius: 3px;
      overflow: hidden;
    }
    .seg {
      flex-basis: 0;
      transition: flex-grow 400ms ease;
    }
    .seg.running {
      background: var(--running);
    }
    .seg.idle {
      background: var(--idle);
    }
    .seg.stopped {
      background: var(--stopped);
    }
    .seg.offline {
      background: var(--offline);
    }
  `,
})
export class KpiStrip {
  readonly totals = input<FloorTotals | null>(null);
  /** How the efficiency is averaged: over two minutes live, per minute in a replay. */
  readonly efficiencyNote = input('2-minute average');
  readonly machineCount = input(0);

  protected readonly efficiency = computed(() => {
    const totals = this.totals();
    return totals ? formatPercent(totals.efficiency) : '—';
  });
  protected readonly efficiencyLow = computed(() => (this.totals()?.efficiency ?? 1) < 0.85);
  protected readonly yarnRate = computed(() => {
    const totals = this.totals();
    return totals ? formatInteger(totals.yarnKgPerHour) : '—';
  });
  protected readonly shiftYarn = computed(() => {
    const totals = this.totals();
    return totals ? formatDecimal(totals.shiftYarnKg) : '—';
  });
}

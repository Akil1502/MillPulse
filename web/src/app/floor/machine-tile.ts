import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { formatPercent, machineNumber } from '../core/format';
import { ALERT_TITLES, Alert, MachineLayout, MachineSnapshot, STATE_LABELS, STOP_REASONS } from '../core/models';

/**
 * One machine on the floor map. Colour shows the state, and a pattern backs it up for colour-blind users:
 * breakdowns are hatched and pulse, offline machines have a dashed outline. The bar along the bottom is efficiency.
 */
@Component({
  selector: 'mp-machine-tile',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      class="tile"
      [attr.data-state]="state()"
      [class.selected]="selected()"
      [attr.aria-pressed]="selected()"
      [attr.aria-label]="label()"
      [title]="label()"
      (click)="pick.emit(machine().id)"
    >
      <span class="number">{{ number() }}</span>
      <span class="efficiency" [style.width.%]="efficiencyWidth()"></span>
      @if (alert(); as a) {
        <span class="flag" [attr.data-severity]="a.severity" aria-hidden="true"></span>
      }
    </button>
  `,
  styles: `
    :host {
      display: block;
    }
    .tile {
      position: relative;
      display: grid;
      place-items: center;
      width: var(--tile-size, 28px);
      height: var(--tile-size, 28px);
      padding: 0;
      border: 1px solid transparent;
      border-radius: 5px;
      font: 600 10px/1 var(--mono);
      font-variant-numeric: tabular-nums;
      color: #04130a;
      background: var(--running);
      cursor: pointer;
      overflow: hidden;
      transition: background-color 300ms ease, transform 120ms ease;
    }
    .tile:hover {
      transform: scale(1.12);
      z-index: 1;
    }
    .tile:focus-visible {
      outline: 2px solid var(--brand);
      outline-offset: 2px;
    }
    .tile.selected {
      outline: 2px solid var(--text);
      outline-offset: 2px;
    }
    .tile[data-state='idle'] {
      background: var(--idle);
      color: #1f1300;
    }
    .tile[data-state='stopped'] {
      background-color: var(--stopped);
      background-image: repeating-linear-gradient(135deg, rgb(0 0 0 / 0.22) 0 3px, transparent 3px 6px);
      color: #1d0404;
      animation: pulse 1.6s ease-out infinite;
    }
    .tile[data-state='offline'] {
      background: var(--surface-2);
      border: 1px dashed var(--offline);
      color: var(--muted);
    }
    /* A folded corner: a shape of its own, clear of the number, with a dark edge so it shows on any tile colour. */
    .flag,
    .flag::after {
      position: absolute;
      top: 0;
      right: 0;
      clip-path: polygon(0 0, 100% 0, 100% 100%);
    }
    .flag {
      width: 14px;
      height: 14px;
      background: var(--bg);
    }
    .flag::after {
      content: '';
      width: 11px;
      height: 11px;
      background: var(--idle);
    }
    .flag[data-severity='critical']::after {
      background: var(--stopped);
    }
    .efficiency {
      position: absolute;
      left: 0;
      bottom: 0;
      height: 3px;
      background: rgb(0 0 0 / 0.35);
    }
    @keyframes pulse {
      0% {
        box-shadow: 0 0 0 0 rgb(239 68 68 / 0.7);
      }
      100% {
        box-shadow: 0 0 0 7px rgb(239 68 68 / 0);
      }
    }
    @media (prefers-reduced-motion: reduce) {
      .tile {
        transition: none;
      }
      .tile[data-state='stopped'] {
        animation: none;
      }
    }
  `,
})
export class MachineTile {
  readonly machine = input.required<MachineLayout>();
  readonly live = input<MachineSnapshot>();
  readonly selected = input(false);
  /** The machine's most severe open alert. */
  readonly alert = input<Alert>();
  readonly pick = output<number>();

  protected readonly state = computed(() => this.live()?.state ?? 'offline');
  protected readonly number = computed(() => machineNumber(this.machine().code));
  protected readonly efficiencyWidth = computed(() => Math.min(100, (this.live()?.efficiency ?? 0) * 100));

  protected readonly label = computed(() => {
    const alert = this.alert();
    const suffix = alert ? `; ${alert.severity} alert: ${ALERT_TITLES[alert.rule].toLowerCase()}` : '';
    return this.stateLabel() + suffix;
  });

  private readonly stateLabel = computed(() => {
    const live = this.live();
    const code = this.machine().code;
    if (!live || live.state === 'offline') {
      return `${code}: offline, no data`;
    }
    if (live.state === 'running') {
      return `${code}: running, ${formatPercent(live.efficiency)} efficiency`;
    }
    return `${code}: ${STATE_LABELS[live.state].toLowerCase()}, ${STOP_REASONS[live.stopCode].toLowerCase()}`;
  });
}

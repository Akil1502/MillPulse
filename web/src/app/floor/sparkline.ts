import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { SpeedPoint } from './floor-store';

/**
 * Step chart of a machine's speed over the last few minutes. Readings are only sent when something changes, so the
 * line holds each value until the next one, which is what the machine did.
 */
@Component({
  selector: 'mp-sparkline',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg [attr.viewBox]="'0 0 ' + width + ' ' + height" preserveAspectRatio="none" role="img" [attr.aria-label]="label()">
      <line class="guide" x1="0" [attr.y1]="y(1)" [attr.x2]="width" [attr.y2]="y(1)" />
      <line class="guide" x1="0" [attr.y1]="y(0)" [attr.x2]="width" [attr.y2]="y(0)" />
      @if (path()) {
        <path class="area" [attr.d]="path() + ' L ' + width + ' ' + y(0) + ' L ' + firstX() + ' ' + y(0) + ' Z'" />
        <path class="line" [attr.d]="path()" />
      }
    </svg>
  `,
  styles: `
    svg {
      display: block;
      width: 100%;
      height: 72px;
    }
    .guide {
      stroke: var(--border);
      stroke-dasharray: 3 3;
      vector-effect: non-scaling-stroke;
    }
    .line {
      fill: none;
      stroke: var(--brand);
      stroke-width: 1.5;
      vector-effect: non-scaling-stroke;
    }
    .area {
      fill: color-mix(in srgb, var(--brand) 14%, transparent);
    }
  `,
})
export class Sparkline {
  readonly points = input<SpeedPoint[]>([]);
  readonly now = input(Date.now());
  readonly windowMs = input(180_000);
  readonly label = input('Speed history');

  protected readonly width = 300;
  protected readonly height = 72;

  protected y(ratio: number): number {
    const top = 6;
    const bottom = this.height - 4;
    return bottom - Math.max(0, Math.min(1.05, ratio)) * (bottom - top);
  }

  private x(t: number): number {
    const start = this.now() - this.windowMs();
    return Math.max(0, ((t - start) / this.windowMs()) * this.width);
  }

  protected readonly firstX = computed(() => {
    const first = this.points()[0];
    return first ? this.x(first.t) : 0;
  });

  protected readonly path = computed(() => {
    const points = this.points();
    if (points.length === 0) {
      return '';
    }
    let d = `M ${this.x(points[0].t)} ${this.y(points[0].ratio)}`;
    for (let i = 1; i < points.length; i++) {
      d += ` H ${this.x(points[i].t)} V ${this.y(points[i].ratio)}`;
    }
    return `${d} H ${this.width}`;
  });
}

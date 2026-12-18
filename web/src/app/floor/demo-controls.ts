import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { FloorApi } from '../core/floor-api';
import { SectionLayout } from '../core/models';

/** Lets a visitor make something happen on the floor, so they can watch the system react. */
@Component({
  selector: 'mp-demo-controls',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="demo" (submit)="$event.preventDefault(); start()">
      <p class="title"><span class="badge">Demo</span></p>
      <label>
        <span class="visually-hidden">Scenario</span>
        <select name="scenario" [ngModel]="scenario()" (ngModelChange)="pickScenario($event)" [disabled]="busy()">
          <option value="power">Cut the power</option>
          <option value="humid">Humidity too high</option>
          <option value="dry">Humidity too low</option>
        </select>
      </label>
      <label>
        <span class="visually-hidden">Section</span>
        <select name="section" [(ngModel)]="sectionCode" [disabled]="busy()">
          @for (section of sections(); track section.code) {
            <option [value]="section.code">in {{ section.name }}</option>
          }
        </select>
      </label>
      <label>
        <span class="visually-hidden">For how long</span>
        <select name="duration" [ngModel]="durationSeconds()" (ngModelChange)="durationSeconds.set($event)" [disabled]="busy()">
          @for (option of durations(); track option.seconds) {
            <option [ngValue]="option.seconds">{{ option.label }}</option>
          }
        </select>
      </label>
      <button type="submit" class="danger" [disabled]="busy() || !sectionCode">Start</button>
      <button type="button" class="quiet" [disabled]="busy()" (click)="restore()">Back to normal</button>
      <p class="message" [class.error]="isError()" aria-live="polite">{{ message() }}</p>
    </form>
  `,
  styles: `
    .demo {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
      margin: 0;
    }
    .title {
      margin: 0 4px 0 0;
      font-size: 13px;
      font-weight: 600;
    }
    .badge {
      margin-right: 6px;
      padding: 2px 6px;
      border-radius: 4px;
      font-size: 11px;
      font-weight: 600;
      color: var(--brand);
      background: color-mix(in srgb, var(--brand) 14%, transparent);
    }
    select,
    button {
      height: 32px;
      padding: 0 10px;
      border-radius: 8px;
      border: 1px solid var(--border);
      background: var(--surface-2);
      color: var(--text);
      font: inherit;
      font-size: 13px;
    }
    button {
      cursor: pointer;
      font-weight: 600;
    }
    button:disabled,
    select:disabled {
      opacity: 0.55;
      cursor: not-allowed;
    }
    .danger {
      background: var(--stopped);
      border-color: var(--stopped);
      color: #1d0404;
    }
    .quiet:hover:not(:disabled) {
      border-color: var(--muted);
    }
    select:focus-visible,
    button:focus-visible {
      outline: 2px solid var(--brand);
      outline-offset: 2px;
    }
    .message {
      flex-basis: 100%;
      min-height: 1.2em;
      margin: 0;
      font-size: 12px;
      color: var(--muted);
    }
    .message.error {
      color: var(--stopped);
    }
  `,
})
export class DemoControls {
  private readonly api = inject(FloorApi);

  readonly sections = input<SectionLayout[]>([]);

  protected sectionCode = 'RA';
  protected readonly scenario = signal<'power' | 'humid' | 'dry'>('power');
  protected readonly durations = computed(() =>
    this.scenario() === 'power'
      ? [
          { seconds: 30, label: 'for 30 s' },
          { seconds: 60, label: 'for 1 min' },
          { seconds: 120, label: 'for 2 min' },
        ]
      : [
          { seconds: 300, label: 'for 5 min' },
          { seconds: 600, label: 'for 10 min' },
          { seconds: 900, label: 'for 15 min' },
        ],
  );
  protected readonly durationSeconds = signal(60);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly isError = signal(false);

  protected pickScenario(scenario: 'power' | 'humid' | 'dry'): void {
    this.scenario.set(scenario);
    this.durationSeconds.set(scenario === 'power' ? 60 : 600);
  }

  protected start(): Promise<void> {
    const scenario = this.scenario();
    if (scenario === 'power') {
      return this.run(() => this.api.cutPower(this.sectionCode, this.durationSeconds()));
    }
    // About 15 points either way: enough for a humidity alert in a minute and an end-breaks alert a few minutes later.
    return this.run(() =>
      this.api.driftHumidity(this.sectionCode, scenario === 'humid' ? 15 : -15, this.durationSeconds()),
    );
  }

  protected restore(): Promise<void> {
    return this.run(() => this.api.restorePower());
  }

  private async run(action: () => ReturnType<FloorApi['restorePower']>): Promise<void> {
    this.busy.set(true);
    this.isError.set(false);
    this.message.set('');
    try {
      const result = await firstValueFrom(action());
      this.message.set(result.message);
    } catch (error) {
      this.isError.set(true);
      this.message.set(error instanceof Error ? error.message : 'Something went wrong.');
    } finally {
      this.busy.set(false);
    }
  }
}

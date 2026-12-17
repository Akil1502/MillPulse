import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { friendlyMessage } from '../core/floor-api';
import { formatClock, formatDate, formatDecimal, formatPercent, formatShare } from '../core/format';
import { LossReport, MachineReport, ShiftReport, ShiftSummary, STOP_REASONS, StopCode } from '../core/models';
import { HourChart } from './hour-chart';
import { LossBar } from './loss-bar';

const REFRESH_MS = 60_000;

/** OEE and losses for one shift, with links to the recent shifts and an Excel export. */
@Component({
  selector: 'mp-report-page',
  imports: [RouterLink, LossBar, HourChart],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './report-page.html',
  styleUrl: './report-page.scss',
})
export class ReportPage {
  private readonly router = inject(Router);

  /** From the query string; without them the page shows the current shift. */
  readonly date = input<string>();
  readonly shift = input<string>();

  protected readonly shiftNames = ['A', 'B', 'C'];

  protected readonly recent = httpResource<ShiftSummary[]>(() => '/api/reports/shifts?count=9');

  protected readonly selection = computed(() => {
    const date = this.date();
    const shift = this.shift();
    if (date && shift) {
      return { date, shift };
    }
    const current = this.recent.hasValue() ? this.recent.value()[0] : undefined;
    return current ? { date: current.date, shift: current.shift } : undefined;
  });

  protected readonly report = httpResource<ShiftReport>(() => {
    const selected = this.selection();
    return selected ? `/api/reports/shift?date=${selected.date}&shift=${selected.shift}` : undefined;
  });

  protected readonly data = computed(() => (this.report.hasValue() ? this.report.value() : undefined));
  protected readonly error = computed(() => {
    const error = this.report.error() ?? this.recent.error();
    return error ? friendlyMessage(error) : null;
  });

  protected readonly today = computed(() => (this.recent.hasValue() ? this.recent.value()[0]?.date : undefined));

  protected readonly excelUrl = computed(() => {
    const selected = this.selection();
    return selected ? `/api/reports/shift.xlsx?date=${selected.date}&shift=${selected.shift}` : null;
  });

  protected readonly period = computed(() => {
    const report = this.data();
    return report
      ? `${formatClock(report.start, report.timeZone)}–${formatClock(report.end, report.timeZone)}`
      : '';
  });

  protected readonly status = computed(() => {
    const report = this.data();
    if (!report) {
      return '';
    }
    return report.inProgress
      ? `In progress · data until ${formatClock(report.dataUntil, report.timeZone)} · updates every minute`
      : 'Complete';
  });

  protected readonly maxLossMinutes = computed(() => Math.max(1, ...(this.data()?.losses.map((l) => l.minutes) ?? [])));

  /** The ten machines that lost the most, among those that reported. */
  protected readonly worstMachines = computed<MachineReport[]>(() =>
    [...(this.data()?.machines ?? [])]
      .filter((m) => m.oee.plannedHours > 0)
      .sort((a, b) => a.oee.oee - b.oee.oee)
      .slice(0, 10),
  );

  constructor() {
    // A running shift keeps changing: refresh it in the background, without blanking the page.
    effect((onCleanup) => {
      if (this.data()?.inProgress) {
        const timer = setInterval(() => this.report.reload(), REFRESH_MS);
        onCleanup(() => clearInterval(timer));
      }
    });
  }

  protected isSelected(item: ShiftSummary): boolean {
    const selected = this.selection();
    return selected?.date === item.date && selected.shift === item.shift;
  }

  protected go(date: string, shift: string): void {
    if (date && shift) {
      void this.router.navigate([], { queryParams: { date, shift } });
    }
  }

  protected readonly formatDate = formatDate;
  protected readonly percent = formatPercent;
  protected readonly share = formatShare;
  protected readonly decimal = formatDecimal;

  protected reason(code: StopCode | null): string {
    return code ? STOP_REASONS[code] : '—';
  }

  protected lossWidth(loss: LossReport): number {
    return (loss.minutes / this.maxLossMinutes()) * 100;
  }
}

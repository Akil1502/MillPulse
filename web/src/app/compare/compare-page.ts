import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { friendlyMessage } from '../core/floor-api';
import { formatDate, formatDecimal, formatPercent, formatShare } from '../core/format';
import { ShiftReport, ShiftSummary, STOP_REASONS, StopCode } from '../core/models';
import { HourLines, HourSeries } from './hour-lines';

type Format = 'share' | 'kg' | 'minutes';

interface Row {
  label: string;
  one: number | null;
  two: number | null;
  format: Format;
  /** Whether a higher number is the better one, which decides how a change is described. */
  higherIsBetter: boolean;
}

/** Two shifts side by side: headline figures with the change, OEE hour by hour, sections and stops. */
@Component({
  selector: 'mp-compare-page',
  imports: [RouterLink, HourLines],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './compare-page.html',
  styleUrl: './compare-page.scss',
})
export class ComparePage {
  private readonly router = inject(Router);

  /** From the query string, as "2026-12-17.B". Defaults to the two latest shifts with data. */
  readonly a = input<string>();
  readonly b = input<string>();

  protected readonly recent = httpResource<ShiftSummary[]>(() => '/api/reports/shifts?count=21');
  private readonly withData = computed(() => (this.recent.hasValue() ? this.recent.value().filter((s) => s.oee !== null) : []));

  protected readonly keyTwo = computed(() => this.b() ?? key(this.withData()[0]));
  /** Without a first shift given, the shift with data just before the second one. */
  protected readonly keyOne = computed(() => {
    if (this.a()) {
      return this.a();
    }
    const shifts = this.withData();
    const second = shifts.findIndex((s) => key(s) === this.keyTwo());
    return key(shifts[second >= 0 ? second + 1 : 1] ?? shifts[0]);
  });

  protected readonly one = httpResource<ShiftReport>(() => reportUrl(this.keyOne()));
  protected readonly two = httpResource<ShiftReport>(() => reportUrl(this.keyTwo()));

  protected readonly reportOne = computed(() => (this.one.hasValue() ? this.one.value() : undefined));
  protected readonly reportTwo = computed(() => (this.two.hasValue() ? this.two.value() : undefined));
  protected readonly error = computed(() => {
    const error = this.one.error() ?? this.two.error() ?? this.recent.error();
    return error ? friendlyMessage(error) : null;
  });

  protected readonly options = computed(() => (this.recent.hasValue() ? this.recent.value() : []));
  protected readonly nameOne = computed(() => name(this.reportOne()));
  protected readonly nameTwo = computed(() => name(this.reportTwo()));

  protected readonly rows = computed<Row[]>(() => {
    const one = this.reportOne();
    const two = this.reportTwo();
    if (!one || !two) {
      return [];
    }
    const stopMinutes = (r: ShiftReport, planned: boolean) =>
      r.losses.filter((l) => l.planned === planned).reduce((sum, l) => sum + l.minutes, 0);
    return [
      { label: 'OEE', one: one.plant.oee, two: two.plant.oee, format: 'share', higherIsBetter: true },
      { label: 'Availability', one: one.plant.availability, two: two.plant.availability, format: 'share', higherIsBetter: true },
      { label: 'Performance', one: one.plant.performance, two: two.plant.performance, format: 'share', higherIsBetter: true },
      { label: 'Quality', one: one.plant.quality, two: two.plant.quality, format: 'share', higherIsBetter: true },
      { label: 'Yarn produced', one: one.yarnKg, two: two.yarnKg, format: 'kg', higherIsBetter: true },
      { label: 'Waste', one: one.wasteKg, two: two.wasteKg, format: 'kg', higherIsBetter: false },
      { label: 'Breakdowns', one: stopMinutes(one, false), two: stopMinutes(two, false), format: 'minutes', higherIsBetter: false },
      { label: 'Planned stops', one: stopMinutes(one, true), two: stopMinutes(two, true), format: 'minutes', higherIsBetter: false },
    ];
  });

  protected readonly partial = computed(() => [this.reportOne(), this.reportTwo()].some((r) => r?.inProgress));

  protected readonly hourSeries = computed<HourSeries[]>(() => [
    { key: 'one', label: this.nameOne(), values: this.reportOne()?.hours.map((h) => h.oee) ?? [] },
    { key: 'two', label: this.nameTwo(), values: this.reportTwo()?.hours.map((h) => h.oee) ?? [] },
  ]);
  protected readonly hourLabels = computed(() =>
    Array.from({ length: Math.max(this.reportOne()?.hours.length ?? 0, this.reportTwo()?.hours.length ?? 0) }, (_, i) => `Hour ${i + 1}`),
  );

  protected readonly sections = computed(() => {
    const two = new Map((this.reportTwo()?.sections ?? []).map((s) => [s.code, s]));
    return (this.reportOne()?.sections ?? []).map((s) => ({
      name: s.name,
      one: s.oee.plannedHours > 0 ? s.oee.oee : null,
      two: (two.get(s.code)?.oee.plannedHours ?? 0) > 0 ? two.get(s.code)!.oee.oee : null,
    }));
  });

  /**
   * The section chart's scale: from a little below the lowest value to 100%. A dumbbell shows values by position,
   * not length, so it does not need to start at zero, and OEE values sit close together near the top.
   */
  protected readonly scale = computed(() => {
    const values = this.sections().flatMap((s) => [s.one, s.two]).filter((v) => v !== null);
    const low = values.length > 0 ? Math.max(0, Math.floor((Math.min(...values) - 0.05) * 10) / 10) : 0;
    return { low, mid: (low + 1) / 2 };
  });

  /** Position on the section scale, as a percentage. */
  protected place(value: number): number {
    const { low } = this.scale();
    return ((Math.min(1, Math.max(low, value)) - low) / (1 - low)) * 100;
  }

  protected readonly losses = computed(() => {
    const byReason = new Map<StopCode, { one: number; two: number; planned: boolean }>();
    for (const [side, report] of [['one', this.reportOne()], ['two', this.reportTwo()]] as const) {
      for (const loss of report?.losses ?? []) {
        const entry = byReason.get(loss.reason) ?? { one: 0, two: 0, planned: loss.planned };
        entry[side] = loss.minutes;
        byReason.set(loss.reason, entry);
      }
    }
    const rows = [...byReason.entries()]
      .map(([reason, v]) => ({ reason, label: STOP_REASONS[reason], ...v }))
      .sort((x, y) => Math.max(y.one, y.two) - Math.max(x.one, x.two));
    const max = Math.max(1, ...rows.flatMap((r) => [r.one, r.two]));
    return rows.map((r) => ({ ...r, widthOne: (r.one / max) * 100, widthTwo: (r.two / max) * 100 }));
  });

  protected choose(side: 'a' | 'b', value: string): void {
    void this.router.navigate([], {
      queryParams: { a: side === 'a' ? value : this.keyOne(), b: side === 'b' ? value : this.keyTwo() },
    });
  }

  protected optionKey(summary: ShiftSummary): string {
    return key(summary) ?? '';
  }

  protected optionLabel(summary: ShiftSummary): string {
    return `Shift ${summary.shift} · ${formatDate(summary.date)}${summary.oee === null ? ' (no data)' : ''}`;
  }

  protected value(row: Row, value: number | null): string {
    if (value === null) {
      return '—';
    }
    return row.format === 'share' ? formatPercent(value) : `${formatDecimal(value)} ${row.format === 'kg' ? 'kg' : 'min'}`;
  }

  /** The change from the first shift to the second, in words a person reads the same way every time. */
  /** The arrow follows the direction of the change; the colour (and the hidden word) says whether that is good. */
  protected change(row: Row): { text: string; tone: 'better' | 'worse' | 'same'; up: boolean } {
    if (row.one === null || row.two === null) {
      return { text: '—', tone: 'same', up: false };
    }
    const diff = row.two - row.one;
    const shown = row.format === 'share' ? diff * 100 : diff;
    if (Math.abs(shown) < 0.05) {
      return { text: 'no change', tone: 'same', up: false };
    }
    const sign = diff > 0 ? '+' : '−';
    const magnitude = formatDecimal(Math.abs(shown));
    const text =
      row.format === 'share'
        ? `${sign}${magnitude} points`
        : `${sign}${magnitude} ${row.format === 'kg' ? 'kg' : 'min'}` +
          (row.one > 0 ? ` (${sign}${formatDecimal(Math.abs(diff / row.one) * 100)}%)` : '');
    return { text, tone: diff > 0 === row.higherIsBetter ? 'better' : 'worse', up: diff > 0 };
  }

  protected share(value: number | null): string {
    return formatShare(value);
  }

  protected decimal(value: number): string {
    return formatDecimal(value);
  }

  protected readonly Math = Math;
}

function key(summary: ShiftSummary | undefined): string | undefined {
  return summary ? `${summary.date}.${summary.shift}` : undefined;
}

function reportUrl(shiftKey: string | undefined): string | undefined {
  const match = shiftKey?.match(/^(\d{4}-\d{2}-\d{2})\.([ABC])$/);
  return match ? `/api/reports/shift?date=${match[1]}&shift=${match[2]}` : undefined;
}

function name(report: ShiftReport | undefined): string {
  return report ? `${report.shift} · ${formatDate(report.date)}` : '';
}

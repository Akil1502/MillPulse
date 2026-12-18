// Small, locale-aware formatters. Numbers use the Indian digit grouping (1,23,456) via en-IN.

const LOCALE = 'en-IN';

const integer = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 0 });
const oneDecimal = new Intl.NumberFormat(LOCALE, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const percent = new Intl.NumberFormat(LOCALE, { style: 'percent', maximumFractionDigits: 1, minimumFractionDigits: 1 });

export function formatInteger(value: number): string {
  return integer.format(value);
}

export function formatDecimal(value: number): string {
  return oneDecimal.format(value);
}

export function formatPercent(fraction: number): string {
  return percent.format(fraction);
}

/** "45 s", "3 min 05 s", "2 h 14 min". */
export function formatDuration(milliseconds: number): string {
  const totalSeconds = Math.max(0, Math.floor(milliseconds / 1000));
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;
  if (hours > 0) {
    return `${hours} h ${String(minutes).padStart(2, '0')} min`;
  }
  if (minutes > 0) {
    return `${minutes} min ${String(seconds).padStart(2, '0')} s`;
  }
  return `${seconds} s`;
}

/** Time of day in the plant's time zone, for example "14:00". */
export function formatClock(iso: string | Date, timeZone: string): string {
  return new Intl.DateTimeFormat(LOCALE, { hour: '2-digit', minute: '2-digit', hour12: false, timeZone }).format(
    typeof iso === 'string' ? new Date(iso) : iso,
  );
}

/** Two-digit machine number from a code such as "RA-07". */
export function machineNumber(code: string): string {
  return code.slice(code.lastIndexOf('-') + 1);
}

/** A production date such as "2026-12-17" as "17 Dec 2026". */
export function formatDate(isoDate: string): string {
  return new Intl.DateTimeFormat(LOCALE, { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }).format(
    new Date(`${isoDate}T00:00:00Z`),
  );
}

/** A share that may be unknown (a machine that never ran has no performance). */
export function formatShare(fraction: number | null | undefined): string {
  return fraction === null || fraction === undefined ? '—' : formatPercent(fraction);
}

/** How long ago something happened, coarsely: "just now", "4 min ago", "2 h 05 min ago". */
export function formatAge(milliseconds: number): string {
  const minutes = Math.floor(Math.max(0, milliseconds) / 60_000);
  if (minutes < 1) {
    return 'just now';
  }
  if (minutes < 60) {
    return `${minutes} min ago`;
  }
  return `${Math.floor(minutes / 60)} h ${String(minutes % 60).padStart(2, '0')} min ago`;
}

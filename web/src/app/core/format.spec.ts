import { describe, expect, it } from 'vitest';
import { formatAge, formatClock, formatDuration, formatInteger, formatPercent, machineNumber } from './format';

describe('format', () => {
  it('groups digits the Indian way', () => {
    expect(formatInteger(123456.4)).toBe('1,23,456');
  });

  it('shows efficiency with one decimal', () => {
    expect(formatPercent(0.9037)).toBe('90.4%');
  });

  it.each([
    [0, '0 s'],
    [45_900, '45 s'],
    [185_000, '3 min 05 s'],
    [8_040_000, '2 h 14 min'],
    [-5_000, '0 s'],
  ])('formats %d ms as "%s"', (ms, expected) => {
    expect(formatDuration(ms)).toBe(expected);
  });

  it('shows the time in the plant time zone, not the browser one', () => {
    expect(formatClock('2026-12-17T08:30:00Z', 'Asia/Kolkata')).toBe('14:00');
  });

  it('takes the number from a machine code', () => {
    expect(machineNumber('RA-07')).toBe('07');
  });

  it('says how long ago something happened, coarsely', () => {
    expect(formatAge(20_000)).toBe('just now');
    expect(formatAge(4 * 60_000 + 59_000)).toBe('4 min ago');
    expect(formatAge(125 * 60_000)).toBe('2 h 05 min ago');
  });
});

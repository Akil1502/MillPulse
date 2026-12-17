import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { DICTIONARIES, I18n } from './i18n';

const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();

describe('I18n', () => {
  beforeEach(() => localStorage.clear());

  it('has a Tamil text for every English one, with the same placeholders', () => {
    for (const [key, english] of Object.entries(DICTIONARIES.en)) {
      const tamil = DICTIONARIES.ta[key as keyof typeof DICTIONARIES.en];
      expect(tamil, key).toBeTruthy();
      expect(placeholders(tamil), key).toEqual(placeholders(english));
    }
  });

  it('leaves no English words on Tamil screens except names', () => {
    const allowed = /^(A|B|MillPulse)$/;
    for (const [key, text] of Object.entries(DICTIONARIES.ta)) {
      const latinWords = text.replace(/\{\w+\}/g, '').match(/[A-Za-z]+/g) ?? [];
      expect(latinWords.filter((w) => !allowed.test(w)), key).toEqual([]);
    }
  });

  it('fills in placeholders and switches language', () => {
    const i18n = TestBed.inject(I18n);
    i18n.setLang('en');
    expect(i18n.t('whyStopped', { machine: 'RA-07' })).toBe('Why did RA-07 stop?');

    i18n.setLang('ta');
    expect(i18n.t('whyStopped', { machine: 'RA-07' })).toBe('RA-07 ஏன் நின்றது?');
    expect(i18n.reason('electrical')).toBe('மின் கோளாறு');
    expect(localStorage.getItem('millpulse.lang')).toBe('ta');
  });

  it('remembers the language for the next visit', () => {
    localStorage.setItem('millpulse.lang', 'ta');

    expect(TestBed.inject(I18n).lang()).toBe('ta');
  });

  it('writes durations in the chosen language', () => {
    const i18n = TestBed.inject(I18n);
    i18n.setLang('en');
    expect(i18n.duration(45_000)).toBe('45 s');
    expect(i18n.duration(185_000)).toBe('3 min 05 s');
    expect(i18n.duration(2 * 3_600_000 + 14 * 60_000)).toBe('2 h 14 min');

    i18n.setLang('ta');
    expect(i18n.duration(185_000)).toBe('3 நிமிடம் 05 வினாடி');
    expect(i18n.duration(3_600_000 + 8 * 60_000)).toBe('1 மணி நேரம் 08 நிமிடம்');
  });

  it('names sections in Tamil and falls back to the given name', () => {
    const i18n = TestBed.inject(I18n);
    i18n.setLang('ta');

    expect(i18n.sectionName('RA', 'Ring Spinning A')).toBe('ரிங் ஸ்பின்னிங்\u00A0A');
    expect(i18n.sectionName('ZZ', 'New section')).toBe('New section');
  });
});

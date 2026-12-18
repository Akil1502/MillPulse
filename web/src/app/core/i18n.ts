import { Injectable, computed, signal } from '@angular/core';
import { Role, StopCode } from './models';

// Text for the operator page, in English and Tamil. The Tamil dictionary must have every English key,
// which the compiler checks through the Messages type.

export type Lang = 'en' | 'ta';

const en = {
  title: 'Stop reasons',
  dashboard: 'Dashboard',
  language: 'Language',
  section: 'Section',
  chooseSection: 'Which section are you working in?',
  chooseSectionHint: 'You can change it later from the top of the page.',
  needsReason: 'Needs a reason',
  needsReasonHint: 'Machines stopped by a fault for more than a minute. Tap one and choose why it stopped.',
  allClear: 'Nothing to confirm. Every stop has a reason.',
  earlier: 'Other stops, last 8 hours',
  noEarlier: 'No other stops in the last 8 hours.',
  showMore: 'Show more',
  machineSays: 'Machine says',
  confirmed: 'Confirmed',
  change: 'Change',
  whyStopped: 'Why did {machine} stop?',
  stoppedAt: 'Stopped at {time}, {duration} so far',
  stoppedBetween: 'Stopped {start}–{end}, {duration}',
  cancel: 'Cancel',
  saved: 'Saved: {machine}, {reason}',
  saveFailed: 'Could not save. Check the connection and try again.',
  offline: 'Cannot reach the server. Trying again…',
  updated: 'Updated {time}',
  loading: 'Loading…',
  hours: '{n} h',
  minutes: '{n} min',
  seconds: '{n} s',
  'reason.none': 'Running',
  'reason.doffing': 'Doffing',
  'reason.countChange': 'Count change',
  'reason.mechanical': 'Mechanical fault',
  'reason.electrical': 'Electrical fault',
  'reason.materialShortage': 'Waiting for material',
  'reason.qualityStop': 'Quality stop',
  'reason.powerFailure': 'Power failure',
  signInTitle: 'Sign in',
  signInIntro: 'The live floor of the mill, its reports and its alerts.',
  userName: 'Username',
  password: 'Password',
  signIn: 'Sign in',
  signingIn: 'Signing in…',
  sessionEnded: 'Your session has ended. Sign in again.',
  demoTitle: 'Try the demo',
  demoIntro: 'Sign in as one of the demo accounts. Each has a different role, so each sees different actions.',
  'role.operator': 'Operator',
  'role.maintenance': 'Maintenance',
  'role.supervisor': 'Supervisor',
  'role.manager': 'Manager',
  signedInAs: 'Signed in as {name}',
  signOut: 'Sign out',
  cannotConfirm: 'Your role cannot confirm stop reasons. You can still see them.',
  confirmedBy: 'Confirmed by {name}',
  wrongCredentials: 'Wrong username or password. After five wrong tries an account waits five minutes.',
  somethingWrong: 'Something went wrong. Try again.',
};

export type MessageKey = keyof typeof en;
type Messages = Record<MessageKey, string>;

const ta: Messages = {
  title: 'நிறுத்தக் காரணங்கள்',
  dashboard: 'டாஷ்போர்டு',
  language: 'மொழி',
  section: 'பிரிவு',
  chooseSection: 'நீங்கள் எந்தப் பிரிவில் வேலை செய்கிறீர்கள்?',
  chooseSectionHint: 'பிறகு பக்கத்தின் மேலிருந்து மாற்றலாம்.',
  needsReason: 'காரணம் தேவை',
  needsReasonHint: 'கோளாறால் ஒரு நிமிடத்துக்கு மேல் நின்ற மெஷின்கள். ஒன்றைத் தொட்டு, ஏன் நின்றது என்று தேர்ந்தெடுங்கள்.',
  allClear: 'உறுதிசெய்ய எதுவும் இல்லை. எல்லா நிறுத்தங்களுக்கும் காரணம் உள்ளது.',
  earlier: 'கடந்த 8 மணி நேரத்தில் மற்ற நிறுத்தங்கள்',
  noEarlier: 'கடந்த 8 மணி நேரத்தில் வேறு நிறுத்தங்கள் இல்லை.',
  showMore: 'மேலும் காட்டுங்கள்',
  machineSays: 'மெஷின் காட்டுவது',
  confirmed: 'உறுதிசெய்யப்பட்டது',
  change: 'மாற்றுங்கள்',
  whyStopped: '{machine} ஏன் நின்றது?',
  stoppedAt: '{time} மணிக்கு நின்றது, இதுவரை {duration}',
  stoppedBetween: '{start}–{end} வரை நின்றது, {duration}',
  cancel: 'ரத்து செய்யுங்கள்',
  saved: 'சேமிக்கப்பட்டது: {machine}, {reason}',
  saveFailed: 'சேமிக்க முடியவில்லை. நெட் இணைப்பைச் சரிபார்த்து மீண்டும் முயற்சி செய்யுங்கள்.',
  offline: 'சர்வருடன் இணைப்பு கிடைக்கவில்லை. மீண்டும் முயற்சிக்கிறது…',
  updated: '{time} மணிக்குப் புதுப்பிக்கப்பட்டது',
  loading: 'ஏற்றுகிறது…',
  // Full words: "{n} மணி" alone reads as a time of day.
  hours: '{n} மணி நேரம்',
  minutes: '{n} நிமிடம்',
  seconds: '{n} வினாடி',
  'reason.none': 'இயங்குகிறது',
  'reason.doffing': 'டாஃபிங்',
  'reason.countChange': 'கவுண்ட் மாற்றம்',
  'reason.mechanical': 'இயந்திரக் கோளாறு',
  'reason.electrical': 'மின் கோளாறு',
  'reason.materialShortage': 'மெட்டீரியல் இல்லை',
  'reason.qualityStop': 'குவாலிட்டி பிரச்சினை',
  'reason.powerFailure': 'கரண்ட் கட்',
  signInTitle: 'உள்நுழையுங்கள்',
  signInIntro: 'மில்லின் நேரலை நிலவரம், ரிப்போர்ட்டுகள், எச்சரிக்கைகள்.',
  userName: 'பயனர் பெயர்',
  password: 'கடவுச்சொல்',
  signIn: 'உள்நுழையுங்கள்',
  signingIn: 'உள்நுழைகிறது…',
  sessionEnded: 'உங்கள் உள்நுழைவு முடிந்துவிட்டது. மீண்டும் உள்நுழையுங்கள்.',
  demoTitle: 'டெமோவைப் பயன்படுத்திப் பாருங்கள்',
  demoIntro: 'ஏதாவது ஒரு டெமோ கணக்கில் உள்நுழையுங்கள். ஒவ்வொரு கணக்குக்கும் வேறு பணி, அதனால் வேறு செயல்கள் தெரியும்.',
  'role.operator': 'ஆபரேட்டர்',
  'role.maintenance': 'மெயின்டெனன்ஸ்',
  'role.supervisor': 'சூப்பர்வைசர்',
  'role.manager': 'மேனேஜர்',
  signedInAs: 'உள்நுழைந்தவர்: {name}',
  signOut: 'வெளியேறுங்கள்',
  cannotConfirm: 'நிறுத்தக் காரணங்களை உறுதிசெய்ய உங்கள் பணிக்கு அனுமதி இல்லை. ஆனால் அவற்றைப் பார்க்கலாம்.',
  confirmedBy: '{name} உறுதிசெய்தார்',
  wrongCredentials: 'பயனர் பெயர் அல்லது கடவுச்சொல் தவறு. ஐந்து முறை தவறினால், அந்தக் கணக்கு ஐந்து நிமிடம் காத்திருக்கும்.',
  somethingWrong: 'ஏதோ தவறு நடந்தது. மீண்டும் முயற்சி செய்யுங்கள்.',
};

/**
 * Section names in Tamil, by section code. Mills use the English department names, written in Tamil.
 * Wording follows the floor: மெஷின் for machine, one polite command form (-உங்கள்) throughout.
 */
const taSections: Record<string, string> = {
  BR: 'ப்ளோ ரூம்',
  CD: 'கார்டிங்',
  DF: 'டிராயிங்',
  SF: 'ஸ்பீட் ஃபிரேம்',
  // A non-breaking space keeps the letter with the name on narrow tiles.
  RA: 'ரிங் ஸ்பின்னிங்\u00A0A',
  RB: 'ரிங் ஸ்பின்னிங்\u00A0B',
  AC: 'வைண்டிங்',
};

export const DICTIONARIES: Record<Lang, Messages> = { en, ta };

const STORAGE_KEY = 'millpulse.lang';

function storedLang(): Lang {
  try {
    const value = globalThis.localStorage?.getItem(STORAGE_KEY);
    if (value === 'en' || value === 'ta') {
      return value;
    }
  } catch {
    // Storage can be blocked; fall back to the browser language.
  }
  return globalThis.navigator?.language?.toLowerCase().startsWith('ta') ? 'ta' : 'en';
}

/** The operator page's language, remembered on the device. */
@Injectable({ providedIn: 'root' })
export class I18n {
  private readonly current = signal<Lang>(storedLang());
  readonly lang = this.current.asReadonly();
  private readonly messages = computed(() => DICTIONARIES[this.current()]);

  setLang(lang: Lang): void {
    this.current.set(lang);
    try {
      globalThis.localStorage?.setItem(STORAGE_KEY, lang);
    } catch {
      // Not remembered, but still switched for this visit.
    }
  }

  /** The message for a key, with {placeholders} filled in. */
  t(key: MessageKey, params: Record<string, string | number> = {}): string {
    return this.messages()[key].replace(/\{(\w+)\}/g, (match, name: string) =>
      name in params ? String(params[name]) : match,
    );
  }

  role(role: Role): string {
    return this.t(`role.${role}`);
  }

  reason(code: StopCode): string {
    return this.t(`reason.${code}`);
  }

  sectionName(code: string, fallback: string): string {
    return this.current() === 'ta' ? (taSections[code] ?? fallback) : fallback;
  }

  /** "3 min 05 s" or "3 நிமி 05 வி"; hours replace seconds after the first hour. */
  duration(milliseconds: number): string {
    const total = Math.max(0, Math.floor(milliseconds / 1000));
    const h = Math.floor(total / 3600);
    const m = Math.floor((total % 3600) / 60);
    const s = total % 60;
    const pad = (n: number) => String(n).padStart(2, '0');
    if (h > 0) {
      return `${this.t('hours', { n: h })} ${this.t('minutes', { n: pad(m) })}`;
    }
    if (m > 0) {
      return `${this.t('minutes', { n: m })} ${this.t('seconds', { n: pad(s) })}`;
    }
    return this.t('seconds', { n: s });
  }
}

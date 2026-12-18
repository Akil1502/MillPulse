import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { EMPTY, catchError, combineLatest, exhaustMap, fromEvent, interval, map, of, startWith, switchMap, timer } from 'rxjs';
import { DowntimeApi } from '../core/downtime-api';
import { FloorApi } from '../core/floor-api';
import { formatClock } from '../core/format';
import { AuthService } from '../core/auth';
import { I18n, Lang, MessageKey } from '../core/i18n';
import { DowntimeEvent, FloorLayout, SectionDowntime, StopCode } from '../core/models';

const POLL_MS = 10_000;
const TOAST_MS = 4_000;
const SECTION_KEY = 'millpulse.operator.section';
const EARLIER_PAGE = 20;

/** Breakdown causes first: they are what operators confirm most. */
export const REASON_CHOICES: StopCode[] = [
  'mechanical',
  'electrical',
  'materialShortage',
  'qualityStop',
  'powerFailure',
  'doffing',
  'countChange',
];

interface Loaded {
  sectionCode: string;
  downtime: SectionDowntime;
  /** When the response arrived, by the device clock; running stops grow from here. */
  receivedAt: number;
}

interface Toast {
  text: string;
  failed: boolean;
}

function remembered(): string | null {
  try {
    return globalThis.localStorage?.getItem(SECTION_KEY) ?? null;
  } catch {
    return null;
  }
}

/**
 * For operators on the floor, on a phone: the stops in their section that still need a reason, with large buttons
 * to give one. Works in English and Tamil, refreshes every 10 seconds while open, and installs as an app.
 */
@Component({
  selector: 'mp-operator-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './operator-page.html',
  styleUrl: './operator-page.scss',
  host: { '[attr.lang]': 'i18n.lang()' },
})
export class OperatorPage {
  protected readonly i18n = inject(I18n);
  protected readonly auth = inject(AuthService);
  /** Maintenance staff can see the stops but not confirm reasons; the API refuses it too. */
  protected readonly canConfirm = computed(() => this.auth.me()?.permissions.includes('confirmStops') ?? false);
  private readonly api = inject(DowntimeApi);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  /** From the query string, for example a QR code on a machine; otherwise the section chosen last time. */
  readonly section = input<string>();

  private readonly sheet = viewChild<ElementRef<HTMLDialogElement>>('sheet');

  protected readonly reasons = REASON_CHOICES;
  protected readonly layout = toSignal<FloorLayout | null>(
    inject(FloorApi)
      .getLayout()
      .pipe(catchError(() => of(null))),
  );

  protected readonly sectionCode = computed(() => {
    const sections = this.layout()?.sections ?? [];
    const wanted = this.section() ?? remembered();
    return sections.some((s) => s.code === wanted) ? wanted : null;
  });

  protected readonly loaded = signal<Loaded | null>(null);
  protected readonly offline = signal(false);
  protected readonly now = signal(Date.now());
  protected readonly choosing = signal<DowntimeEvent | null>(null);
  protected readonly saving = signal(false);
  protected readonly toast = signal<Toast | null>(null);
  protected readonly earlierLimit = signal(EARLIER_PAGE);

  /** Data for the section on screen; a response for a section the operator has just left is not shown. */
  protected readonly current = computed(() => {
    const loaded = this.loaded();
    return loaded && loaded.sectionCode === this.sectionCode() ? loaded : null;
  });

  /** Longest-waiting first. */
  protected readonly needsReason = computed(() =>
    (this.current()?.downtime.events ?? [])
      .filter((e) => e.needsReason)
      .sort((a, b) => Date.parse(a.startedAt) - Date.parse(b.startedAt)),
  );

  private readonly others = computed(() => (this.current()?.downtime.events ?? []).filter((e) => !e.needsReason));
  protected readonly earlier = computed(() => this.others().slice(0, this.earlierLimit()));
  protected readonly hasMore = computed(() => this.others().length > this.earlierLimit());

  private readonly timeZone = computed(() => this.layout()?.timeZone ?? 'Asia/Kolkata');

  constructor() {
    const visible$ = fromEvent(this.document, 'visibilitychange').pipe(
      startWith(null),
      map(() => this.document.visibilityState !== 'hidden'),
    );

    // Poll the chosen section while the page is visible; come back to it straight away when it is shown again.
    combineLatest([toObservable(this.sectionCode), visible$])
      .pipe(
        switchMap(([code, visible]) =>
          !code || !visible
            ? EMPTY
            : timer(0, POLL_MS).pipe(
                exhaustMap(() =>
                  this.api.list(code).pipe(
                    map((downtime) => ({ sectionCode: code, downtime, receivedAt: Date.now() })),
                    catchError(() => of(null)),
                  ),
                ),
              ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.offline.set(result === null);
        if (result) {
          this.loaded.set(result);
        }
      });

    // Running stops count up every second.
    visible$
      .pipe(
        switchMap((visible) => (visible ? interval(1_000) : EMPTY)),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.now.set(Date.now()));

    this.destroyRef.onDestroy(() => clearTimeout(this.toastTimer));

    const title = inject(Title);
    effect(() => title.setTitle(`${this.i18n.t('title')} · MillPulse`));

    effect(() => {
      const dialog = this.sheet()?.nativeElement;
      if (!dialog) {
        return;
      }
      if (this.choosing() && !dialog.open) {
        dialog.showModal?.();
      } else if (!this.choosing() && dialog.open) {
        dialog.close();
      }
    });
  }

  protected t(key: MessageKey, params?: Record<string, string | number>): string {
    return this.i18n.t(key, params);
  }

  protected setLang(lang: Lang): void {
    this.i18n.setLang(lang);
  }

  protected chooseSection(code: string): void {
    try {
      globalThis.localStorage?.setItem(SECTION_KEY, code);
    } catch {
      // Not remembered on this device, but still shown.
    }
    this.earlierLimit.set(EARLIER_PAGE);
    void this.router.navigate([], { queryParams: { section: code }, replaceUrl: true });
  }

  protected clock(iso: string): string {
    return formatClock(iso, this.timeZone());
  }

  protected clockAt(epochMs: number): string {
    return formatClock(new Date(epochMs), this.timeZone());
  }

  /** How long a stop has lasted, counting up for one that is still going. */
  protected elapsed(stop: DowntimeEvent): number {
    const base = stop.durationSeconds * 1000;
    const loaded = this.current();
    return stop.endedAt || !loaded ? base : base + Math.max(0, this.now() - loaded.receivedAt);
  }

  protected describe(stop: DowntimeEvent): string {
    const duration = this.i18n.duration(this.elapsed(stop));
    return stop.endedAt
      ? this.t('stoppedBetween', { start: this.clock(stop.startedAt), end: this.clock(stop.endedAt), duration })
      : this.t('stoppedAt', { time: this.clock(stop.startedAt), duration });
  }

  protected open(stop: DowntimeEvent): void {
    if (!this.canConfirm()) {
      return;
    }
    this.choosing.set(stop);
  }

  protected closeSheet(): void {
    this.choosing.set(null);
  }

  protected confirm(stop: DowntimeEvent, code: StopCode): void {
    if (this.saving()) {
      return;
    }
    this.saving.set(true);
    this.api
      .confirmReason(stop.id, code)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          this.saving.set(false);
          this.choosing.set(null);
          this.loaded.update((loaded) =>
            loaded
              ? {
                  ...loaded,
                  downtime: {
                    ...loaded.downtime,
                    // Keep the duration as first loaded: running stops count up from that response's time.
                    events: loaded.downtime.events.map((e) =>
                      e.id === updated.id ? { ...updated, durationSeconds: e.durationSeconds } : e,
                    ),
                  },
                }
              : loaded,
          );
          this.showToast(this.t('saved', { machine: updated.machineCode, reason: this.i18n.reason(code) }), false);
        },
        error: () => {
          this.saving.set(false);
          this.showToast(this.t('saveFailed'), true);
        },
      });
  }

  protected showMore(): void {
    this.earlierLimit.update((n) => n + EARLIER_PAGE);
  }

  private toastTimer?: ReturnType<typeof setTimeout>;

  private showToast(text: string, failed: boolean): void {
    clearTimeout(this.toastTimer);
    this.toast.set({ text, failed });
    this.toastTimer = setTimeout(() => this.toast.set(null), TOAST_MS);
  }
}

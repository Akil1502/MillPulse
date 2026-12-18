import { ChangeDetectionStrategy, Component, OnInit, computed, inject } from '@angular/core';
import { AuthService } from '../core/auth';
import { formatClock, formatDuration } from '../core/format';
import { AlertFeed } from './alert-feed';
import { DemoControls } from './demo-controls';
import { FloorStore } from './floor-store';
import { KpiStrip } from './kpi-strip';
import { MachineDrawer } from './machine-drawer';
import { SectionPanel } from './section-panel';

/** The live floor: every machine of the mill, updating in real time. */
@Component({
  selector: 'mp-floor-page',
  imports: [KpiStrip, AlertFeed, SectionPanel, MachineDrawer, DemoControls],
  providers: [FloorStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './floor-page.html',
  styleUrl: './floor-page.scss',
})
export class FloorPage implements OnInit {
  protected readonly store = inject(FloorStore);
  protected readonly auth = inject(AuthService);

  protected readonly timeZone = computed(() => this.store.layout()?.timeZone ?? 'Asia/Kolkata');

  protected readonly clock = computed(() => formatClock(new Date(this.store.now()), this.timeZone()));

  protected readonly shift = computed(() => {
    const totals = this.store.totals();
    if (!totals) {
      return null;
    }
    const zone = this.timeZone();
    return {
      name: totals.shiftName,
      range: `${formatClock(totals.shiftStart, zone)}–${formatClock(totals.shiftEnd, zone)}`,
      left: formatDuration(Date.parse(totals.shiftEnd) - this.store.now()),
    };
  });

  protected readonly statusLabel = computed(() => {
    switch (this.store.connection()) {
      case 'live':
        return 'Live';
      case 'connecting':
        return 'Connecting…';
      case 'reconnecting':
        return 'Reconnecting…';
      default:
        return 'Offline, retrying';
    }
  });

  ngOnInit(): void {
    void this.store.start();
  }
}

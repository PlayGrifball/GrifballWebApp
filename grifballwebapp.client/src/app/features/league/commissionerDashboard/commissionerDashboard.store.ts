import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import type { CommissionerDashboardDto } from '@api/models';
import { CommissionerDashboardService } from '@api/services/commissioner-dashboard.service';
import { RescheduleService } from '@api/services/reschedule.service';
import { AppLog } from '@core/telemetry/appLog';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';

/** The commissioner dashboard's data (its season, what waits for staff), and making a request's Discord thread. One per page (the component provides it). */
@Injectable()
export class CommissionerDashboardStore {
  private readonly log = inject(AppLog);
  private readonly dashboard = inject(CommissionerDashboardService);
  private readonly reschedules = inject(RescheduleService);

  private readonly _dashboardData = signal<CommissionerDashboardDto | null>(null);
  readonly dashboardData = this._dashboardData.asReadonly();
  private readonly _loading = signal(true);
  readonly loading = this._loading.asReadonly();
  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();

  /** The season asked for; undefined for the server's default. */
  private seasonID: number | undefined;
  /** The load on its way: a newer one (another season picked) replaces it, so an older answer never lands last. */
  private request?: Subscription;
  private readonly shownSeasonID = computed(() => this._dashboardData()?.season?.seasonID);

  constructor() {
    // Whatever changes a list or the season's checklist: the dashboard again, in place
    liveReload(() => {
      const season = this.shownSeasonID();
      return [LiveTopics.staffReschedules, LiveTopics.staffTrades, LiveTopics.seasons, LiveTopics.staffStatFlags,
        ...(season ? [LiveTopics.season(season), LiveTopics.draft(season), LiveTopics.signups(season)] : [])];
    }, () => this.load());
    inject(DestroyRef).onDestroy(() => this.request?.unsubscribe());
  }

  /** Shows another season (undefined: the default one). The one shown makes way for it at once, so its name is never over the other's data. */
  show(seasonID: number | undefined): void {
    this.seasonID = seasonID;
    if (seasonID !== this.shownSeasonID())
      this._dashboardData.set(null);
    this.load();
  }

  /** Loads the dashboard (again): loading only while nothing is shown, so a reload keeps it shown. */
  load(): void {
    if (!this._dashboardData())
      this._loading.set(true);
    this._error.set(null);
    this.request?.unsubscribe();
    this.request = this.dashboard.getDashboardData({ seasonID: this.seasonID }).subscribe({
      next: data => {
        this._dashboardData.set(data);
        this._loading.set(false);
      },
      error: err => {
        this._error.set('Failed to load dashboard data');
        this.log.error('Failed to load the commissioner dashboard', err);
        this._loading.set(false);
      },
    });
  }

  /** Makes a reschedule request's Discord thread, then loads the dashboard again to show it (or where it stands). */
  createDiscordThread(rescheduleID: number): void {
    this.reschedules.createDiscordThread({ rescheduleID }).subscribe({
      next: () => this.load(),
      error: error => {
        this.load();
        this.log.error('Failed to create the Discord thread', error);
      },
    });
  }
}

import { inject, Injectable, signal } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { ProfileStatsDto } from '@api/models';
import { ProfileService } from '@api/services/profile.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { whileCurrent } from '@shared/whileCurrent';
import { AppLog } from '@core/telemetry/appLog';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';

/**
 * A player's profile: their gamertag and their stats. The gamertag isn't typed: it is proven (Xbox verification
 * on your own profile). One per profile page (the component provides it).
 */
@Injectable()
export class ProfileStore {
  private readonly log = inject(AppLog);
  private readonly profile = inject(ProfileService);
  private readonly snackbar = inject(MatSnackBar);

  /** The player shown, set by {@link show}. */
  private readonly userID = signal(0);
  /** The player's gamertag. */
  readonly gamertag = signal<string | null>(null);
  private readonly _profileStats = signal<ProfileStatsDto | null>(null);
  readonly profileStats = this._profileStats.asReadonly();
  private readonly _statsLoading = signal(false);
  readonly statsLoading = this._statsLoading.asReadonly();

  constructor() {
    // Their name or accounts, a team, a title, a game or a stats sheet of theirs: the profile again, in place
    liveReload(() => this.userID() ? [LiveTopics.player(this.userID())] : [], () => {
      this.loadGamertag();
      this.loadStats();
    });
  }

  /** Shows a player's profile. Nothing of the previous one stays: its name or stats. */
  show(userID: number): void {
    this.userID.set(userID);
    this.gamertag.set(null);
    this._profileStats.set(null);
    this.loadGamertag();
    this.loadStats();
  }

  private loadGamertag(): void {
    const userID = this.userID();
    this.profile.getGamertag({ userID })
      .pipe(nullWhenNotFound(), whileCurrent(userID, this.userID))
      .subscribe({
        next: r => this.gamertag.set(r?.gamertag ?? null),
        error: e => {
          this.log.error('Failed to load the gamertag', e);
          this.snackbar.open("Failed get gamertag", "Close");
        }
      });
  }

  /** Loads the player's stats (again): loading only while none are shown, so a reload keeps them shown. */
  loadStats(): void {
    const userID = this.userID();
    if (!this._profileStats())
      this._statsLoading.set(true);
    this.profile.getProfileStats({ userID })
      .pipe(whileCurrent(userID, this.userID))
      .subscribe({
        next: s => {
          this._profileStats.set(s);
          if (s && !this.gamertag() && s.gamertag) {
            this.gamertag.set(s.gamertag);
          }
          this._statsLoading.set(false);
        },
        error: () => {
          this._statsLoading.set(false);
        }
      });
  }

}

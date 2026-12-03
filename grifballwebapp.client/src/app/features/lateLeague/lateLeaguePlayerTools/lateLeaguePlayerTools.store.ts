import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, PLATFORM_ID, signal } from '@angular/core';
import type { MmrAdjustmentDto, PlayerStrikeDto, QuickSearchPlayerDto, StrikeBanKind } from '@api/models';
import { LateLeagueStaffService } from '@api/services/late-league-staff.service';
import { errorText } from '@shared/errorText';
import { Observable } from 'rxjs';
import { playerSearch } from '../playerSearch';

/** The longest a ban for a time lasts, in hours (the API's PlayerStrike.MaxBan: a year). */
export const MAX_BAN_HOURS = 24 * 365;
/** The longest a ban for a time lasts, in days (the same year). */
export const MAX_BAN_DAYS = 365;
/** The most MMR one adjustment moves, up or down (the API's User.MaxMmrAdjustment). */
export const MAX_ADJUSTMENT = 500;
/** The longest a reason is (the API's limit). */
export const MAX_REASON = 500;

/**
 * One Late League player under the staff's hands: their strikes (giving one, with a ban from the queue or without, and lifting a
 * ban early) and their MMR adjustments (moving it, with a reason, and the history). The API holds the rules; this says what came of each change.
 * One per panel (the component provides it).
 */
@Injectable()
export class LateLeaguePlayerToolsStore {
  private readonly api = inject(LateLeagueStaffService);
  private readonly finder = playerSearch();

  private readonly _player = signal<QuickSearchPlayerDto | null>(null);
  /** The player being looked at. */
  readonly player = this._player.asReadonly();
  private readonly _strikes = signal<PlayerStrikeDto[] | null>(null);
  readonly strikes = this._strikes.asReadonly();
  private readonly _adjustments = signal<MmrAdjustmentDto[] | null>(null);
  readonly adjustments = this._adjustments.asReadonly();
  private readonly _failed = signal(false);
  /** The player's history could not be loaded. */
  readonly failed = this._failed.asReadonly();
  private readonly _busy = signal(false);
  /** A change is under way. */
  readonly busy = this._busy.asReadonly();
  private readonly _message = signal<string | null>(null);
  /** What came of the last change. */
  readonly message = this._message.asReadonly();
  /** The players the last search found, to pick from. */
  readonly candidates = this.finder.candidates;

  private readonly browser = isPlatformBrowser(inject(PLATFORM_ID));

  /** Looks for players by name, for the staff to pick one. */
  find(term: string): void {
    this.finder.find(term);
  }

  /** The player to look at: their history is loaded. */
  pick(player: QuickSearchPlayerDto): void {
    this.finder.clear();
    this._player.set(player);
    this._message.set(null);
    this._strikes.set(null);
    this._adjustments.set(null);
    this.load();
  }

  /** Back to finding another player. */
  unpick(): void {
    this._player.set(null);
    this._strikes.set(null);
    this._adjustments.set(null);
    this._message.set(null);
  }

  load(): void {
    const player = this.player();
    if (!player || !this.browser)
      return;
    this.api.getStaffLateLeaguePlayerStrikes({ userID: player.userID }).subscribe({
      next: strikes => this.loaded(player, () => {
        this._strikes.set(strikes);
        this._failed.set(false);
      }),
      error: () => this.loaded(player, () => this._failed.set(this.strikes() === null)),
    });
    this.api.getStaffLateLeaguePlayerMmrAdjustments({ userID: player.userID }).subscribe({
      next: adjustments => this.loaded(player, () => this._adjustments.set(adjustments)),
      error: () => this.loaded(player, () => this._failed.set(this.adjustments() === null)),
    });
  }

  /** The player a strike with a ban of <banHours> hours (for a ban of a time) or without; <saved> once it is. */
  give(reason: string, ban: StrikeBanKind, banHours: number | null, saved?: () => void): void {
    const player = this.player();
    if (!player)
      return;
    this.change(this.api.giveStaffLateLeaguePlayerStrike({ userID: player.userID, body: { reason, ban, banHours } }), () => {
      if (ban === 'None')
        return `${player.name} has a strike, with no ban.`;
      return ban === 'UntilLifted' ? `${player.name} has a strike and is banned from the queue until it is lifted.` : `${player.name} has a strike and is banned from the queue.`;
    }, saved);
  }

  /** The strike's ban lifted. */
  lift(strike: PlayerStrikeDto): void {
    const player = this.player();
    this.change(this.api.liftStaffLateLeagueStrikeBan({ strikeID: strike.strikeID }), () => `${player?.name ?? 'The player'}'s ban is lifted.`);
  }

  /** The player's MMR moved by <change> for <reason>; <saved> once it is. */
  adjust(change: number, reason: string, saved?: () => void): void {
    const player = this.player();
    if (!player)
      return;
    this.change(this.api.adjustStaffLateLeaguePlayerMmr({ userID: player.userID, body: { change, reason } }),
      result => `${player.name}'s MMR went from ${result.mmrBefore} to ${result.mmrAfter}. Their wins, losses and streaks are unchanged.`, saved);
  }

  private change<T>(request: Observable<T>, say: (result: T) => string, saved?: () => void): void {
    this._busy.set(true);
    this._message.set(null);
    request.subscribe({
      next: result => {
        this._message.set(say(result));
        this._busy.set(false);
        saved?.();
        this.load();
      },
      error: (err: HttpErrorResponse) => {
        this._message.set(errorText(err, 'Something went wrong, try again'));
        this._busy.set(false);
      },
    });
  }

  /** An answer for the player still being looked at: one for a player picked before it is dropped. */
  private loaded(player: QuickSearchPlayerDto, apply: () => void): void {
    if (this.player() === player)
      apply();
  }
}

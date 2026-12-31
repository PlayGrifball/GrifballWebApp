import type { HttpErrorResponse } from '@angular/common/http';
import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { BidDraftDto, BidTeamDto, DraftCareer, DraftLiveDto, LastBidDraftDto, PlayerValueDto, TeamMoneyDto } from '@api/models';
import { BidDraftService } from '@api/services/bid-draft.service';
import { TeamsService } from '@api/services/teams.service';
import { liveData } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { catchError, EMPTY, type Observable, Subject, switchMap } from 'rxjs';

/**
 * A season's bid draft: the captains' money, the players still up and their highest bids, loaded from the server and replaced
 * whenever a change to the draft is pushed. Nothing for a season drafted in turns. The draft page provides it.
 */
@Injectable()
export class BidDraftStore {
  private readonly api = inject(BidDraftService);
  private readonly teamsApi = inject(TeamsService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly log = inject(AppLog);
  private readonly destroyRef = inject(DestroyRef);

  /** The season shown (0: not known yet). */
  private readonly seasonID = signal(0);
  private readonly _board = signal<BidDraftDto | null>(null);
  /** The bid draft; null for a season drafted in turns, or while it loads. */
  readonly board = this._board.asReadonly();
  /** How far the server's clock is ahead of this one (ms), as of the last answer: the bids end by the server's. */
  private readonly _clockAhead = signal(0);
  readonly clockAhead = this._clockAhead.asReadonly();
  /** The players' careers, by player: loaded once with the board, not with each change pushed. */
  private readonly _careers = signal(new Map<number, DraftCareer | null>());
  readonly careers = this._careers.asReadonly();
  /** The season whose careers were asked for. */
  private careersOf = 0;
  /** Each captain's money, by their team. */
  readonly teams = computed(() => new Map<number, BidTeamDto>((this._board()?.teams ?? []).map(t => [t.teamID, t])));
  /** The players are up for bids. */
  readonly bidding = computed(() => this._board()?.stage === 'Bidding');

  private readonly reloads = new Subject<void>();
  /** Boards pushed by live changes: a load that saw one come in is older than what is shown. */
  private pushed = 0;

  constructor() {
    this.reloads.pipe(
      switchMap(() => {
        const pushed = this.pushed;
        return this.api.getBidDraft({ seasonID: this.seasonID() }).pipe(
          catchError(error => {
            this.log.error('Failed to load the bid draft', error);
            return EMPTY;
          }),
          switchMap(board => pushed === this.pushed ? [board] : []),
        );
      }),
      takeUntilDestroyed(),
    ).subscribe(board => this.show(board));
    liveData<DraftLiveDto>(() => this.seasonID() > 0 ? [LiveTopics.draft(this.seasonID())] : [], draft => {
      if (draft.seasonID === this.seasonID()) {
        this.pushed++;
        this.show(draft.bids);
      }
      return true;
    }, () => this.reloads.next());
  }

  /** Shows another season's bid draft (0: none yet). */
  open(seasonID: number): void {
    this.seasonID.set(seasonID);
    this._board.set(null);
    this._careers.set(new Map());
    this._last.set(undefined);
    this.careersOf = 0;
    if (seasonID > 0)
      this.reloads.next();
  }

  /** The players' careers, once for the season, when its board first comes: they don't change with each bid. */
  private loadCareers(board: BidDraftDto | null | undefined): void {
    const seasonID = this.seasonID();
    if (!board || this.careersOf === seasonID)
      return;
    this.careersOf = seasonID;
    this.teamsApi.getDraftPoolDetails({ seasonID }).pipe(catchError(() => EMPTY), takeUntilDestroyed(this.destroyRef))
      .subscribe(pool => {
        if (this.seasonID() === seasonID)
          this._careers.set(new Map(pool.map(p => [p.userID, p.career])));
      });
  }

  /** A season drafted in turns has no board (the API's 204, or no bids with the draft). */
  private show(board: BidDraftDto | null | undefined): void {
    this.loadCareers(board);
    if (board)
      this._clockAhead.set(new Date(board.now).getTime() - Date.now());
    this._board.set(board ?? null);
  }

  /** Bids on a player for a captain (their own team, or by staff). */
  bid(personID: number, amount: number, captainID: number): void {
    this.send('Bid not made', this.api.placeBid({ seasonID: this.seasonID(), body: { personID, amount, captainID } }));
  }

  /** Picks a player left over, after the bidding, for the captain on deck: refused once the turn has passed, staff's pick too. */
  pick(personID: number, captainID: number): void {
    const seasonID = this.seasonID();
    this.send('Player not picked', this.teamsApi.addPlayerToTeam({ seasonID, body: { seasonID, personID, captainID, onDeckOnly: true } }));
  }

  /** Staff take the highest bid on a player away. */
  removeBid(personID: number): void {
    this.send('Bid not taken away', this.api.removeBid({ seasonID: this.seasonID(), body: { personID } }));
  }

  /** Staff set teams' money (null: the season's amount); `saved` once it is. */
  setMoney(money: TeamMoneyDto[], saved: () => void): void {
    this.send('Money not saved', this.api.setTeamMoney({ seasonID: this.seasonID(), body: money }), saved);
  }

  /** Staff set what players are worth; `saved` once they are. */
  setValues(values: PlayerValueDto[], saved: () => void): void {
    this.send('Values not saved', this.api.setPlayerValues({ seasonID: this.seasonID(), body: values }), saved);
  }

  /** What the league's last bid draft paid for the players with no value, and what its captains had; null: there was none, undefined: not read yet. */
  private readonly _last = signal<LastBidDraftDto | null | undefined>(undefined);
  readonly last = this._last.asReadonly();

  /** Reads it, for staff; `done` with it once it is in. */
  loadLast(done?: (last: LastBidDraftDto | null) => void): void {
    const seasonID = this.seasonID();
    this.api.getLastBidDraft({ seasonID }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: answer => {
        const last = answer ?? null;
        if (this.seasonID() !== seasonID)
          return;
        this._last.set(last);
        done?.(last);
      },
      error: (e: HttpErrorResponse) => this.snackBar.open(`Last bid draft not loaded: ${errorText(e, 'the server refused it')}`, 'Close'),
    });
  }

  /** Staff end the bidding, or open it again. */
  endBidding(ended: boolean): void {
    const seasonID = this.seasonID();
    this.send(ended ? 'Bidding not ended' : 'Bidding not opened', ended ? this.api.endBidding({ seasonID }) : this.api.reopenBidding({ seasonID }));
  }

  /** Sends a change. What it did comes back with the draft's live change; a refusal says why, and loads the board again. */
  private send(failed: string, request: Observable<void>, done?: () => void): void {
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => done?.(),
      error: (e: HttpErrorResponse) => {
        this.snackBar.open(`${failed}: ${errorText(e, 'the server refused it')}`, 'Close');
        this.reloads.next();
      },
    });
  }
}

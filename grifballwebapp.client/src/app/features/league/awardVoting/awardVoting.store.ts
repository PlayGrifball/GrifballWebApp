import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { AwardCandidateDto, MyAwardBallotDto } from '@api/models';
import { SeasonAwardVotingService } from '@api/services/season-award-voting.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { tap } from 'rxjs';

/**
 * A season's award voting as the signed-in player sees it (#885): which awards are open, who they may choose, and their own
 * choices (theirs alone, never anyone else's, and no count). Casting a vote says how it went. One per page (the component provides it).
 */
@Injectable()
export class AwardVotingStore {
  private readonly api = inject(SeasonAwardVotingService);
  private readonly snackbar = inject(MatSnackBar);

  /** The season: the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly load = resourceView(rxResource({
    params: () => this.seasonID.value(),
    // Signed out: no ballot to show, and the page says so
    stream: ({ params: seasonID }) => this.api.getMyAwardVoting({ seasonID }).pipe(
      tap({ error: (err: HttpErrorResponse) => this.signedOut.set(err.status === 401) })),
  }), null);
  /** The voting as this player sees it; null until it loads, or when it could not be. */
  readonly voting = this.load.value;
  readonly firstLoad = this.load.firstLoad;
  readonly failed = this.load.failed;
  /** The player is not signed in: they can't vote. */
  readonly signedOut = signal(false);

  private readonly _saving = signal<string | null>(null);
  /** The award whose vote is being saved. */
  readonly saving = this._saving.asReadonly();

  constructor() {
    // The season changes when voting opens or closes: read again, in place
    liveReload(() => this.seasonID.value() ? [LiveTopics.season(this.seasonID.value()!)] : [], () => this.load.reload());
  }

  /** Votes on <award> for the player or team <option>, or changes the vote; <done> is told whether it was saved. */
  cast(award: MyAwardBallotDto, option: AwardCandidateDto, done?: (saved: boolean) => void): void {
    const seasonID = this.seasonID.value();
    if (!seasonID)
      return;
    this._saving.set(award.name);
    const body = award.candidates === 'Player' ? { award: award.name, userID: option.userID, teamID: null } : { award: award.name, userID: null, teamID: option.teamID };
    this.api.castAwardVote({ seasonID, body }).subscribe({
      next: () => {
        this._saving.set(null);
        this.snackbar.open(`Your vote for ${award.name} is in`);
        this.load.reload();
        done?.(true);
      },
      error: (err: HttpErrorResponse) => {
        this._saving.set(null);
        this.snackbar.open(errorText(err, 'Something went wrong, try again'));
        done?.(false);
      },
    });
  }
}

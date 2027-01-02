import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute, signal } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { RouterLink } from '@angular/router';
import type { AwardCandidateDto, MyAwardBallotDto } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { AwardVotingStore } from './awardVoting.store';

/** Whether two options are the same player or team. */
function sameOption(a: AwardCandidateDto, b: AwardCandidateDto): boolean {
  return a.userID === b.userID && a.teamID === b.teamID;
}

/** Whether an option is the player's choice on the award: the player or the team they chose. */
export function isChosen(award: MyAwardBallotDto, option: AwardCandidateDto): boolean {
  return award.candidates === 'Player' ? award.myUserID != null && award.myUserID === option.userID : award.myTeamID != null && award.myTeamID === option.teamID;
}

/**
 * The season's players voting on its awards (#885): each open award with the players or teams they may choose, one vote an award, changeable
 * until voting closes. Only the player's own choices are shown, never anyone else's, and no count. A signed-out visitor, or one who is
 * not on a roster, is told why they can't vote.
 */
@Component({
  selector: 'app-award-voting',
  templateUrl: './awardVoting.component.html',
  styleUrl: './awardVoting.component.scss',
  imports: [DatePipe, MatFormFieldModule, MatInputModule, MatRadioModule, RouterLink, SkeletonComponent],
  providers: [AwardVotingStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AwardVotingComponent {
  private readonly store = inject(AwardVotingStore);

  /** The :seasonID of the route. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });
  readonly voting = this.store.voting;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly signedOut = this.store.signedOut;
  readonly saving = this.store.saving;

  /** What is typed to find a player in the lists. */
  readonly filter = signal('');
  readonly isOpen = computed(() => this.voting()?.stage === 'Open');

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }

  isChosen = isChosen;

  /** What the player has picked but not saved yet, by award: a pick is only a pick until Save, so moving through the options with the keys casts nothing. */
  private readonly picks = signal<Record<string, AwardCandidateDto>>({});

  /** Whether <option> is the one shown as chosen: the pick, else the saved vote. */
  shownChoice(award: MyAwardBallotDto, option: AwardCandidateDto): boolean {
    const pick = this.picks()[award.name];
    return pick ? sameOption(pick, option) : isChosen(award, option);
  }

  pick(award: MyAwardBallotDto, option: AwardCandidateDto): void {
    this.picks.update(picks => ({ ...picks, [award.name]: option }));
  }

  /** Something is picked that is not the saved vote already. */
  canSave(award: MyAwardBallotDto): boolean {
    const pick = this.picks()[award.name];
    return !!pick && !isChosen(award, pick);
  }

  /** Casts the pick; refused, the page shows the saved vote again. */
  save(award: MyAwardBallotDto): void {
    const pick = this.picks()[award.name];
    if (!pick)
      return;
    this.store.cast(award, pick, saved => {
      if (!saved)
        this.picks.update(picks => Object.fromEntries(Object.entries(picks).filter(([name]) => name !== award.name)));
    });
  }

  /** The options of an award that match what is typed. */
  optionsOf(award: MyAwardBallotDto): AwardCandidateDto[] {
    const text = this.filter().trim().toLowerCase();
    return text ? award.options.filter(o => o.name.toLowerCase().includes(text)) : award.options;
  }

  setFilter(event: Event): void {
    this.filter.set((event.target as HTMLInputElement).value);
  }
}

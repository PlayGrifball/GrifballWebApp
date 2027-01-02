import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type { AwardCandidates, QuickSearchPlayerDto, SeasonAwardWinnerDto, StaffSeasonAwardDto, SuggestedSeasonAwardDto } from '@api/models';
import { fromRequiredApiDate } from '@shared/apiDates';
import { SearchBoxComponent } from '@shared/searchBox/searchBox.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonAwardsEditStore } from './seasonAwardsEdit.store';

/** A winner on the form: a player, a team, or a player of a team, with the name to show and an optional value. */
export interface WinnerRow {
  userID: number | null;
  teamID: number | null;
  label: string;
  value: string;
}

/** The most characters an award's name, and a winner's value, can have (the API's columns). */
export const NAME_MAX = 100;
export const VALUE_MAX = 50;

/** A winner as the form edits it, from the one the page shows. */
export function rowOf(winner: SeasonAwardWinnerDto): WinnerRow {
  return {
    userID: winner.userID,
    teamID: winner.teamID,
    label: winner.userID != null && winner.teamName ? `${winner.name} (${winner.teamName})` : winner.name,
    value: winner.value ?? '',
  };
}

/**
 * The staff's awards editor for a season (#885): give, change, remove and put in order the awards staff give, publish them to the
 * season's page and the winners' profiles, and start one from what the season's leaders could be given. The archive's awards
 * are listed but only its import changes them. Prepared awards are drafts only staff see.
 */
@Component({
  selector: 'app-season-awards-edit',
  templateUrl: './seasonAwardsEdit.component.html',
  styleUrl: './seasonAwardsEdit.component.scss',
  imports: [DatePipe, ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatRadioModule, MatSelectModule, RouterLink, SearchBoxComponent, SkeletonComponent],
  providers: [SeasonAwardsEditStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SeasonAwardsEditComponent {
  private readonly store = inject(SeasonAwardsEditStore);

  readonly seasonID = input.required<number>();

  readonly awards = this.store.awards;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly suggestions = this.store.suggestions;
  readonly teams = this.store.teams;
  readonly busy = this.store.busy;
  /** The players' voting as staff set it up (never a count). */
  readonly voting = this.store.votingState;
  /** The award to put to the vote, and who can win it. */
  readonly voteName = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(NAME_MAX)] });
  readonly voteKind = signal<AwardCandidates>('Player');
  /** When voting closes, as a datetime-local input has it (the staff member's own time). */
  readonly closes = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  readonly candidates = this.store.candidates;

  readonly nameMax = NAME_MAX;
  readonly valueMax = VALUE_MAX;

  /** The awards staff gave, which they change; the archive's are shown apart. */
  readonly given = computed(() => this.awards().filter(a => a.givenByStaff));
  readonly archived = computed(() => this.awards().filter(a => !a.givenByStaff));
  /** How many of staff's awards are still drafts. */
  readonly drafts = computed(() => this.given().filter(a => !a.isPublished).length);
  /** Awards can be published and voted on: the season is over (the API holds the rule; true until the voting has loaded). */
  readonly seasonOver = computed(() => this.voting()?.isSeasonOver !== false);
  /** The names with both an announced award and a new result waiting to replace it (a reopened vote). */
  readonly replacing = computed(() => {
    const published = new Set(this.given().filter(a => a.isPublished).map(a => a.name.toLowerCase()));
    return new Set(this.given().filter(a => !a.isPublished && published.has(a.name.toLowerCase())).map(a => a.name.toLowerCase()));
  });

  /** The award being edited by its name (null: a new one), and whether the form is open. */
  readonly editing = signal<string | null>(null);
  readonly formOpen = signal(false);
  readonly name = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(NAME_MAX)] });
  readonly winners = signal<WinnerRow[]>([]);
  /** What is typed to find a player to add. */
  readonly query = signal('');

  constructor() {
    this.store.seasonID.use(this.seasonID);
    effect(() => this.store.find(this.query()));
    // Open voting shows the closing time it has, for staff to move
    effect(() => {
      const closes = this.voting()?.stage === 'Open' ? this.voting()?.closesAt : null;
      if (closes && this.closes.pristine)
        this.closes.setValue(fromRequiredApiDate(closes).toFormat("yyyy-LL-dd'T'HH:mm"), { emitEvent: false });
    });
  }

  /** The form can be saved: a name and a winner. */
  readonly canSave = computed(() => this.winners().length > 0 && !this.busy());

  setVoteKind(kind: AwardCandidates): void {
    this.voteKind.set(kind);
  }

  /** Puts the award typed to the vote. */
  setUpVote(event: Event): void {
    event.preventDefault();
    if (this.voteName.invalid)
      return;
    this.store.setUpVote(this.voteName.value.trim(), this.voteKind(), () => this.voteName.reset(''));
  }

  removeVote(name: string): void {
    this.store.removeVote(name);
  }

  /** Opens voting until the time given, or changes when open voting closes. */
  openVoting(): void {
    if (this.closes.valid)
      this.store.openVoting(new Date(this.closes.value).toISOString());
  }

  changeVotingClose(): void {
    if (this.closes.valid)
      this.store.changeVotingClose(new Date(this.closes.value).toISOString());
  }

  /** Closes the vote and counts it now, so it asks first. */
  closeVoting(): void {
    if (window.confirm('Close voting now? The votes are counted now and the winners become drafts. You can reopen the vote later.'))
      this.store.closeVoting();
  }

  /** Opens the closed vote again until the time given; announced winners are warned of first. */
  reopenVoting(): void {
    if (!this.closes.valid)
      return;
    const announced = this.voting()?.announcedWinners ?? [];
    if (announced.length && !window.confirm(`The winners of ${announced.join(', ')} are announced already. They stay shown until you publish the new result, which then replaces them. Reopen the vote?`))
      return;
    this.store.reopenVoting(new Date(this.closes.value).toISOString(), announced.length > 0);
  }

  /** Counts voting whose time has passed and nobody has counted (the job is paused or failing). */
  countVoting(): void {
    this.store.closeVoting();
  }

  newAward(): void {
    this.open(null, '', []);
  }

  edit(award: StaffSeasonAwardDto): void {
    this.open(award.name, award.name, award.winners.map(rowOf));
  }

  /** Starts a new award from a suggestion: its name and leaders, for staff to change or drop. */
  use(suggestion: SuggestedSeasonAwardDto): void {
    this.open(null, suggestion.name, suggestion.winners.map(rowOf));
  }

  private open(editing: string | null, name: string, winners: WinnerRow[]): void {
    this.editing.set(editing);
    this.name.setValue(name);
    this.winners.set(winners);
    this.query.set('');
    this.formOpen.set(true);
  }

  cancel(): void {
    this.formOpen.set(false);
    this.query.set('');
  }

  addPlayer(player: QuickSearchPlayerDto): void {
    if (!this.winners().some(w => w.userID === player.userID && w.teamID == null))
      this.winners.update(rows => [...rows, { userID: player.userID, teamID: null, label: player.name, value: '' }]);
    this.query.set('');
    this.store.clearCandidates();
  }

  addTeam(teamID: number): void {
    const team = this.teams().find(t => t.teamID === teamID);
    if (team && !this.winners().some(w => w.userID == null && w.teamID === teamID))
      this.winners.update(rows => [...rows, { userID: null, teamID, label: team.teamName, value: '' }]);
  }

  setValue(index: number, value: string): void {
    this.winners.update(rows => rows.map((r, i) => i === index ? { ...r, value } : r));
  }

  removeWinner(index: number): void {
    this.winners.update(rows => rows.filter((_, i) => i !== index));
  }

  moveWinner(index: number, by: -1 | 1): void {
    this.winners.update(rows => swap(rows, index, index + by));
  }

  save(event: Event): void {
    event.preventDefault();
    if (this.name.invalid || !this.canSave())
      return;
    const request = {
      name: this.name.value.trim(),
      winners: this.winners().map(w => ({ userID: w.userID, teamID: w.teamID, value: w.value.trim() || null })),
    };
    const current = this.editing();
    const done = () => this.cancel();
    if (current === null)
      this.store.give(request, done);
    else
      this.store.change(current, request, done);
  }

  remove(award: StaffSeasonAwardDto): void {
    this.store.remove(award.name);
  }

  /** Moves one of staff's awards up or down the list. */
  move(award: StaffSeasonAwardDto, by: -1 | 1): void {
    // A name once: an announced award and its new result move together
    const names = [...new Set(this.given().map(a => a.name))];
    this.store.arrange(swap(names, names.indexOf(award.name), names.indexOf(award.name) + by));
  }

  publish(award?: StaffSeasonAwardDto): void {
    this.store.publish(award ? [award.name] : []);
  }

  withdraw(award: StaffSeasonAwardDto): void {
    this.store.withdraw([award.name]);
  }
}

/** The list with the items at two places swapped; the same list when either is outside it. */
export function swap<T>(list: readonly T[], a: number, b: number): T[] {
  const copy = [...list];
  if (a >= 0 && b >= 0 && a < copy.length && b < copy.length)
    [copy[a], copy[b]] = [copy[b], copy[a]];
  return copy;
}

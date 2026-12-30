import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import type { RosterLeave, TeamPagePlayerDto } from '@api/models';
import { DateTime } from 'luxon';
import { ChangeRosterDialogStore } from './changeRosterDialog.store';

export interface ChangeRosterDialogData {
  teamID: number,
  seasonID: number,
  teamName: string,
  /** When the season started, as the API sends it. */
  seasonStart: string,
  /** The draft board still works (players are waiting to be picked): changing the roster here closes it for good. */
  draftOpen: boolean,
  players: TeamPagePlayerDto[],
}

export type RosterAction = 'add' | 'remove' | 'captain';

const REASONS: { reason: RosterLeave, label: string }[] = [
  { reason: 'QuitSeasonEarly', label: 'Quit the season early' },
  { reason: 'Banned', label: 'Banned' },
  { reason: 'RemovedByStaff', label: 'Removed for another reason' },
];

/** A time as a datetime-local input takes it, to the minute. */
function localInput(time: DateTime): string {
  return time.toFormat("yyyy-MM-dd'T'HH:mm");
}

/** Staff change a team's roster: a player added (now, or since an earlier time of the season), one taken off with a reason (and when, if
 * earlier), or another captain. Closes with true once saved. */
@Component({
  selector: 'app-change-roster-dialog',
  imports: [MatButtonModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatRadioModule, MatSelectModule],
  templateUrl: './changeRosterDialog.component.html',
  styleUrl: './changeRosterDialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ChangeRosterDialogStore],
})
export class ChangeRosterDialogComponent {
  private readonly store = inject(ChangeRosterDialogStore);
  private readonly dialogRef = inject<MatDialogRef<ChangeRosterDialogComponent, boolean>>(MatDialogRef);
  readonly data = inject<ChangeRosterDialogData>(MAT_DIALOG_DATA);

  readonly reasons = REASONS;
  readonly action = signal<RosterAction>('add');
  readonly userID = signal<number | null>(null);
  readonly reason = signal<RosterLeave | null>(null);
  readonly query = signal('');
  /** When the player joined, or left: the datetime-local input's value (local time), '' for now. */
  readonly at = signal('');
  /** The times that input offers, to now: from a day before the season's start, as early as a game of it can be. */
  readonly earliest = localInput(DateTime.fromISO(this.data.seasonStart).toLocal().minus({ days: 1 }));
  readonly latest = localInput(DateTime.now());

  readonly saving = this.store.saving;
  readonly error = this.store.error;
  readonly searching = this.store.searching;
  /** Everyone but the captain: who can be taken off, or made captain. */
  readonly others = this.data.players.filter(p => !p.isCaptain);
  /** Whether the player picked didn't sign up for the season: staff may add them, so it is a note, not a stop. */
  readonly notSignedUp = computed(() => this.action() === 'add' && this.userID() !== null && this.store.signupsKnown()
    && !this.store.withoutATeam().some(p => p.userID === this.userID()));
  /** The signed up players on no team, never one on this team: offered first. */
  readonly signedUp = computed(() => {
    const onTeam = new Set(this.data.players.map(p => p.userID));
    return this.store.withoutATeam().filter(p => !onTeam.has(p.userID));
  });
  /** The players the search found, never one on this team. */
  readonly found = computed(() => {
    const onTeam = new Set(this.data.players.map(p => p.userID));
    return this.store.matches().filter(p => !onTeam.has(p.userID));
  });
  readonly ready = computed(() => this.userID() !== null && (this.action() !== 'remove' || this.reason() !== null));

  constructor() {
    this.store.seasonID.use(signal(this.data.seasonID));
    this.store.query.use(this.query);
  }

  pickAction(action: RosterAction): void {
    this.action.set(action);
    this.userID.set(null);
    this.reason.set(null);
    this.at.set('');
  }

  find(text: string): void {
    this.query.set(text.trim());
    this.userID.set(null);
  }

  save(): void {
    const userID = this.userID();
    if (userID === null || !this.ready())
      return;
    const done = () => this.dialogRef.close(true);
    const { teamID } = this.data;
    const reason = this.reason();
    if (this.action() === 'add')
      this.store.add(teamID, userID, this.pickedTime(), done);
    else if (this.action() === 'captain')
      this.store.changeCaptain(teamID, userID, done);
    else if (reason)
      this.store.remove(teamID, userID, reason, this.pickedTime(), done);
  }

  /** The time picked, as the API takes it; null for none, or one half typed. */
  private pickedTime(): string | null {
    const at = DateTime.fromISO(this.at());
    return at.isValid ? at.toUTC().toISO() : null;
  }

  cancel(): void {
    this.dialogRef.close(false);
  }
}

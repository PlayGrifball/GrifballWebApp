import { ChangeDetectionStrategy, Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import type { QuickSearchPlayerDto, StaffSignupResultDto } from '@api/models';
import { playerDetail } from '@core/layout/quickSearch/playerDetail';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SignupFieldsComponent } from '../../signupForm/signupFields/signupFields.component';
import { StaffSignupStore } from './staffSignup.store';

/** What the dialog is opened with: the season, and the player whose signup it corrects (none: staff pick one to add). */
export interface StaffSignupDialogData {
  seasonID: number;
  player: { userID: number, name: string } | null;
  /** The players already signed up (the page has the list): picking one of them corrects their signup instead. */
  signedUp?: number[];
}

/**
 * Staff's form for a player's signup, the signup form's own fields: adding one (the player is searched for) or correcting
 * the one they have. It stays open, with the reason, when the server refuses.
 */
@Component({
  selector: 'app-staff-signup-dialog',
  imports: [FormsModule, MatDialogModule, MatButtonModule, SignupFieldsComponent, SkeletonComponent],
  templateUrl: './staffSignupDialog.component.html',
  styleUrl: './staffSignupDialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [StaffSignupStore],
})
export class StaffSignupDialogComponent {
  private readonly dialogRef = inject<MatDialogRef<StaffSignupDialogComponent, StaffSignupResultDto | false>>(MatDialogRef);
  private readonly data = inject<StaffSignupDialogData>(MAT_DIALOG_DATA);
  private readonly store = inject(StaffSignupStore);

  private readonly openedToAdd = this.data.player === null;
  /** Opened to add a signup for a player searched for: another can be picked. */
  readonly canPickAnother = this.openedToAdd;
  /** The player shown is signed up already (opened to add, and one picked who is): the form corrects their signup, and says so. Computed from the player, so it can't fall out of step with who is shown. */
  readonly alreadySignedUp = computed(() => {
    const player = this.player();
    return this.openedToAdd && player !== null && (this.data.signedUp?.includes(player.userID) ?? false);
  });
  /** Adding a signup (a player searched for), or correcting one: opened on a player, or one shown who is signed up already. */
  readonly adding = computed(() => this.openedToAdd && !this.alreadySignedUp());
  readonly loadFailed = this.store.loadFailed;
  readonly player = this.store.player;
  readonly picked = this.store.picked;
  readonly loaded = this.store.loaded;
  readonly saving = this.store.saving;
  readonly error = this.store.error;
  readonly results = this.store.results;
  /** The form: the player's signup as it loads (empty until then); edits replace it. */
  readonly model = linkedSignal(() => this.store.signup());
  /** The text in the player search box. */
  readonly query = signal('');
  readonly detail = playerDetail;
  /** The signup keeps a time the season no longer offers: the form says so. */
  readonly hasNoLongerOffered = computed(() => this.model().timeslots.some(t => t.noLongerOffered));

  constructor() {
    if (this.data.player)
      this.store.load(this.data.seasonID, this.data.player.userID, this.data.player.name, false);
  }

  search(text: string): void {
    this.query.set(text);
    this.store.search(text);
  }

  pick(result: QuickSearchPlayerDto): void {
    this.query.set('');
    this.store.load(this.data.seasonID, result.userID, result.name);
  }

  unpick(): void {
    this.store.unpick();
  }

  /** Reads the player's signup again, after it failed to load. */
  retry(): void {
    const player = this.player();
    if (player)
      this.store.load(this.data.seasonID, player.userID, player.name, this.openedToAdd);
  }

  save(valid: boolean): void {
    if (!valid || !this.picked())
      return;
    this.store.save(this.data.seasonID, this.adding(), this.model(), result => this.dialogRef.close(result));
  }

  cancel(): void {
    this.dialogRef.close(false);
  }
}

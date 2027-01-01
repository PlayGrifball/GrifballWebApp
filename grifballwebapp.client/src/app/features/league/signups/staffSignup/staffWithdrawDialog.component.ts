import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatRadioModule } from '@angular/material/radio';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

/** What staff chose: whether the player can sign up again, and the reason the player sees (none when left blank). */
export interface StaffWithdrawal {
  canSignUpAgain: boolean;
  reason: string | null;
}

/** What the dialog is opened with: whose signup is being withdrawn. */
export interface StaffWithdrawDialogData {
  playerName: string;
}

/**
 * Asks staff which kind of withdrawal: the player can sign up again while signups are open, or can't sign up again this season (the
 * default: only staff adding them back, or allowing it, lifts it). Closes with the choice (`canSignUpAgain`), or with nothing when canceled.
 */
@Component({
  selector: 'app-staff-withdraw-dialog',
  imports: [FormsModule, MatDialogModule, MatButtonModule, MatRadioModule, MatFormFieldModule, MatInputModule],
  templateUrl: './staffWithdrawDialog.component.html',
  styleUrl: './staffWithdrawDialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StaffWithdrawDialogComponent {
  private readonly dialogRef = inject<MatDialogRef<StaffWithdrawDialogComponent, StaffWithdrawal>>(MatDialogRef);
  readonly data = inject<StaffWithdrawDialogData>(MAT_DIALOG_DATA);

  /** Whether the player can sign up again: not by default. */
  readonly canSignUpAgain = signal(false);
  /** Why, for the player to see: at most this many characters. */
  readonly reasonMaxLength = 300;
  readonly reason = signal('');

  confirm(): void {
    this.dialogRef.close({ canSignUpAgain: this.canSignUpAgain(), reason: this.reason().trim() || null });
  }

  cancel(): void {
    this.dialogRef.close();
  }
}

import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatRadioModule } from '@angular/material/radio';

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
  imports: [FormsModule, MatDialogModule, MatButtonModule, MatRadioModule],
  templateUrl: './staffWithdrawDialog.component.html',
  styleUrl: './staffWithdrawDialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StaffWithdrawDialogComponent {
  private readonly dialogRef = inject<MatDialogRef<StaffWithdrawDialogComponent, boolean>>(MatDialogRef);
  readonly data = inject<StaffWithdrawDialogData>(MAT_DIALOG_DATA);

  /** Whether the player can sign up again: not by default. */
  readonly canSignUpAgain = signal(false);

  confirm(): void {
    this.dialogRef.close(this.canSignUpAgain());
  }

  cancel(): void {
    this.dialogRef.close(undefined);
  }
}

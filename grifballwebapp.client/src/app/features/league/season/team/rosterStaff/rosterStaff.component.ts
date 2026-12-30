import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, output } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import type { TeamPagePlayerDto } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { ChangeRosterDialogComponent, ChangeRosterDialogData } from './changeRosterDialog/changeRosterDialog.component';
import { rosterChangeText } from './rosterChangeText';
import { RosterStaffStore } from './rosterStaff.store';

/**
 * Staff's part of a team's page once its draft is over or its season has started: changing its roster (a player added or taken off, another
 * captain), and the changes made so far, in the order they were made (the page's own "Former players" lists those who left, with why).
 */
@Component({
  selector: 'app-roster-staff',
  imports: [DatePipe, MatButtonModule, SkeletonComponent],
  templateUrl: './rosterStaff.component.html',
  styleUrl: './rosterStaff.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [RosterStaffStore],
})
export class RosterStaffComponent {
  private readonly store = inject(RosterStaffStore);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);

  readonly teamID = input.required<number>();
  readonly seasonID = input.required<number>();
  readonly teamName = input.required<string>();
  /** When the season started, as the API sends it: no player joined before. */
  readonly seasonStart = input.required<string>();
  /** The draft board still works: the dialog says that changing the roster closes it for good. */
  readonly draftOpen = input(false);
  readonly players = input.required<TeamPagePlayerDto[]>();
  /** The roster was changed: the page reads the team again. */
  readonly changed = output<void>();

  readonly changes = this.store.changes;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly text = rosterChangeText;

  constructor() {
    this.store.teamID.use(this.teamID);
  }

  open(): void {
    const data: ChangeRosterDialogData = { teamID: this.teamID(), seasonID: this.seasonID(), teamName: this.teamName(), seasonStart: this.seasonStart(), draftOpen: this.draftOpen(), players: this.players() };
    this.dialog.open<ChangeRosterDialogComponent, ChangeRosterDialogData, boolean>(ChangeRosterDialogComponent, { data, width: '520px', maxWidth: '95vw' })
      .afterClosed().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(saved => {
        if (saved) {
          this.store.reload();
          this.changed.emit();
        }
      });
  }
}

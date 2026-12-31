import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { DecimalPipe, PercentPipe } from '@angular/common';
import type { DraftTimeslot } from '@api/models';
import { DraftHelperStore } from './draftHelper.store';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';

/**
 * The draft helper beside the board: the picks suggested for the team on deck (each with its score and why) and the pool in
 * detail (region, whether they'd captain, the timeslots they signed up for, their career). Reloads as the draft changes.
 */
@Component({
  selector: 'app-draft-helper',
  imports: [DecimalPipe, PercentPipe, SkeletonComponent],
  templateUrl: './draftHelper.component.html',
  styleUrl: './draftHelper.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [DraftHelperStore],
})
export class DraftHelperComponent {
  private readonly store = inject(DraftHelperStore);

  readonly seasonID = input.required<number>();
  /** The draft's state as the page has it: a change (a pick made, undone or moved, the order or the lock changed) loads the helper again. */
  readonly draftKey = input('');
  /** The team to suggest picks for; left out, the team on deck. */
  readonly teamID = input<number | undefined>(undefined);

  readonly pool = this.store.pool;
  readonly suggestions = this.store.suggestions;
  readonly firstLoad = this.store.firstLoad;

  constructor() {
    this.store.seasonID.use(this.seasonID);
    this.store.draftKey.use(this.draftKey);
    this.store.teamID.use(this.teamID);
  }

  /** "Mon 20:00, Tue 21:30": the timeslots in league time, as the season offers them. */
  timeslots(slots: DraftTimeslot[]): string {
    return slots.map(s => `${s.dayOfWeek.slice(0, 3)} ${s.time.slice(0, 5)}`).join(', ');
  }
}

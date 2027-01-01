import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { BidDraftStore } from '../bidDraft/bidDraft.store';
import { TeamBuilderComponent } from '../teamBuilder/teamBuilder.component';

/** A season's draft page: the team builder, with the bid draft's store, which a season drafted in turns has nothing in. */
@Component({
  selector: 'app-draft-board',
  imports: [TeamBuilderComponent],
  template: '<app-team-builder [seasonID]="seasonID()" />',
  providers: [BidDraftStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DraftBoardComponent {
  /** The :seasonID of the route (0: the current season). */
  readonly seasonID = input.required<unknown>();
}

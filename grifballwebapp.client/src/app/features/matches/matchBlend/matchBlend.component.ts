import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ToDatePipe } from '@shared/toDate.pipe';
import { MatchBlendStore } from './matchBlend.store';

/** The staff's "Get this match for Blender": has the whole match made into a Blender file, shows how far it is, and hands it over. */
@Component({
  selector: 'app-match-blend',
  imports: [DatePipe, ToDatePipe],
  templateUrl: './matchBlend.component.html',
  styleUrl: './matchBlend.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [MatchBlendStore],
})
export class MatchBlendComponent {
  private readonly store = inject(MatchBlendStore);

  /** The Waypoint match ID. */
  readonly matchID = input.required<string>();

  readonly status = this.store.status;
  readonly making = this.store.making;
  readonly failed = this.store.failed;
  /** A plain link: the browser downloads the file itself, straight to disk and with its own progress (the session is a cookie). */
  readonly file = computed(() => `/api/matches/${this.matchID()}/blend/file`);

  constructor() {
    this.store.matchID.use(this.matchID);
  }

  make(): void {
    this.store.make();
  }
}

import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, OnInit } from '@angular/core';
import type { CourtModelQueueItemDto } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { courtModelKey, CourtModelsStore } from './courtModels.store';

/**
 * Commissioners and sysadmins: the 3D model of every court replays were played on (the theater view's), in the order
 * the film job renders them (the most-played map first), with where each stands. A map version can be put at the
 * very front of that order, and a finished model made once more.
 */
@Component({
  selector: 'app-court-models',
  imports: [DatePipe, SkeletonComponent],
  templateUrl: './courtModels.component.html',
  styleUrl: './courtModels.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [CourtModelsStore],
})
export class CourtModelsComponent implements OnInit {
  private readonly store = inject(CourtModelsStore);

  readonly models = this.store.models;
  readonly loading = this.store.loading;
  readonly error = this.store.error;
  readonly busy = this.store.busy;

  readonly key = courtModelKey;

  ngOnInit(): void {
    this.store.load();
  }

  refresh(): void {
    this.store.load();
  }

  /** Whether the staff asked for it next (or again), and the film job has not taken it yet. */
  asked(model: CourtModelQueueItemDto): boolean {
    return model.askedNextAt !== null;
  }

  /**
   * What putting it at the front is called: nothing for one being rendered, or already at the very front by the
   * staff's ask; "Render again" for a finished one not asked for yet; "Render next" otherwise.
   */
  frontAction(model: CourtModelQueueItemDto): 'Render next' | 'Render again' | null {
    if (model.state === 'Rendering' || (this.asked(model) && model.queuePosition === 1))
      return null;
    return model.state === 'Done' && !this.asked(model) ? 'Render again' : 'Render next';
  }

  /** To the front of the queue: a finished model is made again, any other is rendered next. */
  toFront(model: CourtModelQueueItemDto): void {
    if (model.state === 'Done')
      this.store.renderAgain(model);
    else
      this.store.renderNext(model);
  }

  cancel(model: CourtModelQueueItemDto): void {
    this.store.cancel(model);
  }
}

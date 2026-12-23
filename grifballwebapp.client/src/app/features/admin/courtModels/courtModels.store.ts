import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { Observable } from 'rxjs';
import type { CourtModelQueueItemDto } from '@api/models';
import { StaffCourtModelsService } from '@api/services/staff-court-models.service';
import { AppLog } from '@core/telemetry/appLog';
import { problemText } from '@shared/errorText';

/** What names a map version on the page: its map's ID and its own. */
export function courtModelKey(model: Pick<CourtModelQueueItemDto, 'mapAssetID' | 'mapVersionID'>): string {
  return `${model.mapAssetID}/${model.mapVersionID}`;
}

/**
 * The staff's court models page: the courts' 3D models in the order the film job renders them, and putting a map
 * version at the front of that order. One per page (the component provides it).
 */
@Injectable()
export class CourtModelsStore {
  private readonly log = inject(AppLog);
  private readonly api = inject(StaffCourtModelsService);
  private readonly snackBar = inject(MatSnackBar);

  private readonly _models = signal<CourtModelQueueItemDto[] | null>(null);
  readonly models = this._models.asReadonly();
  private readonly _loading = signal(true);
  readonly loading = this._loading.asReadonly();
  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();
  /** The map version an action is on its way for (its key): every action button waits for the answer. */
  private readonly _busy = signal<string | null>(null);
  readonly busy = this._busy.asReadonly();

  /** Loads the queue (again): loading only while nothing is shown, so a reload keeps the list shown. */
  load(): void {
    if (!this._models())
      this._loading.set(true);
    this._error.set(null);
    this.api.getCourtModelQueue().subscribe({
      next: models => {
        this._models.set(models);
        this._loading.set(false);
      },
      error: err => {
        this._error.set('Failed to load the court models');
        this.log.error('Failed to load the court models', err);
        this._loading.set(false);
      },
    });
  }

  /** Puts a map version at the very front of the queue. */
  renderNext(model: CourtModelQueueItemDto): void {
    this.act(model, this.api.renderCourtModelNext(ids(model)), "Couldn't put that map next.");
  }

  /** Has a finished model made once more, at the very front of the queue. */
  renderAgain(model: CourtModelQueueItemDto): void {
    this.act(model, this.api.renderCourtModelAgain(ids(model)), "Couldn't ask for that model again.");
  }

  /** Takes the ask back: the map version waits its own turn again. */
  cancel(model: CourtModelQueueItemDto): void {
    this.act(model, this.api.cancelCourtModelRenderNext(ids(model)), "Couldn't take that back.");
  }

  /** An action on a map version, then the queue again (its order changed); a refusal is said in a snackbar. */
  private act(model: CourtModelQueueItemDto, request: Observable<void>, failed: string): void {
    this._busy.set(courtModelKey(model));
    request.subscribe({
      next: () => {
        this._busy.set(null);
        this.load();
      },
      error: (error: HttpErrorResponse) => {
        this._busy.set(null);
        this.snackBar.open(problemText(error, failed), 'Close');
        // It may be refused because the page is behind (the model is being rendered by now): shown as it stands
        this.load();
      },
    });
  }
}

function ids(model: CourtModelQueueItemDto): { mapAssetID: string, mapVersionID: string } {
  return { mapAssetID: model.mapAssetID, mapVersionID: model.mapVersionID };
}

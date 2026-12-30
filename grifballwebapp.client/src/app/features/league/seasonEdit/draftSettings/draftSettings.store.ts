import type { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { DraftSettingsDto } from '@api/models';
import { BidDraftService } from '@api/services/bid-draft.service';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** How a season is drafted, as the season editor shows and saves it. The component provides it. */
@Injectable()
export class DraftSettingsStore {
  private readonly api = inject(BidDraftService);
  private readonly snackBar = inject(MatSnackBar);

  /** The season edited (0: a new one, with the defaults): the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    params: () => {
      const seasonID = this.seasonID.value();
      return seasonID && seasonID > 0 ? seasonID : undefined;
    },
    stream: ({ params: seasonID }) => this.api.getDraftSettings({ seasonID }),
  }), null);
  /** The season's settings; null for a new one, or until they are in. */
  readonly settings = this.loaded.value;
  /** They couldn't be loaded. */
  readonly failed = this.loaded.failing;

  /** Saves the settings; `saved` once they are. A refusal (the draft has started) says why. */
  save(seasonID: number, settings: DraftSettingsDto, saved: () => void): void {
    this.api.setDraftSettings({ seasonID, body: settings }).subscribe({
      next: saved,
      error: (e: HttpErrorResponse) => this.snackBar.open(`Draft settings not saved: ${errorText(e, 'the server refused them')}`, 'Close'),
    });
  }
}

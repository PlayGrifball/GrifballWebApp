import { inject, Injectable, signal } from '@angular/core';
import type { SheetDto } from '@api/models';
import { ExcelService } from '@api/services/excel.service';
import { AppLog } from '@core/telemetry/appLog';

/** Appending a match to a sheet. One per form (the component provides it). */
@Injectable()
export class ExcelFormStore {
  private readonly log = inject(AppLog);
  private readonly excel = inject(ExcelService);

  private readonly _submittingMatch = signal(false);
  readonly submittingMatch = this._submittingMatch.asReadonly();

  /** Appends a match to the sheet; the answer, or the failure, is logged. */
  appendMatch(matchID: string, sheet: SheetDto): void {
    this._submittingMatch.set(true);
    this.excel.appendMatch({ matchID, body: sheet })
      .subscribe({
        next: () => this.log.info('Excel: match appended to the sheet'),
        error: result => this.log.error('Excel: failed to append the match', result),
      }).add(() => this._submittingMatch.set(false));
  }
}

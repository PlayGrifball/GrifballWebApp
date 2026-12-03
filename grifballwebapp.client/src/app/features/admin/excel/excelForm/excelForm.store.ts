import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { SheetDto } from '@api/models';
import { ExcelService } from '@api/services/excel.service';
import { isReportedFailure } from '@core/http/clientErrors';
import { AppLog } from '@core/telemetry/appLog';
import { problemText } from '@shared/errorText';

/** Appending a match to a sheet. One per form (the component provides it). */
@Injectable()
export class ExcelFormStore {
  private readonly log = inject(AppLog);
  private readonly excel = inject(ExcelService);
  private readonly snackBar = inject(MatSnackBar);

  private readonly _submittingMatch = signal(false);
  readonly submittingMatch = this._submittingMatch.asReadonly();

  /** Appends a match to the sheet, and says whether it worked (a server error, or no answer, is errorNotice.ts's to say, with its trace ID). */
  appendMatch(matchID: string, sheet: SheetDto): void {
    this._submittingMatch.set(true);
    this.excel.appendMatch({ matchID, body: sheet })
      .subscribe({
        next: () => {
          this.log.info('Excel: match appended to the sheet');
          this.snackBar.open('Match appended to the sheet', 'Close', { duration: 4000 });
        },
        error: (error: HttpErrorResponse) => {
          this.log.error('Excel: failed to append the match', error);
          if (!isReportedFailure(error))
            this.snackBar.open(problemText(error, "Couldn't append the match to the sheet"), 'Close');
        },
      }).add(() => this._submittingMatch.set(false));
  }
}

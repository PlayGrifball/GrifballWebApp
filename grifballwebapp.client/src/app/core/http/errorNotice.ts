import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentInjector, Injectable, PLATFORM_ID, inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { parseTraceparent, TELEMETRY_URL } from '../telemetry/browserTelemetry';
import { BACKGROUND_READ } from './backgroundRead';
import { callTraceparent, isReportedFailure } from './clientErrors';
import type { MatSnackBar } from '@angular/material/snack-bar';
import { errorText } from '@shared/errorText';

export const SERVER_UNREACHABLE = "Couldn't reach the server.";
const WENT_WRONG = 'Something went wrong.';

/**
 * Tells the user a call failed on the server, with the trace ID to pass on when reporting it: a snack bar that stays
 * until the user uses its button (to copy the ID), coming back after any other snack bar that takes its place. One at a
 * time, so the first isn't lost to the failures after it. It opens after the caller's own error handling.
 */
@Injectable({ providedIn: 'root' })
export class ErrorNotice {
  private readonly injector = inject(EnvironmentInjector);
  /** A notice the user hasn't closed yet. */
  private pending = false;

  async show(error: HttpErrorResponse): Promise<void> {
    // Loaded when first needed, as the snack bar's defaults are (shared/snackBarDefaults.ts)
    const { MatSnackBar } = await import('@angular/material/snack-bar');
    if (this.pending || this.injector.destroyed)
      return;
    this.pending = true;
    const traceID = parseTraceparent(callTraceparent(error))?.traceId;
    // The server's own reason (a ProblemDetails) only: a proxy answers with its own text or a whole page
    const reason = typeof error.error === 'object' ? errorText(error, WENT_WRONG) : WENT_WRONG;
    const what = error.status === 0 ? SERVER_UNREACHABLE : `${reason} (${error.status})`;
    this.open(this.injector.get(MatSnackBar), traceID ? `${what} Trace ID: ${traceID}` : what, traceID);
  }

  /** Opens the notice, with a button that copies `traceID`, or one that only closes it. */
  private open(snackBar: MatSnackBar, message: string, traceID?: string): void {
    const ref = snackBar.open(message, traceID ? 'Copy trace ID' : 'Close', { duration: 0 });
    let copied: Promise<void> | undefined;
    // Copied as the button is clicked: the browser allows it then
    if (traceID)
      ref.onAction().subscribe(() => {
        copied = navigator.clipboard?.writeText(traceID) ?? Promise.reject(new Error('No clipboard'));
        copied.catch(() => undefined);
      });
    ref.afterDismissed().subscribe(({ dismissedByAction }) => {
      if (!dismissedByAction)
        this.whenFree(snackBar, () => this.open(snackBar, message, traceID));
      else if (copied)
        // Not copied: the ID goes back on screen
        void copied.then(() => this.pending = false, () => this.whenFree(snackBar, () => this.open(snackBar, message)));
      else
        this.pending = false;
    });
  }

  /** Runs `then` once no snack bar is open. */
  private whenFree(snackBar: MatSnackBar, then: () => void): void {
    if (this.injector.destroyed)
      return;
    const other = snackBar._openedSnackBarRef;
    if (other)
      other.afterDismissed().subscribe(() => this.whenFree(snackBar, then));
    else
      then();
  }
}

/**
 * Shows the user the calls worth telling them about: a server error, or no answer to something they did (a save). A read
 * with no answer is mostly a background refresh, and the telemetry's own batches are nobody's action. A read marked
 * {@link BACKGROUND_READ} (a timed refresh) gets no notice at all: nobody was waiting on it.
 */
export const errorNoticeInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isPlatformBrowser(inject(PLATFORM_ID)) || req.url.endsWith(TELEMETRY_URL) || req.context.get(BACKGROUND_READ))
    return next(req);
  const notice = inject(ErrorNotice);
  return next(req).pipe(catchError((error: unknown) => {
    if (error instanceof HttpErrorResponse && isReportedFailure(error)
      && (error.status !== 0 || req.method !== 'GET'))
      void notice.show(error);
    return throwError(() => error);
  }));
};

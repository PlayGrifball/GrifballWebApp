import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentInjector, Injectable, PLATFORM_ID, inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { parseTraceparent, TELEMETRY_URL } from '../telemetry/browserTelemetry';
import { callTraceparent, isCancelledByBrowser, isReportedFailure } from './clientErrors';
import { errorText } from '@shared/errorText';

export const SERVER_UNREACHABLE = "Couldn't reach the server.";

/**
 * Tells the user a call failed on the server, with the trace ID to pass on when reporting it: a snack bar that stays
 * until closed, with a button that copies the ID. One at a time, so the first isn't lost to the failures after it. It
 * opens after the caller's own error handling, so it takes the place of a snack bar that says less.
 */
@Injectable({ providedIn: 'root' })
export class ErrorNotice {
  private readonly injector = inject(EnvironmentInjector);
  private showing = false;

  async show(error: HttpErrorResponse): Promise<void> {
    // Loaded when first needed, as the snack bar's defaults are (shared/snackBarDefaults.ts)
    const { MatSnackBar } = await import('@angular/material/snack-bar');
    if (this.showing || this.injector.destroyed)
      return;
    this.showing = true;
    const traceID = parseTraceparent(callTraceparent(error))?.traceId;
    const what = error.status === 0 ? SERVER_UNREACHABLE : `${errorText(error, 'Something went wrong.')} (${error.status})`;
    const ref = this.injector.get(MatSnackBar).open(
      traceID ? `${what} Trace ID: ${traceID}` : what,
      traceID ? 'Copy trace ID' : 'Close',
      { duration: 0 },
    );
    ref.afterDismissed().subscribe(() => this.showing = false);
    if (traceID)
      // Refused (no permission): the ID is still on screen until then
      ref.onAction().subscribe(() => void navigator.clipboard?.writeText(traceID).catch(() => undefined));
  }
}

/**
 * Shows the user the calls worth telling them about: a server error, or no answer to something they did (a save). A read
 * with no answer is mostly a background refresh, and the telemetry's own batches are nobody's action.
 */
export const errorNoticeInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isPlatformBrowser(inject(PLATFORM_ID)) || req.url.endsWith(TELEMETRY_URL))
    return next(req);
  const notice = inject(ErrorNotice);
  return next(req).pipe(catchError((error: unknown) => {
    if (error instanceof HttpErrorResponse && isReportedFailure(error)
      && (error.status !== 0 || (req.method !== 'GET' && !isCancelledByBrowser(false, document, navigator))))
      void notice.show(error);
    return throwError(() => error);
  }));
};

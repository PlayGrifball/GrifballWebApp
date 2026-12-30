import { HttpContext, HttpContextToken } from '@angular/common/http';
import { defer, Observable, repeat } from 'rxjs';

/**
 * Set on a read the user did not ask for (a timed refresh of what is on screen): if it gets a 5xx,
 * `errorNoticeInterceptor` leaves the notice out, which would stay on screen until closed for something nobody was
 * waiting on. The failure is still reported to telemetry.
 */
export const BACKGROUND_READ = new HttpContextToken<boolean>(() => false);

/** The context of a background read: the last argument of a generated API method. */
export function backgroundRead(): HttpContext {
  return new HttpContext().set(BACKGROUND_READ, true);
}

/**
 * `read` now (the first read is the user's, with the notice, unless `quietFirst` says it is an automatic retry), then
 * again every `delayMs` after each answer as a background read. A failed read ends it, as `repeat` does.
 */
export function pollQuietly<T>(read: (context?: HttpContext) => Observable<T>, delayMs: number, quietFirst: () => boolean = () => false): Observable<T> {
  return defer(() => {
    let first = !quietFirst();
    return defer(() => {
      const context = first ? undefined : backgroundRead();
      first = false;
      return read(context);
    }).pipe(repeat({ delay: delayMs }));
  });
}

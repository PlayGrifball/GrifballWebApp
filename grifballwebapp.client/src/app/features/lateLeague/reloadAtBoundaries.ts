import { effect } from '@angular/core';

/** The longest a timer can wait (about 24.8 days): a later boundary is waited for in turns, each ending in a reload. */
const MAX_WAIT_MS = 2_147_000_000;

/** A second past the boundary, so the server's clock has crossed it too. */
const SLACK_MS = 1_000;

/**
 * Loads again when the next of `times` (ISO instants: where an event starts or ends) passes, so what depends on the time
 * (its phase, whether it can still be deleted, which list it is in) changes with no change of the event itself to push.
 * Call it in an injection context, a store's constructor; `times` is read as a signal, so the new load schedules the next.
 */
export function reloadAtBoundaries(times: () => readonly string[], reload: () => void): void {
  effect(onCleanup => {
    const now = Date.now();
    const upcoming = times().map(t => Date.parse(t)).filter(t => t > now);
    if (upcoming.length === 0)
      return;
    const next = Math.min(...upcoming);
    const timer = setTimeout(reload, Math.min(next - now + SLACK_MS, MAX_WAIT_MS));
    onCleanup(() => clearTimeout(timer));
  });
}

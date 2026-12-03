import { DateTime } from 'luxon';
import { LEAGUE_TIME_ZONE } from './leagueTimeZone';

// League time for the Late League event pages, with Luxon: its own file, so only the pages that convert times load Luxon
// (leagueTimeZone.ts is in every page's bundle through pageMeta.ts).

/** A datetime-local control's text, minutes only. */
const INPUT_FORMAT = "yyyy-LL-dd'T'HH:mm";

/** An instant from the API (ISO 8601) as a datetime-local control's text in league time: "2026-12-01T15:00". */
export function toLeagueInput(iso: string): string {
  const time = DateTime.fromISO(iso, { zone: 'utc' });
  if (!time.isValid)
    throw new RangeError(`Not a time: ${iso}`);
  return time.setZone(LEAGUE_TIME_ZONE).toFormat(INPUT_FORMAT);
}

/**
 * A datetime-local control's text, which is league time, as the UTC instant the API takes (ISO 8601 with a Z, to the millisecond). A time the
 * clocks skip (the hour spring forward leaves out) is read as an hour later, and one they repeat (fall back) as its first.
 */
export function fromLeagueInput(text: string): string {
  const time = DateTime.fromISO(text, { zone: LEAGUE_TIME_ZONE });
  if (!time.isValid)
    throw new RangeError(`Not a time: ${text}`);
  // A repeated time is read as its second by Luxon: an hour earlier shows the same clock time, it is the first
  const earlier = time.minus({ hours: 1 });
  const first = earlier.toFormat(INPUT_FORMAT) === time.toFormat(INPUT_FORMAT) ? earlier : time;
  return new Date(first.toMillis()).toISOString();
}

/** An instant from the API (ISO 8601) formatted in league time with Luxon's tokens ("LLL d, y, h:mm a ZZZZ": Dec 1, 2026, 7:00 PM EST). */
export function formatLeagueTime(iso: string, format: string): string {
  const time = DateTime.fromISO(iso, { zone: 'utc' });
  return time.isValid ? time.setZone(LEAGUE_TIME_ZONE).setLocale('en-US').toFormat(format) : '';
}

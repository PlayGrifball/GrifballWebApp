import { DateTime } from 'luxon';

/**
 * The league's time zone, the one constant for it on the client (ScheduleService.LeagueTimeZoneId on the server): the
 * day a match or season is on in descriptions (shared/pageMeta.ts), the zone signup times are offered in
 * (availability.service.ts), and the one staff type and read Late League event times in (the event form and pages).
 */
export const LEAGUE_TIME_ZONE = 'America/New_York';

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
  return new Date(time.toMillis()).toISOString();
}

/** An instant from the API (ISO 8601) formatted in league time with Luxon's tokens ("LLL d, y, h:mm a ZZZZ": Dec 1, 2026, 7:00 PM EST). */
export function formatLeagueTime(iso: string, format: string): string {
  const time = DateTime.fromISO(iso, { zone: 'utc' });
  return time.isValid ? time.setZone(LEAGUE_TIME_ZONE).setLocale('en-US').toFormat(format) : '';
}

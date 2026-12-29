import type { SeasonMatchResult } from '@api/models';
import { DateTime } from 'luxon';

/** One team of a match on a calendar, with the games it won. */
export interface CalendarSide {
  name: string;
  score: number | null;
  won: boolean;
}

/** A match as a calendar shows it: a season's with both of its teams, a team's with its opponent and how it went. */
export interface CalendarMatch {
  seasonMatchID: number;
  time: DateTime;
  sides: CalendarSide[];
  /** How it went for the team whose calendar this is ("Won 2–1"); null on a season's calendar, and until it has a result. */
  outcome: string | null;
  decided: boolean;
  forfeit: boolean;
  playoffs: boolean;
  timesRescheduled: number;
}

/** Something else on a day: a date of the season's own ("Signups open"). */
export interface CalendarNote {
  time: DateTime;
  name: string;
}

export interface CalendarDay {
  /** The date, ISO 8601: "2026-12-02". */
  date: string;
  day: DateTime;
  /** A day of the month before or after, filling its week: shown without what is on it. */
  outside: boolean;
  matches: CalendarMatch[];
  notes: CalendarNote[];
}

/** The months a calendar goes through: its first entry's to its last's. */
export interface CalendarRange {
  first: DateTime;
  last: DateTime;
}

const DAYS_IN_WEEK = 7;

/** What a side without a team is called: one still to come, or in an imported season (over) one its source didn't tell. */
export function missingTeam(archived: boolean): string {
  return archived ? 'Unknown team' : 'TBD';
}

/** Whether a side forfeited. */
export function isForfeit(...results: (SeasonMatchResult | null)[]): boolean {
  return results.includes('Forfeit');
}

/** The months from the first entry's to the last's; null without any. */
export function calendarRange(entries: readonly { time: DateTime }[]): CalendarRange | null {
  if (entries.length === 0)
    return null;
  const times = entries.map(e => e.time.toMillis());
  return {
    first: DateTime.fromMillis(Math.min(...times)).startOf('month'),
    last: DateTime.fromMillis(Math.max(...times)).startOf('month'),
  };
}

/** The month a calendar opens on: `now`'s, or the nearest one with something on it (a season over, or still to come). */
export function openingMonth(range: CalendarRange | null, now: DateTime): DateTime {
  const month = now.startOf('month');
  if (range && month < range.first)
    return range.first;
  return range && month > range.last ? range.last : month;
}

/** The days of a month's weeks, Sunday first, each with its matches and notes in order of time. */
export function monthDays(month: DateTime, matches: readonly CalendarMatch[], notes: readonly CalendarNote[]): CalendarDay[] {
  const matchesOn = byDate(matches);
  const notesOn = byDate(notes);
  const first = month.startOf('month');
  // Luxon's weekday is 1 for Monday to 7 for Sunday
  const before = first.weekday % DAYS_IN_WEEK;
  const count = Math.ceil((before + first.daysInMonth!) / DAYS_IN_WEEK) * DAYS_IN_WEEK;
  return Array.from({ length: count }, (_, i) => {
    const day = first.plus({ days: i - before });
    const date = day.toISODate()!;
    const outside = !day.hasSame(first, 'month');
    return {
      date, day, outside,
      matches: outside ? [] : matchesOn.get(date) ?? [],
      notes: outside ? [] : notesOn.get(date) ?? [],
    };
  });
}

/** The entries by the viewer's local date they are on, each date's in order of time. */
function byDate<T extends { time: DateTime }>(entries: readonly T[]): Map<string, T[]> {
  const dates = new Map<string, T[]>();
  for (const entry of [...entries].sort((a, b) => a.time.toMillis() - b.time.toMillis())) {
    const date = entry.time.toISODate()!;
    const on = dates.get(date);
    if (on)
      on.push(entry);
    else
      dates.set(date, [entry]);
  }
  return dates;
}

/**
 * The time zone a month's matches are shown in ("EST"): both of its names when the clocks change between them ("EDT/EST"),
 * and the middle of the month's for one without matches.
 */
export function timeZoneName(month: DateTime, days: readonly CalendarDay[]): string {
  const times = days.flatMap(d => d.matches.map(m => m.time));
  const names = (times.length > 0 ? times : [month.set({ day: 15 })]).map(t => t.toFormat('ZZZZ'));
  return [...new Set(names)].join('/');
}

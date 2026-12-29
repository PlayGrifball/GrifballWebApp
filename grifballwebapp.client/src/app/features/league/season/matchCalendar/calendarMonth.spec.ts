import { DateTime } from 'luxon';
import { CalendarMatch, calendarRange, isForfeit, monthDays, openingMonth, timeZoneName } from './calendarMonth';

/** A match at a local time, as the viewer's calendar places it. */
const match = (seasonMatchID: number, local: string): CalendarMatch => ({
  seasonMatchID, time: DateTime.fromISO(local), sides: [], outcome: null, decided: false, forfeit: false, playoffs: false, timesRescheduled: 0,
});
const on = (date: string) => DateTime.fromISO(date);

describe('monthDays', () => {
  it('fills the weeks of the month, Sunday to Saturday, with the days around it', () => {
    // December 2026 starts on a Tuesday and ends on a Thursday
    const days = monthDays(on('2026-12-15'), [], []);
    expect(days).toHaveSize(35);
    expect(days[0].date).toBe('2026-11-29');
    expect(days.at(-1)!.date).toBe('2027-01-02');
    expect(days.filter(d => !d.outside)).toHaveSize(31);
  });

  it('adds no week to a month that is whole weeks, and a sixth to one that needs it', () => {
    // February 2026 is a Sunday to a Saturday; August 2026 starts on a Saturday
    expect(monthDays(on('2026-02-01'), [], [])).toHaveSize(28);
    expect(monthDays(on('2026-08-01'), [], [])).toHaveSize(42);
  });

  it('has every day of a month the clocks change in once', () => {
    const dates = monthDays(on('2026-11-01'), [], []).map(d => d.date);
    expect(new Set(dates).size).toBe(dates.length);
  });

  it('puts each match and note on its local day, in order of time, and none on the days around the month', () => {
    const days = monthDays(on('2026-12-01'), [match(2, '2026-12-02T21:30'), match(1, '2026-12-02T19:30'), match(3, '2026-11-30T20:00')],
      [{ name: 'Draft', time: on('2026-12-05T20:00') }]);
    expect(days.filter(d => d.matches.length).map(d => [d.date, d.matches.map(m => m.seasonMatchID)])).toEqual([['2026-12-02', [1, 2]]]);
    expect(days.filter(d => d.notes.length).map(d => [d.date, d.notes[0].name])).toEqual([['2026-12-05', 'Draft']]);
  });
});

describe('calendarRange and openingMonth', () => {
  const range = calendarRange([match(1, '2026-11-20T20:00'), match(2, '2026-10-05T20:00'), match(3, '2027-01-31T23:00')])!;
  const opening = (now: string) => openingMonth(range, on(now)).toISODate();

  it('goes from the first entry\'s month to the last\'s', () => {
    expect([range.first.toISODate(), range.last.toISODate()]).toEqual(['2026-10-01', '2027-01-01']);
    expect(calendarRange([])).toBeNull();
  });

  it('opens on this month, or the nearest with something on it', () => {
    expect(opening('2026-12-15')).toBe('2026-12-01');
    expect(opening('2026-08-15')).toBe('2026-10-01');
    expect(opening('2028-02-15')).toBe('2027-01-01');
    expect(openingMonth(null, on('2026-08-15')).toISODate()).toBe('2026-08-01');
  });
});

describe('isForfeit', () => {
  it('is one when either side forfeited', () => {
    expect(isForfeit('Won', 'Forfeit')).toBeTrue();
    expect(isForfeit('Won', 'Loss')).toBeFalse();
    expect(isForfeit(null, null)).toBeFalse();
  });
});

describe('timeZoneName', () => {
  /** What November 2026 says for matches at these New York times: the clocks go back on the 1st at 2 am. */
  const november = (...times: string[]) => {
    const month = DateTime.fromISO('2026-11-01', { zone: 'America/New_York' });
    return timeZoneName(month, monthDays(month, times.map((t, i) => ({ ...match(i, t), time: DateTime.fromISO(t, { zone: 'America/New_York' }) })), []));
  };

  it("is the matches' own, not the first of the month's", () => {
    expect(november('2026-11-10T20:00', '2026-11-12T20:00')).toBe('EST');
  });

  it('is both when the clocks change between matches', () => {
    expect(november('2026-11-01T00:30', '2026-11-12T20:00')).toBe('EDT/EST');
  });

  it("is the middle of the month's without matches", () => {
    expect(november()).toBe('EST');
  });
});

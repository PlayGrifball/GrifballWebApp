import { LEAGUE_TIME_ZONE } from './leagueTimeZone';
import { formatLeagueTime, fromLeagueInput, toLeagueInput } from './leagueTime';
import { LeagueTimePipe } from './leagueTime.pipe';

describe('leagueTimeZone', () => {
  it('is Eastern time', () => {
    expect(LEAGUE_TIME_ZONE).toBe('America/New_York');
  });

  describe('toLeagueInput', () => {
    it('shows an instant as league time: five hours behind UTC in winter, four in summer', () => {
      expect(toLeagueInput('2026-12-01T20:00:00Z')).toBe('2026-12-01T15:00');
      expect(toLeagueInput('2026-07-01T20:00:00Z')).toBe('2026-07-01T16:00');
    });

    it('crosses the day: UTC midnight is the evening before in league time', () => {
      expect(toLeagueInput('2026-12-01T00:00:00.000Z')).toBe('2026-11-30T19:00');
    });

    it('follows the clocks at a daylight saving boundary (spring forward 2026-03-08, fall back 2026-11-01)', () => {
      expect(toLeagueInput('2026-03-08T06:59:00Z')).toBe('2026-03-08T01:59');
      expect(toLeagueInput('2026-03-08T07:00:00Z')).toBe('2026-03-08T03:00');
      expect(toLeagueInput('2026-11-01T05:30:00Z')).toBe('2026-11-01T01:30');
      expect(toLeagueInput('2026-11-01T06:30:00Z')).toBe('2026-11-01T01:30');
      expect(toLeagueInput('2026-11-01T07:00:00Z')).toBe('2026-11-01T02:00');
    });

    it('refuses what is not a time', () => {
      expect(() => toLeagueInput('soon')).toThrowError(RangeError);
    });
  });

  describe('fromLeagueInput', () => {
    it('reads league time as a UTC instant: five hours ahead in winter, four in summer', () => {
      expect(fromLeagueInput('2026-12-01T15:00')).toBe('2026-12-01T20:00:00.000Z');
      expect(fromLeagueInput('2026-07-01T16:00')).toBe('2026-07-01T20:00:00.000Z');
    });

    it('crosses the day: the evening is the next UTC day', () => {
      expect(fromLeagueInput('2026-11-30T19:00')).toBe('2026-12-01T00:00:00.000Z');
    });

    it('uses the offset in force on the date, either side of a daylight saving boundary', () => {
      expect(fromLeagueInput('2026-03-07T12:00')).toBe('2026-03-07T17:00:00.000Z');
      expect(fromLeagueInput('2026-03-09T12:00')).toBe('2026-03-09T16:00:00.000Z');
      expect(fromLeagueInput('2026-10-31T12:00')).toBe('2026-10-31T16:00:00.000Z');
      expect(fromLeagueInput('2026-11-02T12:00')).toBe('2026-11-02T17:00:00.000Z');
    });

    it('reads a time the clocks skip as an hour later, and a repeated one as its first', () => {
      expect(fromLeagueInput('2026-03-08T02:30')).toBe('2026-03-08T07:30:00.000Z');
      expect(fromLeagueInput('2026-11-01T01:30')).toBe('2026-11-01T05:30:00.000Z');
    });

    it('refuses what is not a time', () => {
      expect(() => fromLeagueInput('')).toThrowError(RangeError);
    });

    it('is the way back from toLeagueInput', () => {
      for (const iso of ['2026-12-01T20:00:00.000Z', '2026-07-01T20:00:00.000Z', '2026-03-08T07:00:00.000Z', '2026-11-01T07:00:00.000Z'])
        expect(fromLeagueInput(toLeagueInput(iso))).toBe(iso);
    });
  });

  describe('formatLeagueTime', () => {
    it('formats in league time, with the zone when asked', () => {
      expect(formatLeagueTime('2026-12-01T00:00:00Z', 'LLL d, y')).toBe('Nov 30, 2026');
      expect(formatLeagueTime('2026-12-01T00:00:00Z', 'LLL d, y, h:mm a ZZZZ')).toBe('Nov 30, 2026, 7:00 PM EST');
      expect(formatLeagueTime('2026-07-01T00:00:00Z', 'h:mm a ZZZZ')).toBe('8:00 PM EDT');
    });

    it('is empty for what is not a time', () => {
      expect(formatLeagueTime('soon', 'LLL d')).toBe('');
    });
  });

  describe('LeagueTimePipe', () => {
    it('formats as formatLeagueTime does', () => {
      expect(new LeagueTimePipe().transform('2026-12-08T00:00:00Z', 'LLL d, y')).toBe('Dec 7, 2026');
    });
  });
});

import { DateTime } from 'luxon';
import type { MatchDto } from './team.store';
import { teamCalendarMatches } from './teamCalendar';

describe('teamCalendarMatches', () => {
  const time = DateTime.fromISO('2026-12-02T19:30:00');
  const match = (overrides: Partial<MatchDto> = {}): MatchDto => ({
    seasonMatchID: 1, scheduledTime: time, bestOf: 3, score: 2, result: 'Won', otherTeamID: 20, otherTeamName: 'Blue Team', otherScore: 1, otherResult: 'Loss',
    playoffs: false, timesRescheduled: 0, ...overrides,
  });

  it('names the opponent and says how it went', () => {
    expect(teamCalendarMatches([match({ playoffs: true, timesRescheduled: 2 })], false)).toEqual([{
      seasonMatchID: 1, time, sides: [{ name: 'vs Blue Team', score: null, won: false }], outcome: 'Won 2–1',
      decided: true, forfeit: false, playoffs: true, timesRescheduled: 2,
    }]);
  });

  it('says a loss, and a forfeit either way without a score', () => {
    const outcomes = teamCalendarMatches([
      match({ score: 0, result: 'Loss', otherScore: 3, otherResult: 'Won' }),
      match({ score: null, result: 'Forfeit', otherScore: null, otherResult: 'Won' }),
      match({ score: null, result: 'Won', otherScore: null, otherResult: 'Forfeit' }),
    ], false).map(m => [m.outcome, m.forfeit]);
    expect(outcomes).toEqual([['Lost 0–3', false], ['Lost', true], ['Won', true]]);
  });

  it('has no outcome before a result, and TBD for an opponent still to come', () => {
    const waiting = match({ score: null, result: null, otherTeamID: null, otherTeamName: null, otherScore: null, otherResult: null });
    const [upcoming] = teamCalendarMatches([waiting], false);
    expect([upcoming.sides[0].name, upcoming.outcome, upcoming.decided]).toEqual(['vs TBD', null, false]);
    expect(teamCalendarMatches([waiting], true)[0].sides[0].name).toBe('vs Unknown team');
  });

  it('leaves out a match without a time, and a BYE', () => {
    expect(teamCalendarMatches([match({ scheduledTime: null }), match({ result: 'Bye', otherResult: null }), match({ otherResult: 'Bye' })], false)).toEqual([]);
  });
});

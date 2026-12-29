import { missingTeam } from '@shared/missingTeam';
import { CalendarMatch, isForfeit } from '../matchCalendar/calendarMonth';
import type { MatchDto } from './team.store';

/** The team's matches with a time as its calendar shows them: who it plays, and how it went. A BYE is never played, so it is left out. */
export function teamCalendarMatches(matches: readonly MatchDto[], archived: boolean): CalendarMatch[] {
  return matches.flatMap(match => match.scheduledTime === null || match.result === 'Bye' || match.otherResult === 'Bye' ? [] : [{
    seasonMatchID: match.seasonMatchID,
    time: match.scheduledTime,
    sides: [{ name: `vs ${match.otherTeamName ?? missingTeam(archived)}`, score: null, won: false }],
    outcome: outcomeOf(match),
    decided: match.result !== null || match.otherResult !== null,
    forfeit: isForfeit(match.result, match.otherResult),
    playoffs: match.playoffs,
    timesRescheduled: match.timesRescheduled,
  }]);
}

/** "Won 2–1", "Lost 0–3"; without the score for one with none (a forfeit), and null until there is a result. */
function outcomeOf(match: MatchDto): string | null {
  if (match.result === null)
    return null;
  const outcome = match.result === 'Won' ? 'Won' : 'Lost';
  return match.score === null || match.otherScore === null ? outcome : `${outcome} ${match.score}–${match.otherScore}`;
}

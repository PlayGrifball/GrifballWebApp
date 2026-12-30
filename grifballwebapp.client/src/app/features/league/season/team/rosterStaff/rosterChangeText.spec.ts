import type { RosterLeave } from '@api/models';
import { rosterChangeText } from './rosterChangeText';

describe('rosterChangeText', () => {
  it('says how a player joined', () => {
    expect(rosterChangeText({ joinedBy: 'AddedByStaff', leftBecause: null })).toBe('joined, added by staff');
    expect(rosterChangeText({ joinedBy: 'Traded', leftBecause: null })).toBe('joined by a trade');
    expect(rosterChangeText({ joinedBy: 'DraftedAfterLeaving', leftBecause: null })).toBe('joined, drafted after leaving a team');
  });

  it('says why a player left, by name for a reason it does not know', () => {
    const reasons: RosterLeave[] = ['Traded', 'QuitSeasonEarly', 'Banned', 'RemovedByStaff'];
    expect(reasons.map(leftBecause => rosterChangeText({ joinedBy: null, leftBecause })))
      .toEqual(['left: traded away', 'left: quit the season early', 'left: banned', 'left: removed by staff']);
    expect(rosterChangeText({ joinedBy: null, leftBecause: 'Moved' as RosterLeave })).toBe('left: Moved');
  });
});

import type { RosterChangeDto, RosterLeave } from '@api/models';

const LEFT: Record<RosterLeave, string> = {
  Traded: 'traded away',
  QuitSeasonEarly: 'quit the season early',
  Banned: 'banned',
  RemovedByStaff: 'removed by staff',
};

/** What a roster change was, without its player and team: "joined, added by staff", "left: banned". */
export function rosterChangeText(change: Pick<RosterChangeDto, 'joinedBy' | 'leftBecause'>): string {
  if (change.leftBecause)
    return `left: ${LEFT[change.leftBecause] ?? change.leftBecause}`;
  if (change.joinedBy === 'DraftedAfterLeaving')
    return 'joined, drafted after leaving a team';
  return change.joinedBy === 'Traded' ? 'joined by a trade' : 'joined, added by staff';
}

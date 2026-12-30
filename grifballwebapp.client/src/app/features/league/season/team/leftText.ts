import type { RosterLeave } from '@api/models';

const LEFT: Record<RosterLeave, string> = {
  Traded: 'Traded',
  QuitSeasonEarly: 'Quit the season early',
  Banned: 'Banned',
  RemovedByStaff: 'Removed by staff',
};

/** Why a player left the team, for everyone: "Traded", "Quit the season early", "Banned", "Removed by staff". */
export function leftText(why: RosterLeave): string {
  return LEFT[why] ?? why;
}

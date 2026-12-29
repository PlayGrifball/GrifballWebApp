/**
 * What a side of a season match without a team is called, as the server calls it (MissingTeam): a BYE; in a season imported
 * from the historical archive, which is over, one its source didn't tell; in one of the app's own, one still to come.
 */
export function missingTeam(imported: boolean, bye = false): string {
  if (bye)
    return 'BYE';
  return imported ? 'Unknown team' : 'TBD';
}

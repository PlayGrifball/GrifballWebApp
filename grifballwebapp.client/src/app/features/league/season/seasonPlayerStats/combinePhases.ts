import type { SeasonPlayerStatDto } from '@api/models';

/** num / den to the given places, halves to even as the server's decimal Math.Round does (exact, on integers). */
export function ratio(num: number, den: number, places: number): number {
  const scale = 10 ** places;
  const scaled = num * scale;
  let whole = Math.floor(scaled / den);
  const twiceRest = 2 * (scaled - whole * den);
  if (twiceRest > den || (twiceRest === den && whole % 2 === 1))
    whole++;
  return whole / scale;
}

/** Null when no row records it, else the total of the rows that do. */
function sumRecorded(rows: SeasonPlayerStatDto[], pick: (p: SeasonPlayerStatDto) => number | null): number | null {
  const recorded = rows.map(pick).filter((v): v is number => v != null);
  return recorded.length ? recorded.reduce((a, b) => a + b, 0) : null;
}

const sum = (rows: SeasonPlayerStatDto[], pick: (p: SeasonPlayerStatDto) => number) => rows.reduce((a, p) => a + pick(p), 0);

type Averages = Pick<SeasonPlayerStatDto, 'battingAverage' | 'scoringAverage' | 'combinedAverage'>;

/**
 * grifball.com's averages of the rows put together: they need betrayals the rows don't carry, so the server counts them
 * for each way the rows are put together, on every row.
 */
type AveragesOf = (rows: SeasonPlayerStatDto[]) => Averages;

/** One player's rows (for one team, or across teams when merged by user) as one line. */
function combine(rows: SeasonPlayerStatDto[], averagesOf: AveragesOf): SeasonPlayerStatDto {
  if (rows.length === 1)
    return rows[0];
  const [first] = rows;
  const primary = rows.find(p => p.teamID != null) ?? first;
  const gamesPlayed = sum(rows, p => p.gamesPlayed);
  const wins = sum(rows, p => p.wins);
  const kills = sum(rows, p => p.kills);
  const deaths = sum(rows, p => p.deaths);
  return {
    ...primary,
    playerSeasonStatID: null,
    isPlayoffs: rows.every(p => p.isPlayoffs),
    isCombined: rows.some(p => p.isCombined) || rows.some(p => p.isPlayoffs !== first.isPlayoffs),
    tradeNote: rows.find(p => p.tradeNote)?.tradeNote ?? null,
    roleNote: rows.find(p => p.roleNote)?.roleNote ?? null,
    gamesPlayed,
    gamesWithStats: sum(rows, p => p.gamesWithStats),
    stopGames: sum(rows, p => p.stopGames),
    wins,
    losses: sum(rows, p => p.losses),
    // As the server's StatMath counts them
    winPercent: gamesPlayed > 0 ? ratio(100 * wins, gamesPlayed, 1) : null,
    kills,
    deaths,
    kdRatio: deaths > 0 ? ratio(kills, deaths, 2) : null,
    kdSpread: kills - deaths,
    goals: sum(rows, p => p.goals),
    assists: sum(rows, p => p.assists),
    carrierKills: sum(rows, p => p.carrierKills),
    sprees: sum(rows, p => p.sprees),
    multiKills: sum(rows, p => p.multiKills),
    exterminations: sum(rows, p => p.exterminations),
    punches: sumRecorded(rows, p => p.punches),
    swordKills: sumRecorded(rows, p => p.swordKills),
    grabs: sumRecorded(rows, p => p.grabs),
    ...averagesOf(rows),
  };
}

/** Ordinal, as the server's ThenBy on the gamertag: the browser's locale does not change the order. */
function compareOrdinal(a: string, b: string): number {
  if (a === b)
    return 0;
  return a < b ? -1 : 1;
}

function groupAndCombine<K>(rows: SeasonPlayerStatDto[], keyOf: (p: SeasonPlayerStatDto) => K, averagesOf: AveragesOf): SeasonPlayerStatDto[] {
  const groups = new Map<K, SeasonPlayerStatDto[]>();
  for (const p of rows) {
    const key = keyOf(p);
    const group = groups.get(key);
    if (group)
      group.push(p);
    else
      groups.set(key, [p]);
  }
  return [...groups.values()].map(group => combine(group, averagesOf))
    .sort((a, b) => b.goals - a.goals || b.kills - a.kills || compareOrdinal(a.gamertag, b.gamertag));
}

/**
 * A player's regular season and playoffs as one line per team they played for, most goals first (then kills, then
 * gamertag), as the server orders a phase.
 */
export function combinePhases(rows: SeasonPlayerStatDto[]): SeasonPlayerStatDto[] {
  return groupAndCombine(rows, p => `${p.userID}-${p.teamID}`, ([first]) => ({
    battingAverage: first.allPhasesBattingAverage,
    scoringAverage: first.allPhasesScoringAverage,
    combinedAverage: first.allPhasesCombinedAverage,
  }));
}

/**
 * Merges a phase's rows by `userID` (combining traded/subbed team stints into one line per player) for season leaderboard cards.
 */
export function combineByUser(rows: SeasonPlayerStatDto[]): SeasonPlayerStatDto[] {
  return groupAndCombine(rows, p => p.userID, ([first, ...rest]) => rest.every(p => p.isPlayoffs === first.isPlayoffs)
    // Every row of one phase: the player's in that phase; else the whole season's
    ? { battingAverage: first.playerPhaseBattingAverage, scoringAverage: first.playerPhaseScoringAverage, combinedAverage: first.playerPhaseCombinedAverage }
    : { battingAverage: first.playerSeasonBattingAverage, scoringAverage: first.playerSeasonScoringAverage, combinedAverage: first.playerSeasonCombinedAverage });
}

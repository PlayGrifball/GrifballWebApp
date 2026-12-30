import type { SeasonPlayerStatDto } from '@api/models';
import { ratio } from './combinePhases';

/**
 * Minimum games required to be ranked on rate metrics (K/D, Win %, per-game rates, Halo 3 averages): of the games the
 * rate is over (games with stats; for Stops / Game the games that record stops; for Win % the games played).
 */
export const MIN_RATE_GAMES = 5;

export type SortDirection = 'asc' | 'desc';
export type StatPhase = 'all' | 'regular' | 'playoffs';

export const STAT_PHASES: { id: StatPhase; title: string }[] = [
  { id: 'all', title: 'All' },
  { id: 'regular', title: 'Regular season' },
  { id: 'playoffs', title: 'Playoffs' },
];

export const hasBallStats = (rows: SeasonPlayerStatDto[]): boolean =>
  rows.some(p => p.punches != null || p.swordKills != null);

export const hasGrabStats = (rows: SeasonPlayerStatDto[]): boolean =>
  rows.some(p => p.grabs != null || p.battingAverage != null || p.scoringAverage != null || p.combinedAverage != null);

export const filterStatsByPhase = (
  rows: SeasonPlayerStatDto[],
  combined: SeasonPlayerStatDto[],
  phase: StatPhase,
): SeasonPlayerStatDto[] =>
  phase === 'all' ? combined : rows.filter(p => p.isPlayoffs === (phase === 'playoffs'));

export const matchesStatQuery = (row: SeasonPlayerStatDto, normalizedQuery: string): boolean =>
  !normalizedQuery
  || row.gamertag.toLowerCase().includes(normalizedQuery)
  || (row.teamName?.toLowerCase().includes(normalizedQuery) ?? false);

export type LeaderboardMetric =
  | 'goals' | 'goalsPerGame'
  | 'kills' | 'killsPerGame'
  | 'deaths' | 'assists' | 'assistsPerGame'
  | 'kdRatio' | 'kdSpread'
  | 'carrierKills' | 'stopsPerGame'
  | 'gamesPlayed' | 'wins' | 'losses' | 'winPercent'
  | 'sprees' | 'multiKills' | 'exterminations'
  | 'punches' | 'swordKills'
  | 'grabs' | 'battingAverage' | 'scoringAverage' | 'combinedAverage';

export type ColumnPreset = 'all' | 'core' | 'scoring' | 'combat' | 'rates';

export type LeaderboardColumnId =
  | 'gamesPlayed' | 'record' | 'winPercent'
  | 'goals' | 'goalsPerGame'
  | 'kills' | 'killsPerGame'
  | 'deaths' | 'assists' | 'assistsPerGame'
  | 'kdRatio' | 'kdSpread'
  | 'carrierKills' | 'stopsPerGame'
  | 'sprees' | 'multiKills' | 'exterminations'
  | 'punches' | 'swordKills'
  | 'grabs' | 'battingAverage' | 'scoringAverage' | 'combinedAverage';

export interface MetricDefinition {
  id: LeaderboardMetric;
  label: string;
  column: LeaderboardColumnId;
  isRate: boolean;
  requiresBall?: boolean;
  requiresGrabs?: boolean;
  /** The games a rate is over, which the minimum counts: the games with stats unless said otherwise. */
  rateGames?: (p: SeasonPlayerStatDto) => number;
  value: (p: SeasonPlayerStatDto) => number | null;
}

export interface PresetDefinition {
  id: ColumnPreset;
  label: string;
  columns: LeaderboardColumnId[];
}

export interface RankedStatRow {
  row: SeasonPlayerStatDto;
  rank: number | null;
  goalsPerGame: number | null;
  killsPerGame: number | null;
  assistsPerGame: number | null;
  stopsPerGame: number | null;
  winPercent: number | null;
  kdRatio: number | null;
  kdSpread: number;
  subLabel: string | null;
}

/** A total per game, over the games it counts: those with a box score, as the server's per-game stats are (games decided by a vote have none). */
const perGame = (total: number, games: number): number | null =>
  games > 0 ? ratio(total, games, 2) : null;

export const winPercentOf = (p: SeasonPlayerStatDto): number | null =>
  p.winPercent ?? (p.gamesPlayed > 0 ? ratio(100 * p.wins, p.gamesPlayed, 1) : null);

export const kdRatioOf = (p: SeasonPlayerStatDto): number | null =>
  p.kdRatio ?? (p.deaths > 0 ? ratio(p.kills, p.deaths, 2) : null);

export const kdSpreadOf = (p: SeasonPlayerStatDto): number =>
  p.kdSpread ?? (p.kills - p.deaths);

export const subLabelOf = (p: SeasonPlayerStatDto): string | null =>
  p.roleNote ?? (p.teamID == null ? 'Sub' : null);

/** The games a metric's rate is over for a row: what the 5-game minimum counts. */
export const rateGamesOf = (def: MetricDefinition, p: SeasonPlayerStatDto): number =>
  def.rateGames ? def.rateGames(p) : p.gamesWithStats;

export const METRICS: MetricDefinition[] = [
  { id: 'goals', label: 'Goals', column: 'goals', isRate: false, value: p => p.goals },
  { id: 'goalsPerGame', label: 'Goals / Game', column: 'goalsPerGame', isRate: true, value: p => perGame(p.goals, p.gamesWithStats) },
  { id: 'kills', label: 'Kills', column: 'kills', isRate: false, value: p => p.kills },
  { id: 'killsPerGame', label: 'Kills / Game', column: 'killsPerGame', isRate: true, value: p => perGame(p.kills, p.gamesWithStats) },
  { id: 'kdRatio', label: 'K/D', column: 'kdRatio', isRate: true, value: kdRatioOf },
  { id: 'kdSpread', label: 'K/D Spread (+/-)', column: 'kdSpread', isRate: false, value: kdSpreadOf },
  // None for a player whose games never recorded carrier stops: not a 0
  { id: 'carrierKills', label: 'Carrier stops', column: 'carrierKills', isRate: false, value: p => p.stopGames > 0 ? p.carrierKills : null },
  { id: 'stopsPerGame', label: 'Stops / Game', column: 'stopsPerGame', isRate: true, rateGames: p => p.stopGames, value: p => perGame(p.carrierKills, p.stopGames) },
  { id: 'assists', label: 'Assists', column: 'assists', isRate: false, value: p => p.assists },
  { id: 'assistsPerGame', label: 'Assists / Game', column: 'assistsPerGame', isRate: true, value: p => perGame(p.assists, p.gamesWithStats) },
  { id: 'deaths', label: 'Deaths', column: 'deaths', isRate: false, value: p => p.deaths },
  { id: 'gamesPlayed', label: 'Games played', column: 'gamesPlayed', isRate: false, value: p => p.gamesPlayed },
  { id: 'wins', label: 'Wins', column: 'record', isRate: false, value: p => p.wins },
  { id: 'losses', label: 'Losses', column: 'record', isRate: false, value: p => p.losses },
  { id: 'winPercent', label: 'Win %', column: 'winPercent', isRate: true, rateGames: p => p.gamesPlayed, value: winPercentOf },
  { id: 'sprees', label: 'Sprees', column: 'sprees', isRate: false, value: p => p.sprees },
  { id: 'multiKills', label: 'MultiKills', column: 'multiKills', isRate: false, value: p => p.multiKills },
  { id: 'exterminations', label: 'Exterminations', column: 'exterminations', isRate: false, value: p => p.exterminations },
  { id: 'punches', label: 'Punches', column: 'punches', isRate: false, requiresBall: true, value: p => p.punches },
  { id: 'swordKills', label: 'Sword kills', column: 'swordKills', isRate: false, requiresBall: true, value: p => p.swordKills },
  { id: 'grabs', label: 'Grabs', column: 'grabs', isRate: false, requiresGrabs: true, value: p => p.grabs },
  { id: 'battingAverage', label: 'Batting avg', column: 'battingAverage', isRate: true, requiresGrabs: true, value: p => p.battingAverage },
  { id: 'scoringAverage', label: 'Scoring avg', column: 'scoringAverage', isRate: true, requiresGrabs: true, value: p => p.scoringAverage },
  { id: 'combinedAverage', label: 'Combined avg', column: 'combinedAverage', isRate: true, requiresGrabs: true, value: p => p.combinedAverage },
];

export const METRIC_MAP = new Map<LeaderboardMetric, MetricDefinition>(METRICS.map(m => [m.id, m]));

/** The 15 primary metrics shown as Season Leaderboard cards (plus conditional ball/grabs cards; omits negative/secondary stats). */
export const CARD_METRICS: MetricDefinition[] = METRICS.filter(m => m.id !== 'deaths' && m.id !== 'losses' && m.id !== 'assistsPerGame');

const METRIC_FORMATTERS: Partial<Record<LeaderboardMetric, (entry: RankedStatRow) => string>> = {
  goalsPerGame: e => e.goalsPerGame != null ? e.goalsPerGame.toFixed(2) : '-',
  killsPerGame: e => e.killsPerGame != null ? e.killsPerGame.toFixed(2) : '-',
  assistsPerGame: e => e.assistsPerGame != null ? e.assistsPerGame.toFixed(2) : '-',
  stopsPerGame: e => e.stopsPerGame != null ? e.stopsPerGame.toFixed(2) : '-',
  winPercent: e => e.winPercent != null ? `${e.winPercent}%` : '-',
  kdRatio: e => e.kdRatio != null ? String(e.kdRatio) : '-',
  kdSpread: e => `${e.kdSpread > 0 ? '+' : ''}${e.kdSpread}`,
};

/** Formats a ranked row's value for a given metric consistently across table cells and leaderboard cards. */
export function formatMetricValue(entry: RankedStatRow, metric: LeaderboardMetric): string {
  const custom = METRIC_FORMATTERS[metric];
  if (custom)
    return custom(entry);
  const val = METRIC_MAP.get(metric)?.value(entry.row);
  return val != null ? String(val) : '-';
}

const ALL_COLUMNS: LeaderboardColumnId[] = [
  'gamesPlayed', 'record', 'winPercent',
  'goals', 'goalsPerGame',
  'kills', 'killsPerGame', 'deaths', 'assists', 'assistsPerGame', 'kdRatio', 'kdSpread',
  'carrierKills', 'stopsPerGame',
  'sprees', 'multiKills', 'exterminations',
  'punches', 'swordKills',
  'grabs', 'battingAverage', 'scoringAverage', 'combinedAverage',
];

export const COLUMN_PRESETS: PresetDefinition[] = [
  { id: 'all', label: 'All stats', columns: ALL_COLUMNS },
  {
    id: 'core',
    label: 'Core',
    columns: ['gamesPlayed', 'record', 'winPercent', 'goals', 'kills', 'deaths', 'kdRatio', 'kdSpread', 'carrierKills', 'punches', 'swordKills', 'grabs', 'battingAverage', 'scoringAverage', 'combinedAverage'],
  },
  {
    id: 'scoring',
    label: 'Scoring & Ball',
    columns: ['gamesPlayed', 'goals', 'goalsPerGame', 'carrierKills', 'stopsPerGame', 'punches', 'swordKills', 'grabs', 'battingAverage', 'scoringAverage', 'combinedAverage'],
  },
  {
    id: 'combat',
    label: 'Combat & Sprees',
    columns: ['gamesPlayed', 'kills', 'killsPerGame', 'deaths', 'assists', 'assistsPerGame', 'kdRatio', 'kdSpread', 'sprees', 'multiKills', 'exterminations'],
  },
  {
    id: 'rates',
    label: 'Per Game & Rates',
    columns: ['gamesPlayed', 'record', 'winPercent', 'goalsPerGame', 'killsPerGame', 'assistsPerGame', 'stopsPerGame', 'kdRatio', 'battingAverage', 'scoringAverage', 'combinedAverage'],
  },
];

export const PREVIEW_COLUMNS = new Set<LeaderboardColumnId>([
  'gamesPlayed', 'record', 'goals', 'kills', 'deaths', 'kdRatio', 'carrierKills',
  'punches', 'swordKills', 'grabs', 'battingAverage', 'scoringAverage', 'combinedAverage',
]);

function compareTieBreak(a: SeasonPlayerStatDto, b: SeasonPlayerStatDto): number {
  if (b.goals !== a.goals) return b.goals - a.goals;
  if (b.kills !== a.kills) return b.kills - a.kills;
  if (a.gamertag === b.gamertag) return 0;
  return a.gamertag < b.gamertag ? -1 : 1;
}

function isQualified(row: SeasonPlayerStatDto, def: MetricDefinition): boolean {
  if (def.value(row) == null) return false;
  return !def.isRate || rateGamesOf(def, row) >= MIN_RATE_GAMES;
}

function assignCompetitionRanks(descending: SeasonPlayerStatDto[], def: MetricDefinition): Map<SeasonPlayerStatDto, number> {
  const ranks = new Map<SeasonPlayerStatDto, number>();
  let currentRank = 1;
  let prevVal: number | null = null;
  for (let i = 0; i < descending.length; i++) {
    const val = def.value(descending[i])!;
    if (i > 0 && val < prevVal!)
      currentRank = i + 1;
    ranks.set(descending[i], currentRank);
    prevVal = val;
  }
  return ranks;
}

function toRankedRow(row: SeasonPlayerStatDto, rank: number | null): RankedStatRow {
  return {
    row,
    rank,
    goalsPerGame: perGame(row.goals, row.gamesWithStats),
    killsPerGame: perGame(row.kills, row.gamesWithStats),
    assistsPerGame: perGame(row.assists, row.gamesWithStats),
    stopsPerGame: perGame(row.carrierKills, row.stopGames),
    winPercent: winPercentOf(row),
    kdRatio: kdRatioOf(row),
    kdSpread: kdSpreadOf(row),
    subLabel: subLabelOf(row),
  };
}

/**
 * Ranks every row in a phase by `metric` (shared competition ranking 1, 1, 3) and orders them according to `direction`.
 * Unqualified rows (null value or `< 5 GP` on a rate stat) always stay at the bottom with `rank = null`.
 */
export function rankSeasonStats(
  rows: SeasonPlayerStatDto[],
  metric: LeaderboardMetric,
  direction: SortDirection = 'desc',
): RankedStatRow[] {
  const def = METRIC_MAP.get(metric) ?? METRICS[0];
  const qualified = rows.filter(r => isQualified(r, def));
  const unqualified = rows.filter(r => !isQualified(r, def));

  const bestFirst = [...qualified].sort((a, b) => (def.value(b)! - def.value(a)!) || compareTieBreak(a, b));
  const ranks = assignCompetitionRanks(bestFirst, def);

  const orderedQualified = direction === 'desc'
    ? bestFirst
    : [...qualified].sort((a, b) => (def.value(a)! - def.value(b)!) || compareTieBreak(a, b));

  const orderedUnqualified = [...unqualified].sort((a, b) => {
    const av = def.value(a);
    const bv = def.value(b);
    if (av != null && bv != null && av !== bv)
      return direction === 'asc' ? av - bv : bv - av;
    if (av != null && bv == null) return -1;
    if (av == null && bv != null) return 1;
    return (b.gamesPlayed - a.gamesPlayed) || compareTieBreak(a, b);
  });

  return [
    ...orderedQualified.map(r => toRankedRow(r, ranks.get(r) ?? null)),
    ...orderedUnqualified.map(r => toRankedRow(r, null)),
  ];
}

/** One team a player played for in a phase, with its notes (traded from, sub). */
export interface TeamStint {
  teamID: number | null;
  teamName: string | null;
  notes: string[];
}

/** A player's teams (in the order of the rows), each with the notes of its own rows: for a row that puts a player's teams together. */
export function teamStintsByUser(rows: readonly SeasonPlayerStatDto[]): Map<number, TeamStint[]> {
  const map = new Map<number, TeamStint[]>();
  for (const row of rows) {
    const stints = map.get(row.userID) ?? [];
    let stint = stints.find(s => s.teamID === row.teamID);
    if (!stint) {
      stint = { teamID: row.teamID, teamName: row.teamName, notes: [] };
      stints.push(stint);
    }
    for (const note of [row.tradeNote, subLabelOf(row)])
      if (note && !stint.notes.includes(note))
        stint.notes.push(note);
    map.set(row.userID, stints);
  }
  return map;
}

import type { Object3D } from 'three';

/**
 * A map's own scoreboard, showing the score of the replay's moment.
 *
 * Exact (the map's file): a Forge map draws a score with objects, the segments of a digit, and one of its script
 * graphs removes them all and spawns again the ones of a team's score, each time a round starts or ends. The render
 * service reads that script and says in the court's file (`environment.scoreboard`), for each team, which objects show
 * each score; a segment's nodes are named after the object's place in the map ("... @2009"). A score the script has
 * no objects for shows none of that team's segments: the script removes them and spawns nothing.
 *
 * So a segment the score does not light is not drawn at all (the game has no such object then), and a lit one is
 * left as the court's file has it, its glow with it.
 *
 * The script reads the score with its "Get Team Score" node (the pin "Total Score") and redraws on "On Round Start"
 * and "On Round End" alone.
 *
 * On purpose not as the game: it stops drawing the segments far off (MEASURED: they are there up to 82 m from the camera and
 * gone from 101 m on, with the board itself still there). Here the score can always be read (the owner, 2026-12-24).
 *
 * So the scores given to `show` are those of the last round's start or end (boardScoreAt in replayFile.ts, which says
 * what of that is inferred).
 */
export interface GameScoreboard {
  teams: { team: number, segments: number[], scores: Record<number, number[]> }[],
}

/** What draws the score: `show` takes each team's score (the first team's first). */
export interface ScoreboardView {
  show(scores: readonly number[]): void,
  /** Whether a part of the court is a segment's (the segment itself or a piece of it). */
  has(part: Object3D): boolean,
  /** The segment a part is of: what is there while the score lights it (its `visible`). */
  segmentOf(part: Object3D): Object3D | undefined,
}

const PLACE = / @(\d+)(?:\.\d+)?$/;

const record = (value: unknown): Record<string, unknown> | null =>
  (typeof value === 'object' && value !== null && !Array.isArray(value) ? value as Record<string, unknown> : null);
const places = (value: unknown): number[] | null =>
  (Array.isArray(value) && value.every(place => Number.isInteger(place) && place >= 0) ? value as number[] : null);

/** The scoreboard of a court's file, or null when the file has none (a court rendered before it did) or it is not one. */
export function readGameScoreboard(environment: unknown): GameScoreboard | null {
  const teams = record(record(environment)?.['scoreboard'])?.['teams'];
  if (!Array.isArray(teams) || teams.length === 0) return null;
  const read: GameScoreboard['teams'] = [];
  for (const entry of teams) {
    const fields = record(entry);
    const segments = places(fields?.['segments']);
    const listed = record(fields?.['scores']);
    const team = fields?.['team'];
    if (!segments || !listed || typeof team !== 'number' || !Number.isInteger(team) || team < 0) return null;
    const scores: Record<number, number[]> = {};
    for (const [score, lit] of Object.entries(listed)) {
      const shown = places(lit);
      if (!shown || !/^\d+$/.test(score)) return null;
      scores[Number(score)] = shown;
    }
    read.push({ team, segments, scores });
  }
  return { teams: read };
}

/** The segments the board lights for the teams' scores (their places in the map), a pure function of the scores. */
export function litSegments(board: GameScoreboard, scores: readonly number[]): Set<number> {
  const lit = new Set<number>();
  for (const { team, scores: shown } of board.teams) for (const place of shown[scores[team] ?? 0] ?? []) lit.add(place);
  return lit;
}

/** The place in the map a court node is named after, or null for a node that is not named after one. */
export function placeOf(node: Object3D): number | null {
  // three.js's loader strips a name's dots: the name as the file has it is kept beside it
  const kept: unknown = node.userData['name'];
  const found = PLACE.exec(typeof kept === 'string' ? kept : node.name);
  return found ? Number(found[1]) : null;
}

/**
 * The court's scoreboard, ready to show a score: null when the court's file has none, or none of its segments is in
 * the court (which is then left as it is).
 */
export function gameScoreboard(court: Object3D, environment: unknown): ScoreboardView | null {
  const board = readGameScoreboard(environment);
  if (!board) return null;
  const wanted = new Set(board.teams.flatMap(team => team.segments));
  const segments: { place: number, node: Object3D }[] = [];
  const parts = new Map<Object3D, Object3D>();
  court.traverse(node => {
    const place = placeOf(node);
    if (place === null || !wanted.has(place)) return;
    segments.push({ place, node });
    node.traverse(part => parts.set(part, node));
  });
  if (segments.length === 0) return null;
  return {
    show(scores) {
      const lit = litSegments(board, scores);
      for (const { place, node } of segments) node.visible = lit.has(place);
    },
    has: part => parts.has(part),
    segmentOf: part => parts.get(part),
  };
}

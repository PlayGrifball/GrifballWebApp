/**
 * A match's replay file (GET /api/matches/{matchID}/replay), as the film decoder writes it, and what a viewer asks of
 * it: who is where at a moment, who has the ball, and the score. Times are ticks (60 a second from the film's first
 * frame), positions feet (x and y the ground, z up), angles radians from +x toward +y.
 */

/** The replay format this viewer reads. */
export const replayFormat = 1;

/** The replay file's JSON. Columns of a life hold a first value and then changes (t, x, y, z) or each value (yaw, pitch). */
export interface ReplayFile {
  format: number,
  film: { tick_rate: number, end: number, match_start?: number, variant?: string },
  map: { asset_id?: string, version_id?: string, level?: string, coordinates?: string },
  units: { position: number, angle: number },
  /** [min x, min y, min z, max x, max y, max z], in feet. */
  bounds: number[],
  players: ReplayFilePlayer[],
  lives: ReplayFileLife[],
  kills: ReplayKill[],
  actions: { jump: number[][], melee: number[][], thrust: number[][], sprint: number[][] },
  weapons: { tick: number, player: number, weapon?: string }[],
  ball: { carries: number[][], loose: { from: number, to?: number, at: number[] }[] },
  score: { teams: number[][], rounds: number[] },
}

export interface ReplayFilePlayer {
  id: number,
  xuid?: string,
  name?: string,
  team?: number,
  bot?: boolean,
}

export interface ReplayFileLife {
  player: number,
  death?: number,
  t: number[],
  x: number[],
  y: number[],
  z?: number[],
  yaw?: number[],
  pitch?: number[],
  vitals?: number[][],
}

export interface ReplayKill {
  tick: number,
  victim: number,
  killer?: number,
  assist?: number,
  cause?: string,
  weapon?: string,
  at?: number[],
  suicide?: boolean,
  betrayal?: boolean,
  unscored?: boolean,
}

/** The court a match was played on, read from its map's own file (the match's details carry it): in feet, as a replay. */
export interface ReplayCourt {
  /** Each team's goal: the plate at its own end, where the other team scores. */
  goals: { team: number, x: number, y: number, z: number, radius: number }[],
  /** Where the ball starts. */
  ball: { x: number, y: number, z: number } | null,
  spawns: { team: number, x: number, y: number, z: number, initial: boolean }[],
}

/** A life ready to read: its samples' ticks and positions in feet, its aim in radians. */
export interface ReplayLife {
  player: number,
  /** The tick the player died on; undefined when the life ran to the film's end. */
  death?: number,
  t: Float64Array,
  x: Float64Array,
  y: Float64Array,
  /** Null when the film has no heights for the life. */
  z: Float64Array | null,
  /** Null when the film has no aim for the life. */
  yaw: Float64Array | null,
  /** How far up (or, negative, down) they aim; null when the film has none for the life. */
  pitch: Float64Array | null,
  /** How far along the ground the player has gone by each sample, in feet. */
  walked: Float64Array,
}

export interface ReplayPlayer {
  id: number,
  name: string,
  /** 0 or 1; null for someone on no team (a spectator). */
  team: number | null,
  xuid: string | null,
  /** The player's lives, in order. */
  lives: ReplayLife[],
}

/** A replay ready to draw. */
export interface Replay {
  /** Ticks a second. */
  tickRate: number,
  /** The tick the match starts on (after the intro), and the film's last. */
  start: number,
  end: number,
  /** The box every position lies in, in feet. */
  bounds: { minX: number, minY: number, maxX: number, maxY: number },
  /** The height of the court's floor, in feet: the lowest anyone stands. */
  floor: number,
  /** The players who were on a team, by team then name. */
  players: ReplayPlayer[],
  kills: ReplayKill[],
  /** Who had the ball: the player, and the first and last tick. */
  carries: { player: number, from: number, to: number }[],
  /** The ball lying on the court. */
  loose: { from: number, to: number, x: number, y: number }[],
  /** Each swing of a hammer (a melee): the tick and who swung, in tick order. */
  swings: ReplayAction[],
  /** Each jump and each thrust, the same way. */
  jumps: ReplayAction[],
  thrusts: ReplayAction[],
  /** The weapon each player has out, from a tick on (null: empty hands), in tick order. */
  weapons: { tick: number, player: number, weapon: string | null }[],
  /** Each team's score where it changes, in tick order. */
  scores: { tick: number, team: number, score: number }[],
  /** The level the map is built on, when the film names it. */
  level: string | null,
  /** The team whose end is the low-x one (the left of the court as drawn): where its players first stand. Null when the film doesn't tell. */
  lowEnd: number | null,
}

/** Something a player did at a tick. */
export interface ReplayAction { tick: number, player: number }

/** Where a player is at a moment. */
export interface PlayerMoment {
  player: ReplayPlayer,
  x: number,
  y: number,
  z: number | null,
  /** Which way they aim; null when the film doesn't say. */
  yaw: number | null,
  /** How far up (negative: down) they aim, in radians; null when the film doesn't say. */
  pitch: number | null,
  /** Which way they are moving, as an angle like the aim's; null when they stand still. */
  heading: number | null,
  hasBall: boolean,
  /** How far along the ground they have gone this life, in feet, and how fast they are going, in feet a second. */
  walked: number,
  speed: number,
  /** Seconds since they last swung their hammer, jumped and thrust, while each is under three seconds; null otherwise. */
  swing: number | null,
  jump: number | null,
  thrust: number | null,
  /** The weapon they have out; null for empty hands or when the film doesn't say. */
  weapon: string | null,
  /** Seconds into the film. */
  seconds: number,
}

function sums(column: number[], unit = 1): Float64Array {
  const out = new Float64Array(column.length);
  let value = 0;
  for (let i = 0; i < column.length; i++) {
    value += column[i];
    out[i] = value * unit;
  }
  return out;
}

/** A file's [tick, player, …] rows as actions, in tick order. */
function actions(rows: number[][]): ReplayAction[] {
  return rows.map(([tick, player]) => ({ tick, player })).sort((a, b) => a.tick - b.tick);
}

/** How far a path has gone by each of its points. */
function walked(x: Float64Array, y: Float64Array): Float64Array {
  const out = new Float64Array(x.length);
  for (let i = 1; i < x.length; i++)
    out[i] = out[i - 1] + Math.hypot(x[i] - x[i - 1], y[i] - y[i - 1]);
  return out;
}

function scaled(column: number[], unit: number): Float64Array {
  return Float64Array.from(column, v => v * unit);
}

/** Whether a column has a value for every sample of a life. */
function whole(column: number[] | undefined, samples: number): column is number[] {
  return column?.length === samples && samples > 0;
}

/**
 * The replay a file holds, ready to draw. Throws for a file in a format this viewer doesn't read (a newer decoder's:
 * the page is older than the file).
 */
export function readReplay(file: ReplayFile): Replay {
  if (file.format !== replayFormat)
    throw new Error(`Replay format ${file.format} is not one this page reads`);

  const position = file.units.position;
  const players = new Map<number, ReplayPlayer>();
  for (const p of file.players) {
    if (p.team === undefined) continue;
    players.set(p.id, { id: p.id, name: p.name ?? `Player ${p.id + 1}`, team: p.team, xuid: p.xuid ?? null, lives: [] });
  }
  for (const life of file.lives) {
    const player = players.get(life.player);
    if (!player || life.t.length < 2) continue;
    const samples = life.t.length;
    const [x, y] = [sums(life.x, position), sums(life.y, position)];
    player.lives.push({
      player: life.player,
      death: life.death,
      t: sums(life.t),
      x,
      y,
      walked: walked(x, y),
      z: whole(life.z, samples) ? sums(life.z, position) : null,
      yaw: whole(life.yaw, samples) ? scaled(life.yaw, file.units.angle) : null,
      pitch: whole(life.pitch, samples) ? scaled(life.pitch, file.units.angle) : null,
    });
  }
  for (const player of players.values())
    player.lives.sort((a, b) => a.t[0] - b.t[0]);

  const [minX, minY, floor, maxX, maxY] = file.bounds;
  const sorted = [...players.values()].sort((a, b) => (a.team ?? 9) - (b.team ?? 9) || a.name.localeCompare(b.name));
  return {
    tickRate: file.film.tick_rate,
    start: file.film.match_start ?? 0,
    end: file.film.end,
    bounds: { minX, minY, maxX, maxY },
    floor,
    players: sorted,
    kills: file.kills,
    carries: file.ball.carries.map(([player, from, to]) => ({ player, from, to })),
    loose: file.ball.loose.map(l => ({ from: l.from, to: l.to ?? file.film.end, x: l.at[0], y: l.at[1] })),
    swings: actions(file.actions.melee),
    jumps: actions(file.actions.jump),
    thrusts: actions(file.actions.thrust),
    weapons: file.weapons.map(w => ({ tick: w.tick, player: w.player, weapon: w.weapon ?? null })).sort((a, b) => a.tick - b.tick),
    scores: file.score.teams.map(([tick, team, score]) => ({ tick, team, score })).sort((a, b) => a.tick - b.tick),
    level: file.map.level ?? null,
    lowEnd: lowEnd(sorted),
  };
}

/** The team that starts at the low-x end: the one whose players' first positions are, on average, further that way. */
function lowEnd(players: ReplayPlayer[]): number | null {
  const start = (team: number) => {
    const first = players.filter(p => p.team === team && p.lives.length > 0).map(p => p.lives[0].x[0]);
    return first.length > 0 ? first.reduce((sum, x) => sum + x, 0) / first.length : null;
  };
  const [first, second] = [start(0), start(1)];
  if (first === null || second === null || first === second) return null;
  return first < second ? 0 : 1;
}

/** The last index of `ticks` at or before `tick`, which is not before the first of them. */
function indexAt(ticks: Float64Array, tick: number): number {
  let low = 0;
  let high = ticks.length - 1;
  while (low < high) {
    const mid = (low + high + 1) >> 1;
    if (ticks[mid] <= tick) low = mid;
    else high = mid - 1;
  }
  return low;
}

/** The life a player is living at a tick; null between lives. */
export function lifeAt(player: ReplayPlayer, tick: number): ReplayLife | null {
  for (const life of player.lives) {
    const first = life.t[0];
    const last = life.t[life.t.length - 1];
    if (tick < first) return null;
    if (tick <= last) return life;
  }
  return null;
}

/** An angle between two, a fraction of the way along the shorter turn. */
function turn(from: number, to: number, fraction: number): number {
  let delta = (to - from) % (2 * Math.PI);
  if (delta > Math.PI) delta -= 2 * Math.PI;
  if (delta < -Math.PI) delta += 2 * Math.PI;
  return from + delta * fraction;
}

/** Slower than this many feet a second, a player is standing: the way they drift is not a heading. */
const movingSpeed = 3;

/** Where everyone alive is at a tick: between two samples, a straight line from one to the next. */
export function momentsAt(replay: Replay, tick: number): PlayerMoment[] {
  const carrier = carrierAt(replay, tick);
  const out: PlayerMoment[] = [];
  for (const player of replay.players) {
    const life = lifeAt(player, tick);
    if (!life) continue;
    const i = indexAt(life.t, tick);
    const next = Math.min(i + 1, life.t.length - 1);
    const span = life.t[next] - life.t[i];
    const fraction = span > 0 ? (tick - life.t[i]) / span : 0;
    const between = (column: Float64Array) => column[i] + (column[next] - column[i]) * fraction;
    const [alongX, alongY] = [life.x[next] - life.x[i], life.y[next] - life.y[i]];
    const speed = span > 0 ? Math.hypot(alongX, alongY) / span * replay.tickRate : 0;
    const moving = speed >= movingSpeed;
    out.push({
      player,
      x: between(life.x),
      y: between(life.y),
      z: life.z ? between(life.z) : null,
      yaw: life.yaw ? turn(life.yaw[i], life.yaw[next], fraction) : null,
      pitch: life.pitch ? between(life.pitch) : null,
      heading: moving ? Math.atan2(alongY, alongX) : null,
      hasBall: carrier === player.id,
      walked: between(life.walked),
      speed,
      swing: swingAt(replay, player.id, tick),
      jump: sinceAction(replay.jumps, replay.tickRate, player.id, tick),
      thrust: sinceAction(replay.thrusts, replay.tickRate, player.id, tick),
      weapon: weaponAt(replay, player.id, tick),
      seconds: tick / replay.tickRate,
    });
  }
  return out;
}

/** How long after a swing, a jump and a thrust each still counts as "lately", in seconds. */
const actionWindow = 3;

/** Seconds since a player's last of these actions (in tick order) at a tick, while under the window; null otherwise. */
function sinceAction(actions: readonly ReplayAction[], tickRate: number, player: number, tick: number): number | null {
  const from = tick - actionWindow * tickRate;
  // Back from the last at or before this tick
  let low = 0;
  let high = actions.length;
  while (low < high) {
    const mid = (low + high) >> 1;
    if (actions[mid].tick <= tick) low = mid + 1;
    else high = mid;
  }
  for (let i = low - 1; i >= 0 && actions[i].tick > from; i--)
    if (actions[i].player === player) return (tick - actions[i].tick) / tickRate;
  return null;
}

/** Seconds since a player last swung, at a tick, while under three seconds; null otherwise. */
export function swingAt(replay: Replay, player: number, tick: number): number | null {
  return sinceAction(replay.swings, replay.tickRate, player, tick);
}

/** The weapon a player has out at a tick: its name, or null for empty hands or when the film doesn't say. */
export function weaponAt(replay: Replay, player: number, tick: number): string | null {
  let weapon: string | null = null;
  for (const change of replay.weapons) {
    if (change.tick > tick) break;
    if (change.player === player) weapon = change.weapon;
  }
  return weapon;
}

/** Who has the ball at a tick: their player ID, or null. */
export function carrierAt(replay: Replay, tick: number): number | null {
  return replay.carries.find(c => c.from <= tick && tick <= c.to)?.player ?? null;
}

/** Where the ball lies at a tick, when nobody has it; null when someone does, or the film doesn't say. */
export function looseBallAt(replay: Replay, tick: number): { x: number, y: number } | null {
  const loose = replay.loose.find(l => l.from <= tick && tick < l.to);
  return loose ? { x: loose.x, y: loose.y } : null;
}

/** A team's score at a tick. */
export function scoreAt(replay: Replay, team: number, tick: number): number {
  let score = 0;
  for (const change of replay.scores) {
    if (change.tick > tick) break;
    if (change.team === team) score = change.score;
  }
  return score;
}

/** The kills of the `seconds` before a tick, newest first. */
export function recentKills(replay: Replay, tick: number, seconds: number): ReplayKill[] {
  const from = tick - seconds * replay.tickRate;
  return replay.kills.filter(k => k.tick <= tick && k.tick > from).reverse();
}

/** Seconds into the match at a tick, as m:ss (0:00 during the intro). */
export function clock(replay: Replay, tick: number): string {
  const seconds = Math.max(0, Math.floor((tick - replay.start) / replay.tickRate));
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
}

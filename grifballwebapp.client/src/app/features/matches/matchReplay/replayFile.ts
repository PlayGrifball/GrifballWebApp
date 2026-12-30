/**
 * A match's replay file (GET /api/matches/{matchID}/replay), as the film decoder writes it, and what a viewer asks of
 * it: who is where at a moment, who has the ball, and the score. Times are ticks (60 a second from the film's first
 * frame), positions feet (x and y the ground, z up), angles radians from +x toward +y.
 */
import { ballAt, BallPlace, LooseBall, LooseBallFile, readLooseBall } from './replayBall';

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
  /** `strikes`: [tick, player, feet a second], each time a flying ball was struck with a hammer and how fast it flew until then; not in a file an older decoder wrote. */
  ball: { carries: number[][], loose: LooseBallFile[], strikes?: number[][] },
  score: { teams: number[][], rounds: number[] },
  /** [tick, player, medal], the medal by its place in the game's own list; not in a file an older decoder wrote. */
  medals?: number[][],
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
  /** How far the player is from where they stand, by each sample, in feet: 0 on any floor, more through a jump or a fall. */
  above: Float64Array,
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
  /** The height of the court's floor, in feet: the height the players stand at most (the film's lowest when it has no heights). */
  floor: number,
  /** The players who were on a team, by team then name. */
  players: ReplayPlayer[],
  kills: ReplayKill[],
  /** Who had the ball: the player, and the first and last tick. */
  carries: { player: number, from: number, to: number }[],
  /** The ball while nobody has it. */
  loose: LooseBall[],
  /** Each time a flying ball was struck out of the air with a hammer, in tick order, and how fast it flew until then, in feet a second. */
  strikes: (ReplayAction & { speed: number })[],
  /** Each swing of a hammer (a melee): the tick and who swung, in tick order. */
  swings: ReplayAction[],
  /** Each jump and each thrust, the same way. */
  jumps: ReplayAction[],
  thrusts: ReplayAction[],
  /** Each medal earned, in tick order: which, by its place in the game's own list (0 is Double Kill). Empty when the file tells of none. */
  medals: (ReplayAction & { medal: number })[],
  /** Whether its weapons are Grifball's (isGrifball): then whoever lives and has not the ball holds the hammer or the sword, always. */
  grifball: boolean,
  /** The weapon each player has out, from a tick on (null: empty hands), in tick order. */
  weapons: { tick: number, player: number, weapon: string | null }[],
  /** Each team's score where it changes, in tick order. */
  scores: { tick: number, team: number, score: number }[],
  /** The tick each round after the first starts, in order: empty when the film gives none. */
  rounds: number[],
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
  /** Which way they are going however slowly, as an angle like the aim's; null only when they do not move at all. */
  course: number | null,
  /** How far they are from where they stand, in feet: 0 on any floor (the court's, a raised part's, a pit's), more in the air. */
  height: number,
  /** The life they are living, and how far into its samples this moment is (a whole number on a sample). */
  life: ReplayLife,
  sample: number,
  hasBall: boolean,
  /** How far along the ground they have gone this life, in feet, and how fast they are going, in feet a second. */
  walked: number,
  speed: number,
  /** Seconds since they last swung their hammer, jumped and thrust, while each is under three seconds; null otherwise. */
  swing: number | null,
  jump: number | null,
  thrust: number | null,
  /** Their last swing, when `swing` tells of one: the seconds since, and how high they were (as `height`) and how fast they went as they swung. */
  swung: { since: number, height: number, speed: number } | null,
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

/** Heights within this many feet of each other are one level. */
const levelWithin = 0.075;
/** A level kept for this many ticks is stood on: the top of a jump is passed sooner. */
const stoodTicks = 20;

/**
 * The level a player stands on at each sample of a life; NaN where they are not standing (rising or falling). Every
 * level stood on is added to `stood`, by its height to a tenth of a foot, with the ticks spent on it.
 */
function levels(t: Float64Array, z: Float64Array, stood: Map<number, number>): Float64Array {
  const level = new Float64Array(z.length).fill(Number.NaN);
  let start = 0;
  for (let i = 1; i <= z.length; i++) {
    if (i < z.length && Math.abs(z[i] - z[start]) <= levelWithin) continue;
    // A height is kept until the next sample says otherwise
    const ticks = t[Math.min(i, z.length - 1)] - t[start];
    if (ticks >= stoodTicks) {
      level.fill(z[start], start, i);
      const height = Math.round(z[start] * 10) / 10;
      stood.set(height, (stood.get(height) ?? 0) + ticks);
    }
    start = i;
  }
  return level;
}

/**
 * How far a player is from where they stand at each sample of a life: from the level they last stood on or the one
 * they stand on next, whichever is nearer (so a jump onto a raised part, or a drop from one, ends on its feet). The
 * film's lowest point tells nothing of this: one player in a pit would put everyone else in the air.
 */
function above(z: Float64Array, level: Float64Array): Float64Array {
  const out = new Float64Array(z.length);
  // A life never stood still in is measured from its own lowest point
  let before = level.find(l => !Number.isNaN(l)) ?? z.reduce((low, value) => Math.min(low, value), Infinity);
  const last = new Float64Array(z.length);
  for (let i = 0; i < z.length; i++) {
    if (!Number.isNaN(level[i])) before = level[i];
    last[i] = before;
  }
  let next = before;
  for (let i = z.length - 1; i >= 0; i--) {
    if (!Number.isNaN(level[i])) next = level[i];
    out[i] = Math.min(Math.abs(z[i] - last[i]), Math.abs(z[i] - next));
  }
  return out;
}

function scaled(column: number[], unit: number): Float64Array {
  return Float64Array.from(column, v => v * unit);
}

/** Whether a column has a value for every sample of a life. */
function whole(column: number[] | undefined, samples: number): column is number[] {
  return column?.length === samples && samples > 0;
}

/** Seconds into a match within which its players come onto the court: the film has each from some ticks after its start. */
const comeWithin = 2;

/** A life that begins just after the match does, begun with it: they stand where they come in, or the court would be empty until it is played. */
function fromTheStart(life: ReplayFileLife, start: number, tickRate: number): ReplayFileLife {
  const wait = life.t[0] - start;
  if (wait <= 0 || wait > comeWithin * tickRate) return life;
  const still = (steps: number[]) => [steps[0], 0, ...steps.slice(1)], held = (values?: number[]) => (values?.length ? [values[0], ...values] : values);
  return { ...life, t: [start, wait, ...life.t.slice(1)], x: still(life.x), y: still(life.y), z: life.z?.length ? still(life.z) : life.z, yaw: held(life.yaw), pitch: held(life.pitch) };
}

/** A life of the file ready to read; the levels stood on in it are added to `stood` (see `levels`). */
function readLife(life: ReplayFileLife, units: ReplayFile['units'], stood: Map<number, number>): ReplayLife {
  const samples = life.t.length;
  const [t, x, y] = [sums(life.t), sums(life.x, units.position), sums(life.y, units.position)];
  const z = whole(life.z, samples) ? sums(life.z, units.position) : null;
  return {
    player: life.player,
    death: life.death,
    t,
    x,
    y,
    walked: walked(x, y),
    above: z ? above(z, levels(t, z, stood)) : new Float64Array(samples),
    z,
    yaw: whole(life.yaw, samples) ? scaled(life.yaw, units.angle) : null,
    pitch: whole(life.pitch, samples) ? scaled(life.pitch, units.angle) : null,
  };
}

export const hammer = 'Gravity Hammer';

/** Whether a name in the film is one of the three things held in Grifball. */
export const isGrifballs = (weapon: string | undefined): boolean => weapon === hammer || weapon === 'Energy Sword' || weapon === 'Generic Ball';

/**
 * Whether a film is of Grifball, by what its players hold: Grifball's weapons at least as often as all others. There,
 * whoever lives holds the hammer, the sword or the ball (the game's rule), but the film sometimes names a rifle nobody has
 * there, or nothing at all. INFERRED: it is the hammer then. In the match looked at, the kills made under the rifle's name
 * were the hammer's by their own record, or came by the slam's cause ("world"), which no sword's did; and nothing is named
 * mostly in the first seconds of a life that goes on with the hammer. Any other match keeps what its film says.
 */
function isGrifball(file: ReplayFile): boolean {
  const named = file.weapons.filter(w => w.weapon !== undefined);
  return named.filter(w => isGrifballs(w.weapon)).length * 2 >= named.length;
}

/**
 * The replay a file holds, ready to draw. Throws for a file in a format this viewer doesn't read (a newer decoder's:
 * the page is older than the file).
 */
export function readReplay(file: ReplayFile): Replay {
  if (file.format !== replayFormat)
    throw new Error(`Replay format ${file.format} is not one this page reads`);

  const start = file.film.match_start ?? 0;
  const players = new Map<number, ReplayPlayer>();
  const stood = new Map<number, number>();
  for (const p of file.players) {
    if (p.team === undefined) continue;
    players.set(p.id, { id: p.id, name: p.name ?? `Player ${p.id + 1}`, team: p.team, xuid: p.xuid ?? null, lives: [] });
  }
  for (const life of file.lives) {
    const player = players.get(life.player);
    if (!player || life.t.length < 2) continue;
    player.lives.push(readLife(fromTheStart(life, start, file.film.tick_rate), file.units, stood));
  }
  for (const player of players.values())
    player.lives.sort((a, b) => a.t[0] - b.t[0]);

  const grifball = isGrifball(file);
  const [minX, minY, lowest, maxX, maxY] = file.bounds;
  // The floor is where the players stand most, not the lowest anyone ever was: one fall off the court is not its floor
  const floor = [...stood].reduce((most, level) => level[1] > most[1] ? level : most, [lowest, 0])[0];
  const sorted = [...players.values()].sort((a, b) => (a.team ?? 9) - (b.team ?? 9) || a.name.localeCompare(b.name));
  return {
    tickRate: file.film.tick_rate,
    start,
    end: file.film.end,
    bounds: { minX, minY, maxX, maxY },
    floor,
    players: sorted,
    kills: file.kills,
    carries: file.ball.carries.map(([player, from, to]) => ({ player, from, to })),
    loose: file.ball.loose.map(l => readLooseBall(l, file.film.end, file.units.position)),
    strikes: (file.ball.strikes ?? []).map(([tick, player, speed]) => ({ tick, player, speed })).sort((a, b) => a.tick - b.tick),
    swings: actions(file.actions.melee),
    jumps: actions(file.actions.jump),
    thrusts: actions(file.actions.thrust),
    medals: (file.medals ?? []).map(([tick, player, medal]) => ({ tick, player, medal })).sort((a, b) => a.tick - b.tick),
    grifball,
    weapons: file.weapons.map(w => ({ tick: w.tick, player: w.player, weapon: grifball && !isGrifballs(w.weapon) ? hammer : w.weapon ?? null })).sort((a, b) => a.tick - b.tick),
    scores: file.score.teams.map(([tick, team, score]) => ({ tick, team, score })).sort((a, b) => a.tick - b.tick),
    rounds: [...file.score.rounds].sort((a, b) => a - b),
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

/** Where a tick falls in a life (clamped to it): between which two samples, how far from the first, and how they move there. */
function placeIn(life: ReplayLife, tick: number, tickRate: number) {
  const i = indexAt(life.t, tick);
  const next = Math.min(i + 1, life.t.length - 1);
  const span = life.t[next] - life.t[i];
  const fraction = span > 0 ? Math.max(0, tick - life.t[i]) / span : 0;
  const [alongX, alongY] = [life.x[next] - life.x[i], life.y[next] - life.y[i]];
  const gone = Math.hypot(alongX, alongY);
  return {
    i, next, fraction,
    speed: span > 0 ? gone / span * tickRate : 0,
    course: span > 0 && gone > 0 ? Math.atan2(alongY, alongX) : null,
    between: (column: Float64Array) => column[i] + (column[next] - column[i]) * fraction,
  };
}

/** What a player was doing as they swung, `since` seconds before a tick: a swing's clip is chosen by that, not by what they have done since. */
function swungAt(life: ReplayLife, tick: number, since: number, tickRate: number): NonNullable<PlayerMoment['swung']> {
  const then = placeIn(life, tick - since * tickRate, tickRate);
  return { since, height: then.between(life.above), speed: then.speed };
}

/** Where everyone alive is at a tick: between two samples, a straight line from one to the next. */
export function momentsAt(replay: Replay, tick: number): PlayerMoment[] {
  const carrier = carrierAt(replay, tick);
  const out: PlayerMoment[] = [];
  for (const player of replay.players) {
    const life = lifeAt(player, tick);
    if (!life) continue;
    const { i, next, fraction, speed, course, between } = placeIn(life, tick, replay.tickRate);
    const swing = swingAt(replay, player.id, tick);
    out.push({
      player,
      x: between(life.x),
      y: between(life.y),
      z: life.z ? between(life.z) : null,
      yaw: life.yaw ? turn(life.yaw[i], life.yaw[next], fraction) : null,
      pitch: life.pitch ? between(life.pitch) : null,
      heading: speed >= movingSpeed ? course : null,
      course,
      height: between(life.above),
      life,
      sample: i + fraction,
      hasBall: carrier === player.id,
      walked: between(life.walked),
      speed,
      swing,
      swung: swing === null ? null : swungAt(life, tick, swing, replay.tickRate),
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

/** The weapon a player has out at a tick: its name, or null for empty hands or when the film doesn't say (in Grifball, never: isGrifball). */
export function weaponAt(replay: Replay, player: number, tick: number): string | null {
  let weapon = replay.grifball ? hammer : null;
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

/** Where the ball is at a tick, when nobody has it; null when someone does, or the film doesn't say. */
export function looseBallAt(replay: Replay, tick: number): BallPlace | null {
  const loose = replay.loose.find(l => l.from <= tick && tick < l.to);
  return loose ? ballAt(loose, tick) : null;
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

/**
 * A team's score on the map's own scoreboard at a tick: the score as of the last round's start or end at or before it,
 * since the map's script redraws the board at those alone (gameScoreboard.ts). It depends on the tick and nothing
 * shown before, so the board is the same whichever way the replay is moved.
 *
 * The film gives the later rounds' starts, not a round's end. INFERRED: a round ends at the last score before the next
 * one starts (or before the film's end). In the 27 replays looked at, 157 of the 158 scores with a round after them have
 * its start 8 seconds later (475 to 505 ticks), the pause after a goal, and no round had two scores.
 * A film with no round starts at all has no boundaries to go by: the board then follows each change of the score.
 */
export function boardScoreAt(replay: Replay, team: number, tick: number): number {
  if (replay.rounds.length === 0) return scoreAt(replay, team, tick);
  let redrawn = -Infinity;
  for (const next of [...replay.rounds, Infinity]) {
    const end = replay.scores.filter(change => change.tick < next).at(-1)?.tick ?? -Infinity;
    if (end <= tick) redrawn = Math.max(redrawn, end);
    if (next <= tick) redrawn = Math.max(redrawn, next);
  }
  return scoreAt(replay, team, redrawn);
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

import { GameFunction, gameFunction, hash } from './gameBeams';

type Triple = [number, number, number];

/**
 * A goal's sparks: the small hot ones that fly out and bounce, and the embers that drift up after them (effe 1192997229's particle generators,
 * efge -2013405311 and -402289237). Each is moved step by step, as the game's own compute shader moves them.
 *
 * EXACT (shdv 1078549703's shaders with the two generators' settings): the shell they start on, their speed and spread, what is random about each, the
 * swirl (its simplex noise, number for number), gravity, the air's drag by the square of their speed, the still air's hold on them, the bounce, how
 * they stretch with speed, their size and fading by age. Of the game's own it leaves out: the depth picture it finds the ground by (here the floor
 * the plate lies in), and any wind.
 */
export interface GoalSparks {
  name: string;
  /** Whether they face the way the explosion's particles do, or the marker's own. */
  turned: boolean;
  /** How many at once at the start, a second after that, and at most. */
  count: number;
  rate: number;
  most: number;
  radius: number;
  /** Their way before the shell's own is added, how much of it is random, and what it is multiplied by (units a second). */
  starts: Triple;
  varies: Triple;
  speed: number;
  /** One over the speed they are stretched most at. */
  fastest: number;
  lifetime: number;
  lifetimeVaries: number;
  size: number;
  sizeVaries: number;
  intensity: number;
  exposureAmount: number;
  near: [number, number] | null;
  far: [number, number];
  overall: SparkFunction;
  scaleX: SparkFunction;
  scaleY: SparkFunction;
  noise: { scale: number, radius: number, seed: number, strength: SparkFunction };
  gravity: number;
  air: number;
  wind: number;
  bounce: number;
  bounceAfter: number;
  cameraRange: [number, number] | null;
  pictures: { base: string, alpha: string };
}
/** A curve by the spark's age, its speed or the camera's distance. */
type SparkFunction = Omit<GameFunction, 'of'> & { of: 'age' | 'speed' | 'camera' };

/** One spark: where it is and goes (the explosion's own axes, units), how old, how long it lasts. */
export interface Spark { at: Triple, drift: Triple, going: Triple, since: number, lifetime: number, size: number, bounces: number }

const valueOf = (f: SparkFunction, x: number): number => gameFunction({ ...f, of: 'age' }, { age: x, system: 0, random: 0 });
const mod289 = (x: number): number => x - Math.floor(x * 0.003460208) * 289;
const permuted = (x: number): number => mod289((x * 34 + 1) * x);

/** The slope of the game's simplex noise at a point: which way it swirls there. */
export function swirl(x: number, y: number, z: number): Triple {
  const skew = (x + y + z) / 3, i = Math.floor(x + skew), j = Math.floor(y + skew), k = Math.floor(z + skew);
  const back = (i + j + k) / 6;
  const from: Triple = [x - i + back, y - j + back, z - k + back];
  const near = mod289(i), up = mod289(j), deep = mod289(k);
  // Two corners' gradients: the point's own cell and the one across from it
  const gradient = (corner: number): Triple => {
    const of49 = mod289(permuted(mod289(permuted(permuted(deep + corner) + up + corner)) + near + corner));
    const n = of49 - Math.floor(of49 * 0.02040816) * 49, row = Math.floor(n / 7);
    const a = row * 0.2857143 - 0.9285714, b = Math.floor(n - row * 7) * 0.2857143 - 0.9285714, c = 1 - Math.abs(a) - Math.abs(b), fold = c > 0 ? 0 : -1;
    const g: Triple = [a + (Math.floor(a) * 2 + 1) * fold, b + (Math.floor(b) * 2 + 1) * fold, c];
    const length = 1.792843 - (g[0] ** 2 + g[1] ** 2 + g[2] ** 2) * 0.8537347;
    return [g[0] * length, g[1] * length, g[2] * length];
  };
  const first = gradient(0), second = gradient(1), out: Triple = [0, 0, 0];
  for (const [shift, g] of [[0, first], [1 / 6, first], [-2 / 3, second], [-0.5, second]] as [number, Triple][]) {
    const d: Triple = [from[0] + shift, from[1] + shift, from[2] + shift];
    const m = Math.max(0.6 - d[0] ** 2 - d[1] ** 2 - d[2] ** 2, 0), slope = m ** 3 * (g[0] * d[0] + g[1] * d[1] + g[2] * d[2]) * 8;
    for (let axis = 0; axis < 3; axis++) out[axis] += m ** 4 * g[axis] - slope * d[axis];
  }
  return out;
}

/** What a flight is worked out with: the scale, gravity (units a second, each second), and which way is up in the sparks' own axes. */
export interface SparkWorld { scale: number, gravity: number, up: Triple }
/** The game's own step: a frame of 60. */
export const SPARK_STEP = 1 / 60;

/** A spark as it starts. */
export function bornSpark(sparks: GoalSparks, seed: number, i: number, scale: number): Spark {
  const any = (k: number) => hash(seed, i, k, 77), either = (k: number) => any(k) * 2 - 1;
  const round = any(0) * 2 * Math.PI, along = Math.cos(any(1) * 2 * Math.PI - Math.PI), out = Math.sqrt(1 - along * along);
  const shell: Triple = [out * Math.cos(round), out * Math.sin(round), along];
  const at = shell.map(v => v * sparks.radius * scale) as Triple;
  const going = shell.map((v, axis) => (either(2 + axis) * sparks.varies[axis] + v + sparks.starts[axis]) * sparks.speed) as Triple;
  return { at, drift: [...at], going, since: 0, lifetime: sparks.lifetime - Math.min(sparks.lifetimeVaries, sparks.lifetime) * any(5), size: (either(6) * sparks.sizeVaries + sparks.size) * scale, bounces: 0 };
}

/** Moves a spark on by one step. \`floor\`: how far down the ground is from where they start. */
export function stepSpark(sparks: GoalSparks, spark: Spark, world: SparkWorld, floor: number): void {
  const { at, drift, going } = spark, dt = SPARK_STEP, { up, scale } = world, { noise } = sparks;
  spark.since += dt;
  const age = spark.since / spark.lifetime;
  if (Math.hypot(...at) <= noise.radius) {
    const push = swirl((drift[0] + noise.seed) * noise.scale, (drift[1] + noise.seed) * noise.scale, (drift[2] + noise.seed) * noise.scale);
    const strength = valueOf(noise.strength, age) * 42 * 0.5 * dt;
    for (let axis = 0; axis < 3; axis++) going[axis] += push[axis] * strength;
  }
  for (let axis = 0; axis < 3; axis++) going[axis] -= 0.5 * sparks.gravity * world.gravity * dt * up[axis];
  const speed = Math.hypot(...going), kept = (speed > 0 ? 1 - Math.min(speed * dt * 0.5 * sparks.air, 1) : 1) * (1 - Math.min(sparks.wind * dt, 1));
  for (let axis = 0; axis < 3; axis++) going[axis] *= kept;
  const down = going[0] * up[0] + going[1] * up[1] + going[2] * up[2], height = at[0] * up[0] + at[1] * up[1] + at[2] * up[2];
  if (spark.since >= sparks.bounceAfter && down < 0 && height + down * dt * scale <= -floor) {
    for (let axis = 0; axis < 3; axis++) going[axis] = (going[axis] - 2 * down * up[axis]) * sparks.bounce;
    spark.bounces++;
  }
  for (let axis = 0; axis < 3; axis++) {
    at[axis] += going[axis] * dt * scale;
    drift[axis] += going[axis] * dt * scale;
  }
}

/** One explosion's sparks, moved on to the moment they are asked for (from the start again when it is an earlier one). */
export function sparksOf(sparks: GoalSparks, seed: number, world: SparkWorld, floor: number) {
  let alive: Spark[] = [], steps = 0, born = 0;
  const starts = (count: number) => { for (; born < count && alive.length < sparks.most; born++) alive.push(bornSpark(sparks, seed, born, world.scale)); };
  const again = () => {
    alive = [];
    steps = born = 0;
    starts(sparks.count);
  };
  again();
  return (seconds: number): readonly Spark[] => {
    const wanted = Math.floor(seconds / SPARK_STEP + 1e-6);
    if (wanted < steps) again();
    for (; steps < wanted; steps++) {
      for (const spark of alive) stepSpark(sparks, spark, world, floor);
      alive = alive.filter(spark => spark.since < spark.lifetime);
      starts(sparks.count + Math.floor((steps + 1) * SPARK_STEP * sparks.rate));
    }
    return alive;
  };
}

/** How wide and high a spark is drawn, in units: stretched along its way by its speed, or grown with the camera's distance. */
export function sparkSize(sparks: GoalSparks, spark: Spark, camera: number): [number, number] {
  const inputs = { age: spark.since / spark.lifetime, speed: Math.min(Math.hypot(...spark.going) * sparks.fastest, 1), camera };
  const all = spark.size * valueOf(sparks.overall, inputs[sparks.overall.of]);
  return [all * valueOf(sparks.scaleX, inputs[sparks.scaleX.of]), all * valueOf(sparks.scaleY, inputs[sparks.scaleY.of])];
}

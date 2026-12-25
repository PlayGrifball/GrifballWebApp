import { GameFunction, gameFunction, hash, SORT_PLACE } from './gameBeams';
import { leaveOut } from './gameSharedUniforms';
import { FOG_VERTEX } from './gameFog';
import { BehindUniforms, behindUniforms, SOFT_EDGE_GLSL } from './gameSoftEdges';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Camera = InstanceType<Three['Camera']>;
type Triple = [number, number, number];

/** An emitter of an effect's particle system, as the render service writes it (effects.py's SYSTEMS). */
export interface EffectEmitter {
  /** Where particles start: in a sphere of `radius` (a sprayer), in a cube of that half-side, or on a plane of half-extents `axis` (local y, z). */
  shape: 'sprayer' | 'cube' | 'plane';
  radius?: GameFunction;
  axis?: Triple;
  /** The cone the particles leave in, about the effect's up, degrees. */
  angle: number;
  /** A start offset in the effect's local axes (x up), anywhere between the two. */
  offset?: [Triple, Triple];
  /** This emitter's own particle scale (else the system's). */
  scale?: GameFunction;
  /** Particles a second; with `leastRate`, a flock's own rate lies anywhere between the two. */
  rate: number;
  leastRate?: number;
}

/**
 * An effect that plays in bursts, over and over: a wait, then particles for a while; then, unless it is skipped, a second
 * wait and a while without any. Each length lies anywhere between its two (seconds).
 */
export interface Bursts {
  wait: [number, number];
  emit: [number, number];
  rest: { skip: number, wait: [number, number], last: [number, number] };
}

/** A push that wanders: a + (b - a) x the wander function of the particle's age, mixed between its two `phases` by a number of the particle's own. */
export interface Push { a: Triple, b: Triple, phases: [number, number] }

/**
 * The game's "wander" function at `x` turns (EXACT: the periodic function 10 of the particle update shader, shbc -2016091880):
 * about 1, between a quarter and one and three quarters.
 */
export function wander(x: number): number {
  const p = x - Math.floor(x);
  const quick = Math.cos(p * 2 * Math.PI / 7) * Math.cos(p * 8 * Math.PI) + Math.sin(p * Math.PI / 2) * Math.cos(p * 14 * Math.PI);
  return 1 + 0.5 * (Math.sin(p * Math.PI) * Math.cos(p * 2 * Math.PI) + 0.5 * quick);
}

const WANDER_STEPS = 256;
/** The wander function over a life from each phase, added up once and twice: at each of WANDER_STEPS parts of the life. */
const wandered = new Map<number, { once: Float64Array, twice: Float64Array }>();
/** The wander function from `phase` added up over the first `age` of a life (0..1), once (a speed) and twice (a way), a life being 1 long. */
export function wanderSums(phase: number, age: number): [number, number] {
  let sums = wandered.get(phase);
  if (!sums) {
    sums = { once: new Float64Array(WANDER_STEPS + 1), twice: new Float64Array(WANDER_STEPS + 1) };
    const step = 1 / WANDER_STEPS;
    for (let i = 0; i < WANDER_STEPS; i++) {
      const w = wander(phase + (i + 0.5) * step);
      sums.once[i + 1] = sums.once[i] + w * step;
      sums.twice[i + 1] = sums.twice[i] + sums.once[i] * step + w * step * step / 2;
    }
    wandered.set(phase, sums);
  }
  const at = Math.min(1, Math.max(0, age)) * WANDER_STEPS, i = Math.min(WANDER_STEPS - 1, Math.floor(at)), t = at - i;
  return [between([sums.once[i], sums.once[i + 1]], t), between([sums.twice[i], sums.twice[i + 1]], t)];
}

/** A looping effect's particle system (lengths in game units, times in seconds). */
export interface EffectSystem {
  color: 'primary' | 'secondary';
  emitters: EffectEmitter[];
  lifespan: GameFunction;
  speed: GameFunction;
  /** The gravity multiplier: the simulation pulls down by 0.5 x it x the game's gravity. */
  gravity: number;
  drag: GameFunction;
  /** The push on a particle, in the game's own axes (z up; units/s²): from `a` towards `b`, and past it, by the wander function (`wander`). */
  acceleration?: Push;
  /** Its particles come in bursts, not all the time. */
  bursts?: Bursts;
  /** Lies each sprite along its particle's way, the picture's left ahead, instead of upright. */
  billboard?: 'velocity';
  size: GameFunction;
  scale?: GameFunction;
  scaleX?: number;
  scaleY?: number;
  rotation?: GameFunction;
  rotationRate?: GameFunction;
  intensity: number | GameFunction;
  alpha: GameFunction;
  alpha2?: number;
  /** The picture's alpha that counts as whole, a particle its own (1 when left out). */
  alphaWhite?: GameFunction;
  tint?: { a: Triple, b: Triple };
  fades: { nearCutoff: number, nearRange: number, farRange: number, farCutoff: number };
  lodDropDistance: number;
  picture: string;
  frames: number;
  frameIndex: number | GameFunction;
  animationRate: number | GameFunction;
  blend: 'alpha' | 'additive';
  /** How near something solid behind a sprite makes it fade (units, x the FX scale: gameSoftEdges.ts). */
  depthFade?: number;
  /** How much of the camera's exposure it takes, 0 to 1 (all of it when left out). */
  exposureAmount?: number;
}

/** An effect object the map places: its marker in the file's meters and axes, its FX scale and its colors. */
export interface PlacedEffect { effect: string, position: Triple, up: Triple, forward: Triple | null, fxScale: number, primary: Triple, secondary: Triple }

/** The level's effects (environment.effects) and the map's placed ones (environment.placedEffects). */
export interface GameEffects {
  unitMeters: number;
  gravity: number;
  systems: Record<string, EffectSystem>;
  pictures: Record<string, { uri: string, columns: number, rows: number }>;
  placed: PlacedEffect[];
}

/** INFERRED: the gravity the particle simulation's multiplier scales, when the file gives none: real gravity, 9.80665 m/s² in units of 3.048 m. */
export const GAME_GRAVITY = 3.2174;

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const triple = (v: unknown): v is Triple => Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number' && Number.isFinite(n));
const positive = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v > 0;

/** The court file's effects, or null when it has none it could play (no systems, pictures or placed objects). */
export function readGameEffects(raw: unknown): GameEffects | null {
  const environment = record(raw);
  const effects = record(environment['effects']);
  const systems = record(effects['systems']) as Record<string, EffectSystem>;
  const pictures = record(effects['pictures']) as GameEffects['pictures'];
  const placed = (Array.isArray(environment['placedEffects']) ? environment['placedEffects'] as PlacedEffect[] : [])
    .filter(p => triple(p?.position) && triple(p?.up) && systems[p.effect] && pictures[systems[p.effect].picture]);
  if (!positive(effects['unitMeters']) || placed.length === 0) return null;
  return { unitMeters: effects['unitMeters'], gravity: positive(effects['gravity']) ? effects['gravity'] : GAME_GRAVITY, systems, pictures, placed };
}

/**
 * A live particle: where it is in the effect's own frame (game units, x up the effect, y and z across), its age 0..1, its
 * random numbers' seed; and which way it goes there, for one whose sprite stands along it.
 */
export interface Particle { at: Triple, age: number, seconds: number, seed: number, emitter: number, way?: Triple }

const random = (seed: number, property: number) => hash(seed, property);
const value = (f: GameFunction | undefined, fallback: number, age: number, seed: number, property: number) =>
  f ? gameFunction(f, { age, system: 0, random: random(seed, property) }) : fallback;
/** A property a file gives as one number or as a function. */
const numberOf = (f: number | GameFunction, age: number, seed: number, property: number) => (typeof f === 'number' ? f : value(f, 0, age, seed, property));
const between = ([a, b]: readonly [number, number], t: number) => a + (b - a) * t;

/** Where a particle starts: the emitter's offset, then a point in its shape (its plane, or a sphere of its radius). */
function startOf(emitter: EffectEmitter, seed: number): Triple {
  const offset = emitter.offset;
  const o = offset ? random(seed, 2) : 0;
  const start: Triple = offset ? [0, 1, 2].map(i => offset[0][i] + (offset[1][i] - offset[0][i]) * o) as Triple : [0, 0, 0];
  if (emitter.shape === 'plane' && emitter.axis) {
    start[1] += (random(seed, 3) * 2 - 1) * emitter.axis[1];
    start[2] += (random(seed, 4) * 2 - 1) * emitter.axis[2];
    return start;
  }
  if (emitter.shape === 'cube') {
    const half = value(emitter.radius, 0, 0, seed, 5);
    return start.map((v, i) => v + (random(seed, 6 + i) * 2 - 1) * half) as Triple;
  }
  const r = value(emitter.radius, 0, 0, seed, 5) * Math.cbrt(random(seed, 6));
  const theta = random(seed, 7) * 2 * Math.PI, z = random(seed, 8) * 2 - 1, across = Math.sqrt(1 - z * z);
  return [start[0] + r * z, start[1] + r * across * Math.cos(theta), start[2] + r * across * Math.sin(theta)];
}

/** Exact: the waterfall's materials' DepthFadeRange, in units, for a file from before the service wrote it. */
const SOFT_RANGES: Record<string, number> = { steamFalling: 1, splashes: 0.25 };

/** No effect draws more particles than this at once, whatever its file says. */
const MOST_PARTICLES = 4096;

/** How long a burst effect has been playing before second 0, so that it is in full swing by then. */
const BURSTS_BEFORE = 60;
/** A burst effect's bursts as far as they were worked out, for each `seed`: when each begins to send particles out and stops. */
const flocks = new WeakMap<Bursts, Map<number, { from: number, to: number }[]>>();

/**
 * The bursts of an effect up to `seconds`, the first ones long before second 0: the same ones for the same `seed`, however
 * often and in whatever order they are asked for.
 */
export function burstsUntil(bursts: Bursts, seconds: number, seed: number): readonly { from: number, to: number }[] {
  const seeds = flocks.get(bursts) ?? new Map<number, { from: number, to: number }[]>();
  flocks.set(bursts, seeds);
  const made = seeds.get(seed) ?? [];
  seeds.set(seed, made);
  const { wait, emit, rest } = bursts;
  // Each one's rest is worked out with it, so its end is where the next one's wait begins
  const restAfter = (n: number) => (hash(seed, n, 3) < rest.skip ? 0 : between(rest.wait, hash(seed, n, 4)) + between(rest.last, hash(seed, n, 5)));
  // A burst takes some time in any real effect: a file that says otherwise does not hold the page
  while (made.length === 0 || (made[made.length - 1].from <= seconds && made.length < 1e5)) {
    const n = made.length, start = n === 0 ? -BURSTS_BEFORE : made[n - 1].to + restAfter(n - 1);
    const from = start + between(wait, hash(seed, n, 1));
    made.push({ from, to: from + Math.max(between(emit, hash(seed, n, 2)), 1e-3) });
  }
  return made;
}

/** When the particles of emitter `e` that may still be alive at `seconds` were born (none lives over `longest`), each with its seed. */
function birthsOf(system: EffectSystem, emitter: EffectEmitter, e: number, seconds: number, longest: number, seed: number): { born: number, seed: number }[] {
  const out: { born: number, seed: number }[] = [];
  if (emitter.rate <= 0) return out;
  if (!system.bursts) {
    for (let n = Math.max(0, Math.ceil((seconds - longest) * emitter.rate)); n <= Math.floor(seconds * emitter.rate); n++) out.push({ born: n / emitter.rate, seed: hash(e, n) * 4294967296 });
    return out;
  }
  burstsUntil(system.bursts, seconds, seed).forEach(({ from, to }, burst) => {
    if (from > seconds || to + longest < seconds) return;
    const rate = between([emitter.rate, emitter.leastRate ?? emitter.rate], hash(seed, burst, 6));
    for (let n = 0; from + n / rate < Math.min(to, seconds); n++) out.push({ born: from + n / rate, seed: hash(seed, e, burst, n) * 4294967296 });
  });
  return out;
}

const NONE: Triple = [0, 0, 0];
/** What a push gave a particle after `alive` of its `lifespan`: a speed and a way, in the effect's frame. */
function pushOf(push: Push, alive: number, lifespan: number, mixed: number, game: GameAxesIn): [Triple, Triple] {
  const sums = push.phases.map(phase => wanderSums(phase, alive / lifespan));
  const once = between([sums[0][0], sums[1][0]], mixed) * lifespan, twice = between([sums[0][1], sums[1][1]], mixed) * lifespan * lifespan;
  const inEffect = (steady: number, wandering: number) => {
    const along = [0, 1, 2].map(i => push.a[i] * steady + (push.b[i] - push.a[i]) * wandering);
    return [0, 1, 2].map(i => along[0] * game[0][i] + along[1] * game[1][i] + along[2] * game[2][i]) as Triple;
  };
  return [inEffect(alive, once), inEffect(alive * alive / 2, twice)];
}

/** The game's axes x, y and z (up), each as it lies in an effect's own frame. */
export type GameAxesIn = readonly [Triple, Triple, Triple];

/**
 * The particles alive at `seconds` (pure: the same moment gives the same particles): each emitter's particles are born
 * at its rate, each living its own lifespan, leaving in the emitter's cone at its start speed, slowed by drag
 * (v(t) = v0 e^-kt) and pulled down by 0.5 x the gravity multiplier
 * x the game's gravity (the particle simulation's step). The effect's FX scale (`shapeScale`) scales where they start,
 * not how they move (INFERRED: the particle shaders scale initial sizes and emission-shape offsets by the instance's
 * scale, not speeds, gravity or lifetimes). A push (`acceleration`) is added in the game's own axes, given in the effect's
 * frame by `game` (EXACT: the update shader adds it to the velocity as it stands, beside the gravity along z), and drag is left
 * out of it (no effect has both). INFERRED: the flipbook runs `animationRate` of its frames a second. An effect that
 * plays in bursts plays them by `seed`: another seed, other birds.
 */
export function particlesOf(system: EffectSystem, seconds: number, gravity: number, game: GameAxesIn, shapeScale = 1, bursting = 0): Particle[] {
  const out: Particle[] = [];
  const longest = Math.max(system.lifespan.min, system.lifespan.max);
  const pull = 0.5 * system.gravity * gravity;
  system.emitters.forEach((emitter, e) => {
    for (const { born, seed } of birthsOf(system, emitter, e, seconds, longest, bursting)) {
      const lifespan = value(system.lifespan, 1, 0, seed, 1);
      const alive = seconds - born;
      if (alive < 0 || alive >= lifespan) continue;
      const start = startOf(emitter, seed).map(v => v * shapeScale) as Triple;
      // Its way: up the effect, tilted within the cone
      const tilt = Math.acos(1 - random(seed, 9) * (1 - Math.cos(emitter.angle * Math.PI / 180))), turn = random(seed, 10) * 2 * Math.PI;
      const way: Triple = [Math.cos(tilt), Math.sin(tilt) * Math.cos(turn), Math.sin(tilt) * Math.sin(turn)];
      const v0 = value(system.speed, 0, 0, seed, 11);
      const k = value(system.drag, 0, 0, seed, 12);
      // Drag: x(t) = v0 (1 - e^-kt)/k; gravity under drag: g (t/k - (1 - e^-kt)/k^2) (both their limits without drag)
      const glide = k > 1e-6 ? (1 - Math.exp(-k * alive)) / k : alive;
      const fall = k > 1e-6 ? (alive / k - (1 - Math.exp(-k * alive)) / (k * k)) : alive * alive / 2;
      const [speeded, moved] = system.acceleration ? pushOf(system.acceleration, alive, lifespan, random(seed, 13), game) : [NONE, NONE];
      const at = [0, 1, 2].map(i => start[i] + way[i] * v0 * glide - game[2][i] * pull * fall + moved[i]) as Triple;
      // How fast it still goes: what drag left of its start, and what the push and the fall gave it since
      const going = system.billboard === 'velocity' ? { way: [0, 1, 2].map(i => way[i] * v0 * Math.exp(-k * alive) - game[2][i] * pull * glide + speeded[i]) as Triple } : {};
      out.push({ at, age: alive / lifespan, seconds: alive, seed, emitter: e, ...going });
    }
  });
  return out;
}

/** The camera's fade of a particle `distance` units away: in from the near cutoff over its range, out to the far cutoff. */
export function fadeAt(fades: EffectSystem['fades'], distance: number): number {
  const near = fades.nearRange > 0 ? (distance - fades.nearCutoff) / fades.nearRange : 1;
  const far = fades.farCutoff > fades.farRange ? (fades.farCutoff - distance) / (fades.farCutoff - fades.farRange) : 1;
  return Math.min(1, Math.max(0, near)) * Math.min(1, Math.max(0, far));
}

/** The fog over a sprite: what it lets through at the sprite's middle, and its own light there; or none. */
const SPRITE_FOG = /* glsl */ `${FOG_VERTEX}
void spriteFog(vec3 center) { vGameFog = gameFog(center, cameraPosition, vGameFogThrough); }`;
const NO_SPRITE_FOG = /* glsl */ `varying vec3 vGameFog, vGameFogThrough;
void spriteFog(vec3 center) { vGameFog = vec3(0.0); vGameFogThrough = vec3(1.0); }`;

/** A sprite's vertex shader, fogged or not. */
export const effectVertex = (fogged: boolean) => /* glsl */ `
${fogged ? SPRITE_FOG : NO_SPRITE_FOG}
attribute vec3 center;
attribute vec4 shape;    // half width, half height, rotation (turns), flipbook phase 0..1
attribute vec4 tint;     // rgb (color x intensity x exposure), alpha
attribute vec4 going;    // which way the particle goes, and the alpha that counts as whole
varying vec2 vUv;
varying vec4 vTint;
varying float vPhase, vWhite, vViewZ;
void main() {
  float a = shape.z * 6.28318530718;
  vec2 corner = position.xy * shape.xy;
  corner = vec2(corner.x * cos(a) - corner.y * sin(a), corner.x * sin(a) + corner.y * cos(a));
  vec4 view = modelViewMatrix * vec4(center, 1.0);
  #ifdef ALONG
    // Along the particle's way, turned about it to face the camera: the picture's left lies ahead
    vec3 along = normalize(mat3(modelViewMatrix) * going.xyz);
    vec3 across = cross(along, normalize(-view.xyz));
    view.xyz += normalize(across + vec3(1e-6, 0.0, 0.0)) * corner.y - along * corner.x;
  #else
    view.xy += corner;
  #endif
  gl_Position = projectionMatrix * view;
  vViewZ = view.z;
  vUv = uv;
  vTint = tint;
  vPhase = shape.w;
  vWhite = going.w;
  spriteFog((modelMatrix * vec4(center, 1.0)).xyz);
}`;

/** A flipbook frame (its grid of `columns` x `rows`) and the next, crossfaded by the phase (the particle shader's flipbook). */
export const EFFECT_FRAGMENT = /* glsl */ `
uniform sampler2D atlas;
uniform float frames, columns, rows, hazed;
varying vec3 vGameFog, vGameFogThrough;
varying vec2 vUv;
varying vec4 vTint;
varying float vPhase, vWhite, vViewZ;
uniform float exposed, exposureAmount;
${SOFT_EDGE_GLSL}
vec4 frameAt(float f, vec2 uv) {
  f = mod(f, frames);
  vec2 cell = vec2(mod(f, columns), floor(f / columns));
  return texture2D(atlas, (cell + vec2(uv.x, 1.0 - uv.y)) / vec2(columns, rows));
}
void main() {
  float p = fract(vPhase) * frames;
  float f = floor(p);
  vec4 c = mix(frameAt(f, vUv), frameAt(f + 1.0, vUv), p - f);
  gl_FragColor = vec4(c.rgb * vTint.rgb * vGameFogThrough + vGameFog * hazed, min(c.a / vWhite, 1.0) * vTint.a * softEdge(vViewZ));
  // The camera's exposure comes later, over the whole picture: what of it the effect does not take is taken off here
  gl_FragColor.rgb *= mix(1.0, exposed, exposureAmount) / exposed;
}`;

/**
 * The map's effects (its waterfall) as the game plays them: each placed object's particles as instances of one quad,
 * facing the camera, through its flipbook. `exposure` multiplies their light as the game's camera exposure does. `fog` is
 * the scene's fog (gameFogUniforms), when it has one: none of these particles' tags say "no atmosphere fog". They take the fog's
 * own light beside its dimming: the shader has a switch for it (ecInscatterScale), whose value for each way of blending was not
 * found in the game's code. MEASURED for the ones added to the scene, by drawing the waterfall with and without it beside the
 * game's five pictures of it: with it the fall is bluish white as there, without it brownish. `film` is where the
 * film is and a number of its own: an effect that comes in bursts (a flock of birds) plays by them, so the same moment of
 * the same film always has the same birds.
 */
export function gameEffects(THREE: Three, effects: GameEffects, load: (url: string) => Texture, clock: () => number = () => performance.now() / 1000, exposure = 1,
  fog: Record<string, { value: unknown }> | null = null, film: { seconds(): number, seed: number } = { seconds: clock, seed: 0 },
  view: { behind: BehindUniforms, exposed: { value: number } } = { behind: behindUniforms(THREE), exposed: { value: 1 } }) {
  const group = new THREE.Group();
  group.name = 'game-effects';
  const disposables: { dispose(): void }[] = [];
  const textures = new Map<string, Texture>();
  const unit = effects.unitMeters;
  const quad = new THREE.PlaneGeometry(2, 2);
  disposables.push(quad);

  effects.placed.forEach((placed, p) => {
    const system = effects.systems[placed.effect];
    const picture = effects.pictures[system.picture];
    let atlas = textures.get(system.picture);
    if (!atlas) {
      atlas = load(picture.uri);
      // Its first row of cells is the picture's top: read as the file is
      atlas.flipY = false;
      textures.set(system.picture, atlas);
    }
    // The effect's frame in the file's axes, as its marker stands in the objects' model (Exact): x along the object's up,
    // y along its left, z against its forward
    const up = new THREE.Vector3(...placed.up).normalize();
    const across = new THREE.Vector3(...(placed.forward ?? [1, 0, 0]));
    across.sub(up.clone().multiplyScalar(across.dot(up)));
    if (across.lengthSq() < 1e-8) across.set(up.y, up.z, up.x).cross(up);
    across.normalize();
    const third = across.clone().negate();
    across.crossVectors(up, across);
    // The game's x, y and z in the file's axes (gameSky.ts's GAME_AXES the other way), then in the effect's frame
    const game = ([[0, 0, -1], [-1, 0, 0], [0, 1, 0]] as const).map(axis => {
      const v = new THREE.Vector3(...axis);
      return [v.dot(up), v.dot(across), v.dot(third)] as Triple;
    }) as [Triple, Triple, Triple];
    const origin = new THREE.Vector3(...placed.position);
    // Sizes (and where particles start) in the effect's FX scale; how they move, and how far they show, in the game's units
    const meters = unit;
    const sized = unit * placed.fxScale;
    const color = new THREE.Color(...(system.color === 'primary' ? placed.primary : placed.secondary));

    const longest = Math.max(system.lifespan.min, system.lifespan.max), { bursts } = system;
    // Alive at once at most: all of a lifespan's, or of the bursts one can hold
    const sent = bursts ? (Math.ceil(longest / Math.max(bursts.wait[0] + bursts.emit[0], 0.1)) + 1) * bursts.emit[1] : longest;
    const most = Math.min(system.emitters.reduce((n, e) => n + Math.ceil(e.rate * sent) + 2, 0), MOST_PARTICLES);
    const geometry = new THREE.InstancedBufferGeometry();
    geometry.index = quad.index;
    geometry.setAttribute('position', quad.getAttribute('position'));
    geometry.setAttribute('uv', quad.getAttribute('uv'));
    const center = new THREE.InstancedBufferAttribute(new Float32Array(most * 3), 3);
    const shape = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
    const tint = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
    const going = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
    for (const attribute of [center, shape, tint, going]) attribute.setUsage(THREE.DynamicDrawUsage);
    geometry.setAttribute('center', center);
    geometry.setAttribute('shape', shape);
    geometry.setAttribute('tint', tint);
    geometry.setAttribute('going', going);
    geometry.instanceCount = 0;
    const blending = system.blend === 'additive'
      ? { blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor }
      : { blending: THREE.NormalBlending };
    const material = new THREE.ShaderMaterial({
      vertexShader: effectVertex(fog !== null), fragmentShader: EFFECT_FRAGMENT, transparent: true, depthWrite: false, ...blending,
      defines: system.billboard === 'velocity' ? { ALONG: '' } : {},
      uniforms: { ...fog, hazed: { value: exposure }, ...view.behind, exposed: view.exposed,
        exposureAmount: { value: system.exposureAmount ?? 1 }, softRange: { value: (system.depthFade ?? SOFT_RANGES[placed.effect] ?? 0) * sized },
        atlas: { value: atlas }, frames: { value: system.frames }, columns: { value: picture.columns }, rows: { value: picture.rows } },
    });
    leaveOut(material.uniforms);
    const mesh = new THREE.Mesh(geometry, material);
    mesh.name = `game-effect-${placed.effect}-${p}`;
    mesh.frustumCulled = false;
    mesh.userData[SORT_PLACE] = placed.position;
    group.add(mesh);
    disposables.push(geometry, material);

    const where = new THREE.Vector3(), way = new THREE.Vector3();
    const eye = new THREE.Vector3();
    mesh.onBeforeRender = (_renderer, _scene, camera: Camera) => {
      // The camera as the effects' places are given: in the court file's axes, which the scene moves the court in
      group.worldToLocal(camera.getWorldPosition(eye));
      // Beyond the distance the game drops it at (its lod, in the game's units: the FX scale sizes the effect, not how
      // far it shows. MEASURED: the game's pictures show no steam from 57 to 76 units away; the streaks they show from
      // there are another object, the map's energy stream, which the game draws to 200 units): nothing
      if (eye.distanceTo(origin) / unit > system.lodDropDistance) {
        geometry.instanceCount = 0;
        return;
      }
      // A flock comes and goes by the film's time: the same birds at the same moment, whichever way the film is moved
      const live = particlesOf(system, bursts ? film.seconds() : clock(), effects.gravity, game, placed.fxScale, hash(film.seed, p) * 4294967296);
      let count = 0;
      for (const particle of live) {
        if (count >= most) break;
        const [x, y, z] = particle.at;
        where.copy(origin).addScaledVector(up, x * meters).addScaledVector(across, y * meters).addScaledVector(third, z * meters);
        const fade = fadeAt(system.fades, where.distanceTo(eye) / unit);
        const emitter = system.emitters[particle.emitter];
        const size = value(system.size, 1, particle.age, particle.seed, 20) * value(emitter.scale ?? system.scale, 1, particle.age, particle.seed, 21) * sized;
        const alpha = value(system.alpha, 1, particle.age, particle.seed, 22) * (system.alpha2 ?? 1) * fade;
        if (alpha <= 0 || size <= 0) continue;
        const shade = system.tint ? random(particle.seed, 23) : 0;
        const light = numberOf(system.intensity, particle.age, particle.seed, 26) * exposure;
        const rgb = [0, 1, 2].map(i => (system.tint ? system.tint.a[i] + (system.tint.b[i] - system.tint.a[i]) * shade : 1) * [color.r, color.g, color.b][i] * light);
        const turns = value(system.rotation, 0, 0, particle.seed, 24) + value(system.rotationRate, 0, 0, particle.seed, 25) * particle.seconds;
        center.setXYZ(count, where.x, where.y, where.z);
        shape.setXYZW(count, size * (system.scaleX ?? 1), size * (system.scaleY ?? 1), turns, numberOf(system.frameIndex, particle.age, particle.seed, 27) + numberOf(system.animationRate, particle.age, particle.seed, 28) * particle.seconds);
        const [wx, wy, wz] = particle.way ?? [1, 0, 0];
        way.set(0, 0, 0).addScaledVector(up, wx).addScaledVector(across, wy).addScaledVector(third, wz);
        going.setXYZW(count, way.x, way.y, way.z, Math.max(value(system.alphaWhite, 1, particle.age, particle.seed, 29), 1e-3));
        tint.setXYZW(count, rgb[0], rgb[1], rgb[2], alpha);
        count++;
      }
      geometry.instanceCount = count;
      center.needsUpdate = shape.needsUpdate = tint.needsUpdate = going.needsUpdate = true;
    };
  });

  return {
    group,
    dispose: () => {
      for (const thing of disposables) thing.dispose();
      for (const texture of textures.values()) texture.dispose();
    },
  };
}

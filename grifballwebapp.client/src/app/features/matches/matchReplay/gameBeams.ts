/**
 * The beams the Forge "Forerunner Beacon Flare Large" shoots into the sky from the towers maps build, played as the
 * game plays its effect (effe -465505411). The render service gives each beacon's place and up axis on the map
 * (environment.beacons) and the effect itself (environment.beam): its loop, its rise, its particle systems with the
 * game's own property functions and pixel shaders, and their pictures (its README, "Tower beams").
 *
 * Exact (the effect's tags, its shaders' DXIL and the executable): every 8 s, "main" plays 4 s and "delay" 4 s; over
 * "main" the emitters rise 80 units up the marker's axis by system age (the event's age over its 4 s); each property is
 * the game's function of particle age, system age or a random number (gameFunction); the column's streaks fall back at
 * 2..4 units/s with drag 0.2, facing along their velocity, 16 x 2 units of sprite; the pixel shaders' texture use
 * (the streak warped by the distortion map, the ball's fresnel and scrolling alpha).
 * INFERRED: that the systems emit during "main" only; that the pixel shaders' time is the particle's age in seconds;
 * the size and step scale G (1, set by CPU code); the ball's sphere (a UV sphere, its v along the up axis, for the
 * game's particle model pmdf -556104262, radius 0.1).
 * Exact too: every picture but the distortion map is an sRGB bitmap (its tag's curve byte, 5), which the game's sampler
 * turns to linear light, so they are sampled as sRGB here; each system fades with its particle's depth from the camera
 * (the particle vertex shader: saturate((depth - near cutoff) / near range) x saturate((far cutoff - depth) / far
 * range), the system's own numbers, on the alpha), and the effect is not drawn from further than its last level of
 * detail's distance (160 units).
 * Exact too (the executable's emitter update, 0x14048de3c, its spawn, 0x14063a428, and the constants it hands the GPU,
 * 0x14057bfc0): the emitter's place is worked out again every update from the system age; a world-space particle (the
 * column's streaks, the sparks) is born at that place and left there, a local-space one (the ball, the haze, the
 * glows) is drawn through the emitter's own transform, so it rides; a system sends particles only while its event
 * plays, its starting count at once, its rate by the second, its count a unit by the distance it moved.
 * Fog: the systems whose particle tag does not say "no atmosphere fog" (the column, the sparks, the flash, the bright
 * glow) are dimmed by the fog's transmittance at the particle, as the game's particle vertex shader multiplies the tint
 * (vs -1218669534, behind cbParticleRenderConstants[15].z). INFERRED: that the tag's flag is what sets that constant,
 * and that the fog's own light is not added to these additive sprites (ecInscatterScale was not read).
 * Not drawn: the tracer (its CPU spawn is not known); no depth fade against the scene.
 */
import { FOG_VERTEX } from './gameFog';

/**
 * Where an effect's piece keeps its place (a point in its own axes) for the order see-through things are drawn in
 * (hardLightSort). The pieces are written in the court file's axes on a mesh at the file's origin, the court's middle:
 * without it a waterfall far behind a wall's glass is taken to be as near as the court's middle and drawn over the
 * glass, undimmed. INFERRED: that the game orders an effect by the place of the object that plays it.
 */
export const SORT_PLACE = 'sortPlace';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Vector3 = InstanceType<Three['Vector3']>;
type Object3D = InstanceType<Three['Object3D']>;

/** A segment of a game function: up to its maximum x, c3 x^3 + c2 x^2 + c1 x + c0. */
export type Segment = [number, number, number, number, number];
/** A game property: lerp(min, max, v), v the first segment reaching saturate(input) (clamped 0..1 when `clamp`). */
export interface GameFunction {
  min: number;
  max: number;
  of: 'age' | 'system' | 'random' | 'camera';
  clamp?: boolean;
  segments?: Segment[];
  /** A ranged property: lerp(fB(x), fA(x), the particle's random number, or its age when `rangeOf` says so). */
  ranged?: boolean;
  rangeOf?: 'random' | 'age';
  fA?: Segment[];
  fB?: Segment[];
}
/** What a property's input is at a moment: the particle's age 0..1, the system age 0..1, the particle's random number, how far the camera is (0..1 of the effect's own range). */
export interface Inputs { age: number, system: number, random: number, camera?: number }

const saturate = (x: number): number => Math.min(1, Math.max(0, x));
const segmentAt = (segments: Segment[], x: number): number => {
  const [, c3, c2, c1, c0] = segments.find(s => x <= s[0]) ?? segments[segments.length - 1];
  return c3 * x * x * x + c2 * x * x + c1 * x + c0;
};

/** A game property's value (the particle update shader's evaluator, ps -2016091880). */
export function gameFunction(f: GameFunction, inputs: Inputs): number {
  const input = { age: inputs.age, system: inputs.system, random: inputs.random, camera: inputs.camera ?? 0 }[f.of];
  const x = saturate(input);
  let v: number;
  if (f.ranged && f.fA && f.fB) {
    const b = segmentAt(f.fB, x), a = segmentAt(f.fA, x);
    v = b + (a - b) * (f.rangeOf === 'age' ? x : inputs.random);
  } else {
    v = segmentAt(f.segments ?? [[1, 0, 0, 0, 0]], x);
  }
  if (f.clamp) v = saturate(v);
  return f.min + (f.max - f.min) * v;
}

/** The most a property ever comes to, either way: looked for along its input, at both ends of its range. */
export function mostOf(f: GameFunction | undefined, otherwise: number): number {
  if (!f) return otherwise;
  const at = Array.from({ length: 65 }, (_, i) => i / 64);
  return Math.max(...at.flatMap(x => (f.of === 'random' ? [x] : [0, 1]).map(random => Math.abs(gameFunction(f, { age: x, system: x, random })))));
}

/** How far from its emitter's path a system's particles are ever seen, in units: their flight, the disc they start on, and half of their size across. */
export function reachOf(system: GameSystem): number {
  const [, , width, height] = system.sprite ?? [-1, -1, 2, 2], scale = mostOf(system.scale, 1);
  const across = Math.max(mostOf(system.scaleX, 1) * width / 2, mostOf(system.scaleY, 1) * height / 2, mostOf(system.scaleX, 1));
  return mostOf(system.speed, 0) * mostOf(system.lifespan, 0) + (system.spray?.radius ?? 0) + mostOf(system.size, 0) * scale * across * Math.SQRT2;
}

/** The effect's time at `seconds`: which event plays, and the system age (the event's age over its duration, 1 after). */
export function effectTime(seconds: number, loop: { main: number, delay: number }) {
  const period = loop.main + loop.delay;
  const at = ((seconds % period) + period) % period;
  return { cycle: Math.floor(seconds / period), at, main: at < loop.main, system: at < loop.main ? at / loop.main : 1 };
}

/** A particle system of the effect, as the render service writes it (beams.py's SYSTEMS). */
export interface GameSystem {
  name: string;
  space: 'world' | 'local';
  /** An emitter's particles: `count` at the start of "main" (with a `rate`: and then that many a second), or `perUnit` a unit it moves. */
  emitters: { color: string, rate?: GameFunction, perUnit?: number, count?: number }[];
  path: [number, number];
  speed?: GameFunction;
  drag?: number;
  lifespan: GameFunction;
  size: GameFunction;
  scale?: GameFunction;
  scaleX?: GameFunction;
  scaleY?: GameFunction;
  sprite?: [number, number, number, number];
  billboard?: 'velocity' | 'camera' | 'marker';
  /** Where a per-unit emitter's particles start round its path (a disc of `radius` units) and the cone they leave in (degrees about the up). */
  spray?: { radius: number, angle: number };
  /** The particle's turn: a number of turns, or a function of its random number. */
  rotation?: number | GameFunction;
  /** The camera's fade, in units: in from the near cutoff over its range, out from the far range to the far cutoff. */
  fades?: { nearCutoff: number, nearRange: number, farRange: number, farCutoff: number };
  model?: 'sphere';
  /** The game's atmospheric fog dims the system (its particle tag does not say "no atmosphere fog"). */
  fog?: boolean;
  intensity: GameFunction;
  alpha: GameFunction;
  alpha2?: GameFunction;
  pixel: Record<string, unknown>;
}

/** The effect and where it plays, from a court's environment. */
export interface GameBeams {
  unitMeters: number;
  loop: { main: number, delay: number };
  rise: number;
  colors: Record<string, [number, number, number]>;
  systems: GameSystem[];
  pictures: Record<string, string>;
  /** How a picture is sampled, by name: "srgb" (the sampler turns it to linear light) or "linear" (numbers). */
  curves: Record<string, string>;
  /** The distance (units) from the camera past which the game does not draw the effect, when the file says. */
  lodDrop: number | null;
  beacons: { position: [number, number, number], up: [number, number, number] }[];
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const triple = (v: unknown): v is [number, number, number] => Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number' && Number.isFinite(n));

/** The beacons' effect from a court's environment (scene.extras.environment): null without the level's beam or the map's beacons. */
export function readGameBeams(raw: unknown): GameBeams | null {
  const environment = record(raw);
  const beam = record(environment['beam']);
  const beacons = (Array.isArray(environment['beacons']) ? environment['beacons'] : [])
    .map(b => record(b))
    .filter(b => triple(b['position']) && triple(b['up']))
    .map(b => ({ position: b['position'] as [number, number, number], up: b['up'] as [number, number, number] }));
  const loop = record(beam['loop']);
  const { unitMeters, rise } = beam;
  if (beacons.length === 0 || typeof unitMeters !== 'number' || typeof rise !== 'number' || !Array.isArray(beam['systems'])) return null;
  if (typeof loop['main'] !== 'number' || typeof loop['delay'] !== 'number') return null;
  return {
    unitMeters, rise, beacons,
    loop: { main: loop['main'], delay: loop['delay'] },
    colors: record(beam['colors']) as Record<string, [number, number, number]>,
    systems: beam['systems'] as GameSystem[],
    pictures: record(beam['pictures']) as Record<string, string>,
    curves: record(beam['curves']) as Record<string, string>,
    lodDrop: typeof beam['lodDrop'] === 'number' ? beam['lodDrop'] : null,
  };
}

/** A system's camera fade numbers, or a system without them: no fade (the game's own "none": a tiny range, a far cutoff). */
export type Fades = NonNullable<GameSystem['fades']>;
export const NO_FADES: Fades = { nearCutoff: 0, nearRange: 0.0001, farRange: 0.0001, farCutoff: 10000 };

/**
 * A particle's fade at a depth from the camera (units along its view), as the game's particle vertex shader has it
 * (vs -1218669534): in from the near cutoff over the near range, out over the far range up to the far cutoff.
 */
export function cameraFade(fades: Fades, depth: number): number {
  return saturate((depth - fades.nearCutoff) / fades.nearRange) * saturate((fades.farCutoff - depth) / fades.farRange);
}

/**
 * The same in the shaders, and the effect's last level of detail: nothing from further than `effect.w` meters.
 * `center` is a place in the scene; the effect's own place is in the court file's axes, like everything the group
 * holds, and goes through the model's matrix (the court's model does not sit at the scene's origin).
 */
export const CAMERA_FADE = /* glsl */ `
uniform vec4 fades;      // near cutoff, near range, far range, far cutoff (units)
uniform vec4 effect;     // the effect's place (its marker, in the file's axes) and the distance (meters) past which it is not drawn
uniform float unitMeters;
float cameraFade(vec3 center) {
  float depth = -(viewMatrix * vec4(center, 1.0)).z / unitMeters;
  float fade = clamp((depth - fades.x) / fades.y, 0.0, 1.0) * clamp((fades.w - depth) / fades.z, 0.0, 1.0);
  return distance(cameraPosition, (modelMatrix * vec4(effect.xyz, 1.0)).xyz) > effect.w ? 0.0 : fade;
}`;

/** A fogged system's dimming at a place in the scene (the fog's transmittance there), and an unfogged one's: none. */
export const BEAM_FOG = /* glsl */ `${FOG_VERTEX}
vec3 beamHaze;
vec3 beamFog(vec3 center) { vec3 through; beamHaze = gameFog(center, cameraPosition, through); return through; }`;
export const NO_BEAM_FOG = /* glsl */ `const vec3 beamHaze = vec3(0.0);
vec3 beamFog(vec3 center) { return vec3(1.0); }`;

/** A deterministic random number in 0..1 from integers (the same particle draws the same numbers every frame). */
export const hash = (...n: number[]): number => {
  let h = 2166136261;
  for (const v of n) h = Math.imul(h ^ Math.trunc(v), 16777619) >>> 0;
  h = Math.imul(h ^ (h >>> 15), 2246822507) >>> 0;
  h = Math.imul(h ^ (h >>> 13), 3266489909) >>> 0;
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
};

/** When an emitter's streaks are born, in seconds into "main": its rate integrated, one each time the count passes a whole number. The same every time it plays. */
function birthsOf(rate: GameFunction, main: number): readonly number[] {
  const known = births.get(rate) ?? new Map<number, readonly number[]>();
  births.set(rate, known);
  const made = known.get(main);
  if (made) return made;
  const step = 1 / 120, out: number[] = [];
  let count = 0;
  for (let t = 0; t < main; t += step) {
    count += gameFunction(rate, { age: 0, system: t / main, random: 0 }) * step;
    while (count >= out.length + 1) out.push(t);
  }
  known.set(main, out);
  return out;
}
const births = new WeakMap<GameFunction, Map<number, readonly number[]>>();

/** A live column streak: units up the axis from the marker, its age 0..1 and seconds alive, its random number, its emitter. */
export interface Streak { up: number, age: number, seconds: number, random: number, emitter: number }

/**
 * The column's streaks alive at `seconds` (PS7): spawned at their emitter's rate (a function of system age, particles
 * a second) during "main" at the emitter's place up the axis, each falling back down the axis at its start speed with
 * drag for its own lifespan. Pure: the same moment gives the same streaks.
 */
export function columnStreaks(system: GameSystem, seconds: number, loop: { main: number, delay: number }): Streak[] {
  const period = loop.main + loop.delay;
  const out: Streak[] = [];
  const now = effectTime(seconds, loop);
  // This cycle's and the last one's (streaks outlive "main" by up to their lifespan)
  for (const cycle of [now.cycle - 1, now.cycle]) {
    const start = cycle * period;
    system.emitters.forEach((emitter, e) => {
      if (!emitter.rate) return;
      // Streak `n`, born `t` seconds into "main", if it still lives
      const streak = (n: number, t: number) => {
        const lifespan = gameFunction(system.lifespan, { age: 0, system: 0, random: hash(cycle, e, n, 2) });
        const alive = seconds - (start + t);
        if (alive < 0 || alive >= lifespan) return;
        const v0 = system.speed ? gameFunction(system.speed, { age: 0, system: 0, random: hash(cycle, e, n, 1) }) : 0;
        const drag = system.drag ?? 0;
        const fell = drag > 0 ? v0 / drag * (1 - Math.exp(-drag * alive)) : v0 * alive;
        const born = system.path[0] + (system.path[1] - system.path[0]) * (t / loop.main);
        out.push({ up: born + fell, age: alive / lifespan, seconds: alive, random: hash(cycle, e, n), emitter: e });
      };
      // The emitter's starting count at once (numbered below zero: the rate's streaks keep their numbers)
      for (let k = 1; k <= (emitter.count ?? 0); k++) streak(-k, 0);
      for (const [index, t] of birthsOf(emitter.rate, loop.main).entries()) {
        if (start + t > seconds) break;
        streak(index + 1, t);
      }
    });
  }
  return out;
}

/** The column's vertex shader, with a fogged system's dimming or an unfogged one's (BEAM_FOG, NO_BEAM_FOG). */
export const quadVertex = (fog: string) => /* glsl */ `
attribute vec3 center;   // the streak's place, in the court file's axes
attribute vec4 shape;    // half length along the axis, half width, rotation (turns), unused
attribute vec4 tint;     // rgb (color x intensity), alpha
attribute vec2 timing;   // seconds alive, random
uniform vec3 axis;       // the streaks' velocity direction (down the beam's up axis)
varying vec2 vUv;
varying vec4 vTint;
varying vec2 vTiming;
${CAMERA_FADE}
${fog}
void main() {
  // Billboard 2 (velocity): A along the velocity, B across it facing the camera
  vec3 at = (modelMatrix * vec4(center, 1.0)).xyz;
  vec3 toCamera = normalize(cameraPosition - at);
  vec3 a = normalize(mat3(modelMatrix) * axis);
  vec3 b = normalize(cross(a, toCamera));
  float turn = shape.z * 6.28318530718;
  vec3 ra = a * cos(turn) + b * sin(turn), rb = b * cos(turn) - a * sin(turn);
  vec3 world = at + ra * position.x * shape.x + rb * position.y * shape.y;
  vUv = uv;
  vTint = vec4(tint.rgb * beamFog(at), tint.a * cameraFade(at));
  vTiming = timing;
  gl_Position = projectionMatrix * viewMatrix * vec4(world, 1.0);
}`;

/** The column's pixel shader (ps -206122370): the streak's red, warped by the distortion map, for color and alpha. */
export const COLUMN_FRAGMENT = /* glsl */ `
uniform sampler2D streak, distortion;
uniform vec2 distortionScale, distortionSlide;
uniform float distortionStrength;
varying vec2 vUv;
varying vec4 vTint;
varying vec2 vTiming;
void main() {
  vec2 dUv = (vUv + vec2(vTiming.y, fract(vTiming.y * 7.0)) - distortionSlide * vTiming.x) * distortionScale;
  // The map is signed (128 + 127 x value); the shader takes 0.5 off what it reads
  vec2 d = (texture2D(distortion, dUv).rg * 255.0 - 128.0) / 127.0 - 0.5;
  float red = texture2D(streak, vUv + distortionStrength * d).r;
  gl_FragColor = vec4(red * vTint.rgb, clamp(red * vTint.a, 0.0, 1.0));
}`;

const SPHERE_VERTEX = /* glsl */ `
varying vec2 vUv;
varying vec3 vNormal;
varying vec3 vWorld;
varying float vFade;
${CAMERA_FADE}
void main() {
  vUv = uv;
  vFade = cameraFade((modelMatrix * vec4(0.0, 0.0, 0.0, 1.0)).xyz);
  vNormal = normalize(mat3(modelMatrix) * normal);
  vec4 world = modelMatrix * vec4(position, 1.0);
  vWorld = world.xyz;
  gl_Position = projectionMatrix * viewMatrix * world;
}`;

/** The ball's, its layer's and the haze's pixel shaders (ps 1881427105, 1051201135, -1703888597), one with switches. */
export const SPHERE_FRAGMENT = /* glsl */ `
uniform sampler2D base, alphaMap, distortion;
uniform vec4 baseTransform, alphaTransform;
uniform vec2 distortionScale, distortionSlide, fresnel;
uniform float baseDistortion, alphaDistortion, seconds, scrollBase, scrollAlpha, useAlphaMap, useDistortion;
uniform vec3 color;
uniform float intensity, opacity;
varying vec2 vUv;
varying vec3 vNormal;
varying vec3 vWorld;
varying float vFade;
void main() {
  vec2 d = vec2(0.0);
  if (useDistortion > 0.5) {
    vec2 dUv = (vUv - distortionSlide * seconds) * distortionScale;
    d = (texture2D(distortion, dUv).rg * 255.0 - 128.0) / 127.0 - 0.5;
  }
  // The material's "offset v": a sawtooth of period 1 s on the w of the transform it drives
  float scroll = fract(seconds);
  vec2 bUv = vUv * baseTransform.xy + baseTransform.zw + vec2(0.0, scrollBase * scroll) + baseDistortion * d;
  vec4 b = texture2D(base, bUv);
  float a = b.a;
  if (useAlphaMap > 0.5) a = texture2D(alphaMap, vUv * alphaTransform.xy + alphaTransform.zw + vec2(0.0, scrollAlpha * scroll) + alphaDistortion * d).r;
  float facing = abs(dot(normalize(vNormal), normalize(vWorld - cameraPosition)));
  float fade = fresnel.x * pow(facing, fresnel.y);
  gl_FragColor = vec4(b.rgb * color * intensity, clamp(a * opacity * fade, 0.0, 1.0) * vFade);
}`;

/** How far up the axis a system's emitter is at a system age, in units. */
export const emitterUp = (system: GameSystem, systemAge: number): number => system.path[0] + (system.path[1] - system.path[0]) * systemAge;

/** Has `pieces` drawn when the ball of `radius` round `middle` (in `group`'s own axes) is in the view: all of them or none. */
function seenTogether(THREE: Three, group: Object3D, pieces: readonly Object3D[], middle: Vector3, radius: number): void {
  const round = new THREE.Sphere();
  for (const piece of pieces) {
    piece.frustumCulled = true;
    piece.intersectsFrustum = frustum => frustum.intersectsSphere(round.set(middle, radius).applyMatrix4(group.matrixWorld));
  }
}

/**
 * The beacons' effect as a group to add to the court's model (its places are in the file's axes), played by `clock`
 * (seconds). `exposure` is 2 to the camera's exposure: the systems the game draws exposed take it. `fog` is the
 * scene's fog (gameFogUniforms), when it has one: the systems the game fogs are dimmed by it. Release with dispose.
 */
export function gameBeams(THREE: Three, beams: GameBeams, load: (url: string) => Texture, clock: () => number = () => performance.now() / 1000, exposure = 1,
  fog: Record<string, { value: unknown }> | null = null) {
  const group = new THREE.Group();
  group.name = 'game-beams';
  const unit = beams.unitMeters;
  const pictures = new Map<string, Texture>();
  // Without the file's curves: the distortion maps are numbers (linear), every other picture an sRGB bitmap
  const numbers = new Set<unknown>(['distortion', ...beams.systems.map(s => s.pixel['distortion'])]);
  const picture = (name: string): Texture => {
    let texture = pictures.get(name);
    if (!texture) {
      texture = load(beams.pictures[name]);
      texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
      const curve = beams.curves[name] ?? (numbers.has(name) ? 'linear' : 'srgb');
      texture.colorSpace = curve === 'srgb' ? THREE.SRGBColorSpace : THREE.NoColorSpace;
      pictures.set(name, texture);
    }
    return texture;
  };
  const color = (name: string) => new THREE.Color(...(beams.colors[name] ?? [1, 1, 1]));
  // add_src_times_srcalpha: the destination plus the source times its alpha
  const additive = { transparent: true, depthWrite: false, blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor, side: THREE.DoubleSide } as const;
  const disposables: { dispose(): void }[] = [];
  // What a beacon's pieces have in common: how high its paths go, and how far round them anything of it is seen
  const paths = beams.systems.flatMap(system => system.path), [low, high] = [Math.min(...paths), Math.max(...paths)], reach = Math.max(...beams.systems.map(reachOf));
  const byName = new Map(beams.systems.map(s => [s.name, s]));

  for (const beacon of beams.beacons) {
    const before = group.children.length, mine: ((seconds: number) => void)[] = [];
    const origin = new THREE.Vector3(...beacon.position);
    const up = new THREE.Vector3(...beacon.up).normalize();
    const along = (units: number, out: Vector3) => out.copy(up).multiplyScalar(units * unit).add(origin);
    // A system's camera fade and the effect's last level of detail, for its shader
    const fade: Fade = system => {
      const f = system.fades ?? NO_FADES;
      return {
        fades: { value: new THREE.Vector4(f.nearCutoff, f.nearRange, f.farRange, f.farCutoff) },
        effect: { value: new THREE.Vector4(origin.x, origin.y, origin.z, beams.lodDrop === null ? 1e30 : beams.lodDrop * unit) },
        unitMeters: { value: unit },
        ...(fog && system.fog ? fog : {}),
      };
    };

    const column = byName.get('column');
    if (column) mine.push(columnOf(THREE, column, up, along, picture, color, additive, group, disposables, beams.loop, unit, fade));
    for (const name of ['ball', 'ballLayer', 'haze']) {
      const system = byName.get(name);
      if (system) mine.push(sphereOf(THREE, system, up, along, picture, color, additive, group, disposables, beams.loop, unit, exposure, fade));
    }
    // The sprites: the sparks the head sheds, its flash, the glows riding it
    for (const system of beams.systems) {
      if (system.billboard === 'camera' || system.billboard === 'marker')
        mine.push(spritesOf(THREE, system, up, along, picture, color, additive, group, disposables, beams.loop, unit, fade));
    }
    // Its pieces are drawn when the ball round all it ever shows is in the view, all of them or none; and then, every frame,
    // it is worked out at the clock's time as its first piece is drawn
    const pieces = group.children.slice(before);
    seenTogether(THREE, group, pieces, along((low + high) / 2, new THREE.Vector3()), ((high - low) / 2 + reach) * unit);
    const run = () => { for (const update of mine) update(clock()); };
    if (pieces.length > 0) pieces[0].onBeforeRender = run;
    run();
  }
  return {
    group,
    dispose: () => {
      for (const thing of disposables) thing.dispose();
      for (const texture of pictures.values()) texture.dispose();
    },
  };
}

type Additive = Record<string, unknown>;
type Along = (units: number, out: Vector3) => Vector3;
type Fade = (system: GameSystem) => Record<string, { value: unknown }>;
/** A system's fog in its vertex shader: the scene's when the game fogs the system and its uniforms came (the fog's sun). */
const fogOf = (system: GameSystem, uniforms: Record<string, { value: unknown }>): string => (system.fog && 'gameFogSun' in uniforms ? BEAM_FOG : NO_BEAM_FOG);

/** The column (PS7): velocity-facing streaks falling down the axis, as instances of one quad. */
function columnOf(THREE: Three, column: GameSystem, up: Vector3, along: Along, picture: (name: string) => Texture, color: (name: string) => InstanceType<Three['Color']>,
  additive: Additive, group: InstanceType<Three['Group']>, disposables: { dispose(): void }[], loop: { main: number, delay: number }, unit: number, fade: Fade) {
  const most = 64;
  const quad = new THREE.PlaneGeometry(2, 2);
  const geometry = new THREE.InstancedBufferGeometry();
  geometry.index = quad.index;
  geometry.setAttribute('position', quad.getAttribute('position'));
  geometry.setAttribute('uv', quad.getAttribute('uv'));
  const center = new THREE.InstancedBufferAttribute(new Float32Array(most * 3), 3);
  const shape = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
  const tint = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
  const timing = new THREE.InstancedBufferAttribute(new Float32Array(most * 2), 2);
  geometry.setAttribute('center', center);
  geometry.setAttribute('shape', shape);
  geometry.setAttribute('tint', tint);
  geometry.setAttribute('timing', timing);
  const pixel = column.pixel as { distortionScale?: [number, number], distortionSlide?: [number, number], distortionStrength?: number };
  const fading = fade(column);
  const material = new THREE.ShaderMaterial({
    vertexShader: quadVertex(fogOf(column, fading)), fragmentShader: COLUMN_FRAGMENT, ...additive,
    uniforms: {
      streak: { value: picture('streak') }, distortion: { value: picture('distortion') },
      // Without a distortion map's settings the streak is drawn unwarped
      distortionScale: { value: new THREE.Vector2(...(pixel.distortionScale ?? [1, 1])) }, distortionSlide: { value: new THREE.Vector2(...(pixel.distortionSlide ?? [0, 0])) },
      distortionStrength: { value: pixel.distortionStrength ?? 0 }, axis: { value: up.clone().negate() },
      ...fading,
    },
  });
  const mesh = new THREE.Mesh(geometry, material);
  mesh.name = 'game-beam-column';
  mesh.userData[SORT_PLACE] = along(0, new THREE.Vector3()).toArray();
  mesh.frustumCulled = false;
  group.add(mesh);
  disposables.push(quad, geometry, material);
  const at = new THREE.Vector3();
  const [, , spriteWidth, spriteHeight] = column.sprite ?? [-1, -1, 2, 2];
  return (seconds: number) => {
    const now = effectTime(seconds, loop);
    const streaks = columnStreaks(column, seconds, loop).slice(0, most);
    streaks.forEach((s, i) => {
      const inputs = { age: s.age, system: now.system, random: s.random };
      along(s.up, at);
      center.setXYZ(i, at.x, at.y, at.z);
      const size = gameFunction(column.size, inputs);
      const scaleX = column.scaleX ? gameFunction(column.scaleX, inputs) : 1;
      const scaleY = column.scaleY ? gameFunction(column.scaleY, inputs) : 1;
      shape.setXYZW(i, size * scaleX * (spriteWidth / 2) * unit, size * scaleY * (spriteHeight / 2) * unit, 0.5, 0);
      const c = color(column.emitters[s.emitter].color).multiplyScalar(gameFunction(column.intensity, inputs));
      const alpha = gameFunction(column.alpha, inputs) * (column.alpha2 ? gameFunction(column.alpha2, inputs) : 1);
      tint.setXYZW(i, c.r, c.g, c.b, saturate(alpha));
      timing.setXY(i, s.seconds, s.random);
    });
    geometry.instanceCount = streaks.length;
    center.needsUpdate = shape.needsUpdate = tint.needsUpdate = timing.needsUpdate = true;
  };
}

/** A sphere system (the ball PS2, its layer PS3, the haze PS4): riding the emitter while it lives. */
function sphereOf(THREE: Three, system: GameSystem, up: Vector3, along: Along, picture: (name: string) => Texture, color: (name: string) => InstanceType<Three['Color']>,
  additive: Additive, group: InstanceType<Three['Group']>, disposables: { dispose(): void }[], loop: { main: number, delay: number }, unit: number, exposure: number, fade: Fade) {
  const pixel = system.pixel;
  const vec4 = (v: unknown) => new THREE.Vector4(...((v as number[] | undefined) ?? [1, 1, 0, 0]));
  const vec2 = (v: unknown, otherwise: [number, number]) => new THREE.Vector2(...((v as [number, number] | undefined) ?? otherwise));
  const material = new THREE.ShaderMaterial({
    vertexShader: SPHERE_VERTEX, fragmentShader: SPHERE_FRAGMENT, ...additive,
    uniforms: {
      base: { value: picture(pixel['base'] as string) },
      alphaMap: { value: picture((pixel['alpha'] as string | undefined) ?? (pixel['base'] as string)) },
      distortion: { value: pixel['distortion'] ? picture(pixel['distortion'] as string) : null },
      baseTransform: { value: vec4(pixel['baseTransform']) }, alphaTransform: { value: vec4(pixel['alphaTransform']) },
      distortionScale: { value: vec2(pixel['distortionScale'], [1, 1]) }, distortionSlide: { value: vec2(pixel['distortionSlide'], [0, 0]) },
      fresnel: { value: vec2(pixel['fresnel'], [1, 0]) },
      baseDistortion: { value: (pixel['baseDistortion'] as number | undefined) ?? 0 }, alphaDistortion: { value: (pixel['alphaDistortion'] as number | undefined) ?? 0 },
      seconds: { value: 0 }, scrollBase: { value: pixel['scrollV'] === 'base' ? 1 : 0 }, scrollAlpha: { value: pixel['scrollV'] === 'alpha' ? 1 : 0 },
      useAlphaMap: { value: pixel['alpha'] ? 1 : 0 }, useDistortion: { value: pixel['distortion'] ? 1 : 0 },
      color: { value: color(system.emitters[0]?.color ?? 'override1') }, intensity: { value: 1 }, opacity: { value: 1 },
      ...fade(system),
    },
  });
  // The particle model: radius 0.1 x size, its v along the up axis (see the top)
  const sphere = new THREE.SphereGeometry(0.1, 48, 24);
  const mesh = new THREE.Mesh(sphere, material);
  mesh.name = `game-beam-${system.name}`;
  mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), up);
  mesh.frustumCulled = false;
  group.add(mesh);
  disposables.push(sphere, material);
  return (seconds: number) => {
    const now = effectTime(seconds, loop);
    const lifespan = gameFunction(system.lifespan, { age: 0, system: 0, random: 0 });
    mesh.visible = now.main && now.at < lifespan;
    if (!mesh.visible) return;
    const inputs = { age: now.at / lifespan, system: now.system, random: 0 };
    along(emitterUp(system, now.system), mesh.position);
    const size = gameFunction(system.size, inputs) * unit;
    const stretch = system.scaleX ? gameFunction(system.scaleX, inputs) : 1;
    mesh.scale.set(size, size * stretch, size);
    material.uniforms['seconds'].value = now.at;
    material.uniforms['intensity'].value = gameFunction(system.intensity, inputs) * (pixel['exposed'] ? exposure : 1);
    material.uniforms['opacity'].value = gameFunction(system.alpha, inputs);
  };
}

/** The longest a system's particle lives, kept for each: a little more, for what lies between the places it was looked for at. */
const lasting = (lifespan: GameFunction): number => {
  const known = longest.get(lifespan) ?? mostOf(lifespan, 0) * 1.05;
  longest.set(lifespan, known);
  return known;
};
const longest = new WeakMap<GameFunction, number>();

/** A sprite of the effect alive at a moment: units up the effect from the marker, its offset across (units, in the
 * effect's frame: x up, y and z across), its age 0..1 and seconds alive, its random number. */
export interface Sprite { up: number, across: [number, number], age: number, seconds: number, random: number, emitter: number }

/**
 * A sprite system's particles alive at `seconds` (pure): an emitter of `count` particles sends them at the start of
 * "main", riding the path with the system age (the glows on the head, the flash at its start); a per-unit emitter
 * sheds them as it travels the path, each from a disc of the spray's radius round it, leaving in the spray's cone at
 * its speed (the sparks).
 */
export function spritesAlive(system: GameSystem, seconds: number, loop: { main: number, delay: number }): Sprite[] {
  const period = loop.main + loop.delay;
  const now = effectTime(seconds, loop);
  const out: Sprite[] = [];
  const [from, to] = system.path;
  for (const cycle of [now.cycle - 1, now.cycle]) {
    const start = cycle * period;
    system.emitters.forEach((emitter, e) => {
      if (emitter.count) {
        for (let n = 0; n < emitter.count; n++) {
          const random = hash(cycle, e, n);
          const alive = seconds - start;
          const lifespan = gameFunction(system.lifespan, { age: 0, system: 0, random });
          if (alive < 0 || alive >= lifespan) continue;
          const riding = Math.min(1, alive / loop.main);
          out.push({ up: from + (to - from) * riding, across: [0, 0], age: alive / lifespan, seconds: alive, random, emitter: e });
        }
        return;
      }
      if (!emitter.perUnit || to === from) return;
      const total = Math.floor(Math.abs(to - from) * emitter.perUnit);
      // Those born longer ago than any lives are not looked at
      const oldest = seconds - start - lasting(system.lifespan);
      for (let n = Math.max(0, Math.floor(oldest / loop.main * total)); n < total; n++) {
        const born = start + (n / total) * loop.main;
        const alive = seconds - born;
        if (alive < 0) break;
        const random = hash(cycle, e, n);
        const lifespan = gameFunction(system.lifespan, { age: 0, system: 0, random: hash(cycle, e, n, 1) });
        if (alive >= lifespan) continue;
        const speed = system.speed ? gameFunction(system.speed, { age: 0, system: 0, random: hash(cycle, e, n, 2) }) : 0;
        const spray = system.spray ?? { radius: 0, angle: 0 };
        const r = spray.radius * Math.sqrt(hash(cycle, e, n, 3)), at = hash(cycle, e, n, 4) * 2 * Math.PI;
        const tilt = hash(cycle, e, n, 5) * spray.angle * Math.PI / 180, turn = hash(cycle, e, n, 6) * 2 * Math.PI;
        const travel = speed * alive;
        out.push({
          up: from + (to - from) * (n / total) + Math.cos(tilt) * travel,
          across: [r * Math.cos(at) + Math.sin(tilt) * Math.cos(turn) * travel, r * Math.sin(at) + Math.sin(tilt) * Math.sin(turn) * travel],
          age: alive / lifespan, seconds: alive, random, emitter: e,
        });
      }
    });
  }
  return out;
}

/** A sprite system's vertex shader, with a fogged system's dimming or an unfogged one's (BEAM_FOG, NO_BEAM_FOG). */
export const spriteVertex = (fog: string) => /* glsl */ `
attribute vec3 center;   // the sprite's place, in the court file's axes
attribute vec4 shape;    // half width, half height, rotation (turns), unused
attribute vec4 tint;     // rgb (color x intensity), alpha
uniform vec3 axis;       // the effect's up
uniform float lying;     // 1: lying across the up (the marker's plane), 0: facing the camera
varying vec2 vUv;
varying vec4 vTint;
${CAMERA_FADE}
${fog}
void main() {
  float a = shape.z * 6.28318530718;
  vec2 corner = position.xy * shape.xy;
  corner = vec2(corner.x * cos(a) - corner.y * sin(a), corner.x * sin(a) + corner.y * cos(a));
  vec3 up = normalize(axis);
  vec3 side = normalize(abs(up.y) < 0.99 ? cross(up, vec3(0.0, 1.0, 0.0)) : cross(up, vec3(1.0, 0.0, 0.0)));
  vec3 other = cross(up, side);
  vec4 view = modelViewMatrix * vec4(center, 1.0);
  if (lying > 0.5) view = modelViewMatrix * vec4(center + side * corner.x + other * corner.y, 1.0);
  else view.xy += corner;
  gl_Position = projectionMatrix * view;
  vUv = uv;
  vec3 at = (modelMatrix * vec4(center, 1.0)).xyz;
  vTint = vec4(tint.rgb * beamFog(at), tint.a * cameraFade(at));
}`;

/** The generic particle pixel shader with one base picture: its color (or its red, for a red-only picture) times the tint. */
export const SPRITE_FRAGMENT = /* glsl */ `
uniform sampler2D base;
uniform float redOnly;
varying vec2 vUv;
varying vec4 vTint;
void main() {
  vec4 c = texture2D(base, vUv);
  vec4 picked = redOnly > 0.5 ? vec4(c.rrr, c.r) : c;
  gl_FragColor = vec4(picked.rgb * vTint.rgb, clamp(picked.a * vTint.a, 0.0, 1.0));
}`;

/** A particle's turn: the system's number of turns, or its function of the particle. */
const turnsOf = (system: GameSystem, inputs: Inputs): number => {
  if (typeof system.rotation === 'number') return system.rotation;
  return system.rotation ? gameFunction(system.rotation, inputs) : 0;
};

/** A sprite system (the sparks PS6, the flash PS5, the glows PS8-PS14): its particles as instances of one quad. */
function spritesOf(THREE: Three, system: GameSystem, up: Vector3, along: Along, picture: (name: string) => Texture, color: (name: string) => InstanceType<Three['Color']>,
  additive: Additive, group: InstanceType<Three['Group']>, disposables: { dispose(): void }[], loop: { main: number, delay: number }, unit: number, fade: Fade) {
  const most = system.emitters.reduce((n, e) => n + (e.count ?? Math.ceil(Math.abs(system.path[1] - system.path[0]) * (e.perUnit ?? 0))), 0) + 1;
  const quad = new THREE.PlaneGeometry(2, 2);
  const geometry = new THREE.InstancedBufferGeometry();
  geometry.index = quad.index;
  geometry.setAttribute('position', quad.getAttribute('position'));
  geometry.setAttribute('uv', quad.getAttribute('uv'));
  const center = new THREE.InstancedBufferAttribute(new Float32Array(most * 3), 3);
  const shape = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
  const tint = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
  geometry.setAttribute('center', center);
  geometry.setAttribute('shape', shape);
  geometry.setAttribute('tint', tint);
  geometry.instanceCount = 0;
  const pixel = system.pixel as { base?: string, red?: boolean };
  const fading = fade(system);
  const material = new THREE.ShaderMaterial({
    vertexShader: spriteVertex(fogOf(system, fading)), fragmentShader: SPRITE_FRAGMENT, ...additive,
    uniforms: {
      base: { value: picture(pixel.base ?? 'spark') }, redOnly: { value: pixel.red ? 1 : 0 },
      axis: { value: up.clone() }, lying: { value: system.billboard === 'marker' ? 1 : 0 },
      ...fading,
    },
  });
  const mesh = new THREE.Mesh(geometry, material);
  mesh.name = `game-beam-${system.name}`;
  mesh.userData[SORT_PLACE] = along(0, new THREE.Vector3()).toArray();
  mesh.frustumCulled = false;
  group.add(mesh);
  disposables.push(quad, geometry, material);
  const side = new THREE.Vector3(), other = new THREE.Vector3(), at = new THREE.Vector3();
  side.crossVectors(up, Math.abs(up.y) < 0.99 ? new THREE.Vector3(0, 1, 0) : new THREE.Vector3(1, 0, 0)).normalize();
  other.crossVectors(up, side);
  const [, , spriteWidth, spriteHeight] = system.sprite ?? [-1, -1, 2, 2];
  return (seconds: number) => {
    const now = effectTime(seconds, loop);
    const live = spritesAlive(system, seconds, loop).slice(0, most);
    live.forEach((p, i) => {
      const inputs = { age: p.age, system: now.system, random: p.random };
      along(p.up, at).addScaledVector(side, p.across[0] * unit).addScaledVector(other, p.across[1] * unit);
      center.setXYZ(i, at.x, at.y, at.z);
      const size = gameFunction(system.size, inputs) * (system.scale ? gameFunction(system.scale, inputs) : 1);
      const scaleX = system.scaleX ? gameFunction(system.scaleX, inputs) : 1;
      const scaleY = system.scaleY ? gameFunction(system.scaleY, inputs) : 1;
      const turns = turnsOf(system, inputs);
      shape.setXYZW(i, size * scaleX * (spriteWidth / 2) * unit, size * scaleY * (spriteHeight / 2) * unit, turns, 0);
      const c = color(system.emitters[p.emitter].color).multiplyScalar(gameFunction(system.intensity, inputs));
      tint.setXYZW(i, c.r, c.g, c.b, saturate(gameFunction(system.alpha, inputs)));
    });
    geometry.instanceCount = live.length;
    center.needsUpdate = shape.needsUpdate = tint.needsUpdate = true;
  };
}

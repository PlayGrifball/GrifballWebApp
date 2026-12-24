import { GameFunction, gameFunction, hash, SORT_PLACE } from './gameBeams';
import { FOG_VERTEX } from './gameFog';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Camera = InstanceType<Three['Camera']>;
type Triple = [number, number, number];

/** An emitter of an effect's particle system, as the render service writes it (effects.py's SYSTEMS). */
export interface EffectEmitter {
  /** Where particles start: in a sphere of `radius` (a sprayer), or on a plane of half-extents `axis` (local y, z). */
  shape: 'sprayer' | 'plane';
  radius?: GameFunction;
  axis?: Triple;
  /** The cone the particles leave in, about the effect's up, degrees. */
  angle: number;
  /** A start offset in the effect's local axes (x up), anywhere between the two. */
  offset?: [Triple, Triple];
  /** This emitter's own particle scale (else the system's). */
  scale?: GameFunction;
  /** Particles a second. */
  rate: number;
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
  size: GameFunction;
  scale?: GameFunction;
  scaleX?: number;
  scaleY?: number;
  rotation?: GameFunction;
  rotationRate?: GameFunction;
  intensity: number;
  alpha: GameFunction;
  alpha2?: number;
  tint?: { a: Triple, b: Triple };
  fades: { nearCutoff: number, nearRange: number, farRange: number, farCutoff: number };
  lodDropDistance: number;
  picture: string;
  frames: number;
  frameIndex: number;
  animationRate: number;
  blend: 'alpha' | 'additive';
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

/** A live particle: where it is in the effect's own frame (game units, x up the effect, y and z across), its age 0..1, its random numbers' seed. */
export interface Particle { at: Triple, age: number, seconds: number, seed: number, emitter: number }

const random = (seed: number, property: number) => hash(seed, property);
const value = (f: GameFunction | undefined, fallback: number, age: number, seed: number, property: number) =>
  f ? gameFunction(f, { age, system: 0, random: random(seed, property) }) : fallback;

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
  const r = value(emitter.radius, 0, 0, seed, 5) * Math.cbrt(random(seed, 6));
  const theta = random(seed, 7) * 2 * Math.PI, z = random(seed, 8) * 2 - 1, across = Math.sqrt(1 - z * z);
  return [start[0] + r * z, start[1] + r * across * Math.cos(theta), start[2] + r * across * Math.sin(theta)];
}

/**
 * The particles alive at `seconds` (pure: the same moment gives the same particles): each emitter's particles are born
 * at its rate, each living its own lifespan, leaving in the emitter's cone at its start speed, slowed by drag
 * (v(t) = v0 e^-kt) and pulled down (`down`: the world's down in the effect's frame) by 0.5 x the gravity multiplier
 * x the game's gravity (the particle simulation's step). The effect's FX scale (`shapeScale`) scales where they start,
 * not how they move (INFERRED: the particle shaders scale initial sizes and emission-shape offsets by the instance's
 * scale, not speeds, gravity or lifetimes). INFERRED: the flipbook runs `animationRate` of its frames a second.
 */
export function particlesOf(system: EffectSystem, seconds: number, gravity: number, down: Triple, shapeScale = 1): Particle[] {
  const out: Particle[] = [];
  const longest = Math.max(system.lifespan.min, system.lifespan.max);
  const pull = 0.5 * system.gravity * gravity;
  system.emitters.forEach((emitter, e) => {
    if (emitter.rate <= 0) return;
    const last = Math.floor(seconds * emitter.rate);
    const first = Math.max(0, Math.ceil((seconds - longest) * emitter.rate));
    for (let n = first; n <= last; n++) {
      const born = n / emitter.rate;
      const seed = hash(e, n) * 4294967296;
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
      const at = [0, 1, 2].map(i => start[i] + way[i] * v0 * glide + down[i] * pull * fall) as Triple;
      out.push({ at, age: alive / lifespan, seconds: alive, seed, emitter: e });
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
varying vec2 vUv;
varying vec4 vTint;
varying float vPhase;
void main() {
  float a = shape.z * 6.28318530718;
  vec2 corner = position.xy * shape.xy;
  corner = vec2(corner.x * cos(a) - corner.y * sin(a), corner.x * sin(a) + corner.y * cos(a));
  vec4 view = modelViewMatrix * vec4(center, 1.0);
  view.xy += corner;
  gl_Position = projectionMatrix * view;
  vUv = uv;
  vTint = tint;
  vPhase = shape.w;
  spriteFog((modelMatrix * vec4(center, 1.0)).xyz);
}`;

/** A flipbook frame (its grid of `columns` x `rows`) and the next, crossfaded by the phase (the particle shader's flipbook). */
export const EFFECT_FRAGMENT = /* glsl */ `
uniform sampler2D atlas;
uniform float frames, columns, rows, hazed;
varying vec3 vGameFog, vGameFogThrough;
varying vec2 vUv;
varying vec4 vTint;
varying float vPhase;
vec4 frameAt(float f, vec2 uv) {
  f = mod(f, frames);
  vec2 cell = vec2(mod(f, columns), floor(f / columns));
  return texture2D(atlas, (cell + vec2(uv.x, 1.0 - uv.y)) / vec2(columns, rows));
}
void main() {
  float p = fract(vPhase) * frames;
  float f = floor(p);
  vec4 c = mix(frameAt(f, vUv), frameAt(f + 1.0, vUv), p - f);
  // Light added to the scene is only dimmed by the fog; what covers the scene takes the fog's own light too
  gl_FragColor = vec4(c.rgb * vTint.rgb * vGameFogThrough + vGameFog * hazed, c.a * vTint.a);
}`;

/**
 * The map's effects (its waterfall) as the game plays them: each placed object's particles as instances of one quad,
 * facing the camera, through its flipbook. `exposure` multiplies their light as the game's camera exposure does. `fog` is
 * the scene's fog (gameFogUniforms), when it has one: none of these particles' tags say "no atmosphere fog". INFERRED: the
 * ones drawn over the scene take the fog's own light beside its dimming, as the scene behind them does.
 */
export function gameEffects(THREE: Three, effects: GameEffects, load: (url: string) => Texture, clock: () => number = () => performance.now() / 1000, exposure = 1,
  fog: Record<string, { value: unknown }> | null = null) {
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
    // The effect's frame in the file's axes: x its up, then two axes across
    const up = new THREE.Vector3(...placed.up).normalize();
    const across = new THREE.Vector3(...(placed.forward ?? [1, 0, 0]));
    across.sub(up.clone().multiplyScalar(across.dot(up)));
    if (across.lengthSq() < 1e-8) across.set(up.y, up.z, up.x).cross(up);
    across.normalize();
    const third = new THREE.Vector3().crossVectors(up, across);
    const worldDown = new THREE.Vector3(0, -1, 0);
    const down: Triple = [worldDown.dot(up), worldDown.dot(across), worldDown.dot(third)];
    const origin = new THREE.Vector3(...placed.position);
    // Sizes (and where particles start) in the effect's FX scale; how they move, and how far they show, in the game's units
    const meters = unit;
    const sized = unit * placed.fxScale;
    const color = new THREE.Color(...(system.color === 'primary' ? placed.primary : placed.secondary));

    const most = system.emitters.reduce((n, e) => n + Math.ceil(e.rate * Math.max(system.lifespan.min, system.lifespan.max)) + 2, 0);
    const geometry = new THREE.InstancedBufferGeometry();
    geometry.index = quad.index;
    geometry.setAttribute('position', quad.getAttribute('position'));
    geometry.setAttribute('uv', quad.getAttribute('uv'));
    const center = new THREE.InstancedBufferAttribute(new Float32Array(most * 3), 3);
    const shape = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
    const tint = new THREE.InstancedBufferAttribute(new Float32Array(most * 4), 4);
    for (const attribute of [center, shape, tint]) attribute.setUsage(THREE.DynamicDrawUsage);
    geometry.setAttribute('center', center);
    geometry.setAttribute('shape', shape);
    geometry.setAttribute('tint', tint);
    geometry.instanceCount = 0;
    const blending = system.blend === 'additive'
      ? { blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor }
      : { blending: THREE.NormalBlending };
    const material = new THREE.ShaderMaterial({
      vertexShader: effectVertex(fog !== null), fragmentShader: EFFECT_FRAGMENT, transparent: true, depthWrite: false, ...blending,
      uniforms: { ...fog, hazed: { value: system.blend === 'alpha' ? exposure : 0 }, atlas: { value: atlas }, frames: { value: system.frames }, columns: { value: picture.columns }, rows: { value: picture.rows } },
    });
    const mesh = new THREE.Mesh(geometry, material);
    mesh.name = `game-effect-${placed.effect}-${p}`;
    mesh.frustumCulled = false;
    mesh.userData[SORT_PLACE] = placed.position;
    group.add(mesh);
    disposables.push(geometry, material);

    const where = new THREE.Vector3();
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
      const live = particlesOf(system, clock(), effects.gravity, down, placed.fxScale);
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
        const light = system.intensity * exposure;
        const rgb = [0, 1, 2].map(i => (system.tint ? system.tint.a[i] + (system.tint.b[i] - system.tint.a[i]) * shade : 1) * [color.r, color.g, color.b][i] * light);
        const turns = value(system.rotation, 0, 0, particle.seed, 24) + value(system.rotationRate, 0, 0, particle.seed, 25) * particle.seconds;
        center.setXYZ(count, where.x, where.y, where.z);
        shape.setXYZW(count, size * (system.scaleX ?? 1), size * (system.scaleY ?? 1), turns, (system.frameIndex + system.animationRate * particle.seconds));
        tint.setXYZW(count, rgb[0], rgb[1], rgb[2], alpha);
        count++;
      }
      geometry.instanceCount = count;
      center.needsUpdate = shape.needsUpdate = tint.needsUpdate = true;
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

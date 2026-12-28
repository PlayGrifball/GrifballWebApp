import { GameFunction, gameFunction, hash, Inputs } from './gameBeams';
import { BehindUniforms, SOFT_EDGE_GLSL } from './gameSoftEdges';
import { GoalFlare, goalFlare, GoalLight, goalLight, GoalScreen, goalScreen, GoalShake, GoalWave, goalWave, shakeOf } from './gameGoalAir';
import { GoalSparks, sparkSize, SparkWorld, sparksOf } from './gameGoalSparks';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Triple = [number, number, number];

/**
 * What a goal sets off: the explosion Grifball's mode puts on the goal's plate as the ball goes in, and takes away 1.5 seconds later. It copies the
 * Forge object the map keeps far outside the court for it (labeled "user_mike"): the game's UNSC explosion, its largest, in the map's own two
 * colors and at its own scale. The render service writes it into the court file (environment.effects.models.goalExplosion).
 *
 * EXACT (effe 1192997229, its particles' tags and shaders, and the program's own particle code):
 * - Scale: the effect's 3 x the map's 1.5. A size is the tag's x the scale x its curve; a particle starts at the tag's place x the scale, and each
 *   moment goes speed x time x the scale, its speed itself the tag's, slowed by its drag and lifted or pulled by its share of the game's gravity.
 * - Way: the emitter's own turn on the object's marker, which is turned too, on the map's object, whose turn the mode keeps: across the court.
 * - Numbers: a particle has eight random numbers, and each property says which of them it draws on. Layers that share a seed share them all.
 * - Distance: how far the camera is, over the effect's scale and its range, sets sizes, and as the explosion begins how many particles there are.
 * - Order: the layers with the larger sort bias first. Fading: near the camera, far from it, seen edge on, and against what is solid.
 * With it: its light, wave, lens flare and kick to the camera (gameGoalAir.ts) and its sparks (gameGoalSparks.ts). Its scorch is not drawn: the game looks for a
 * place for it a unit along the way it faces (0.2 over the plate, across the court), where there is nothing.
 */
export interface GoalExplosion {
  unitMeters: number;
  /** What its lengths are multiplied by, and what its particles move. */
  scale: number;
  /** The effect's own part of the scale: the camera's distance is over it, then from the first to the second of the range (units). */
  effectScale: number;
  cameraRange: [number, number];
  /** Units a second, each second. */
  gravity: number;
  /**
   * Its versions by how far the camera is, in units (EXACT: the tag's lods): from which distance on each is played, and from the last on none is. The first
   * is all of it; the farther ones are fewer layers, the flash and the wave without their light, sparks, glint, kick and tint, then a few layers alone.
   */
  versions?: number[];
  /** The marker's height over the plate (units), and the way the emitters face (the map's axes). */
  marker: number;
  along: Triple;
  colors: { primary: Triple, secondary: Triple };
  /** How long it stands there, seconds. */
  seconds: number;
  systems: ExplosionSystem[];
  /** The dome of light it starts with: a ball of this radius. */
  flash: { radius: number, lifespan: number, near: Fade, far: Fade, edge: Fade, size: GameFunction, scale: GameFunction, intensity: GameFunction, alpha: GameFunction, palette: GameFunction, repeat: number, exposureAmount: number, depthFade: number, pictures: { base: string, palette: string } };
  light?: GoalLight;
  shake?: GoalShake;
  screen?: GoalScreen;
  wave?: GoalWave;
  flare?: GoalFlare;
  sparks?: GoalSparks[];
  /** The pictures these name, by id. */
  pictures?: Record<string, string>;
}

/** Where a fade has come to nothing, and how much further it is whole: units over the scale, or degrees off edge on. */
type Fade = [number, number];
/** A property, and which of the particle's eight random numbers it draws on. */
type Drawn = GameFunction & { by?: number };

/** Particles of one kind: sprites that all leave at once. */
export interface ExplosionSystem {
  name: string;
  /** `flow`: how what is in a frame moves to the next one's place. */
  pictures: { base: string, palette: string | null, flow: string | null };
  flowStrength: number;
  /** The flipbook's columns, rows and frames. */
  sheet: [number, number, number];
  /** Whether what is solid is told by the picture's red, not its alpha. */
  solidRed: boolean;
  /** The black, white and middle its brightness is drawn apart by. */
  levels: [number, number, number] | null;
  color: 'primary' | 'secondary';
  /** From which of the explosion's versions to which it is played; every one without. */
  versions?: [number, number];
  blend: 'add' | 'over';
  exposureAmount: number;
  depthFade: number;
  /** Those with more are drawn first. */
  sort: number;
  /** Whether it shares its random numbers with the others that say so. */
  synchronized: boolean;
  billboard: 'camera' | 'flight';
  /** Whether some are mirrored, across and up. */
  mirrored: [boolean, boolean];
  near: Fade;
  far: Fade;
  edge: Fade | null;
  /** How far toward the camera it is drawn. */
  toCamera: number;
  count: Drawn;
  /** No more than this. */
  most: number | null;
  /** The ring they start on, the angle off the emitter's way they leave at (degrees), and how far along that way the ring is. */
  radius: Drawn;
  angle: Drawn;
  from: number;
  center: number;
  gravity: Drawn;
  drag: number;
  lifespan: Drawn;
  speed: Drawn;
  size: Drawn;
  scale: Drawn;
  scaleX: Drawn;
  scaleY: Drawn;
  rotation: Drawn;
  intensity: Drawn;
  alpha: Drawn;
  /** What is less solid than this is gone. */
  burnt: Drawn;
  frame: Drawn;
  palette: Drawn;
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});

/** The court file's goal explosion, or null when it has none it could draw. */
export function readGoalExplosion(raw: unknown): GoalExplosion | null {
  const effects = record(record(raw)['effects']), own = record(effects['modelPictures']);
  const model = record(record(effects['models'])['goalExplosion']) as Partial<GoalExplosion>;
  const unitMeters = effects['unitMeters'];
  if (typeof unitMeters !== 'number' || !model.systems?.length || !model.flash || !model.colors || !model.scale || !model.seconds) return null;
  const picture = (id: string | null) => (id === null ? null : own[id] as string | undefined);
  const systems = model.systems.map(system => ({ ...system, pictures: { base: picture(system.pictures.base), palette: picture(system.pictures.palette), flow: picture(system.pictures.flow) } }));
  const flash = { ...model.flash, pictures: { base: picture(model.flash.pictures.base), palette: picture(model.flash.pictures.palette) } };
  if ([...systems, flash].some(part => Object.values(part.pictures).includes(undefined))) return null;
  // What else it does goes without what the file lacks a picture of
  const all = (ids: string[]) => ids.every(id => typeof own[id] === 'string');
  const { wave, flare, sparks } = model;
  return { ...model as GoalExplosion, pictures: own as Record<string, string>, wave: wave && all([wave.picture, wave.mask]) ? wave : undefined, flare: flare && all(flare.rings.map(ring => ring.picture)) ? flare : undefined,
    sparks: sparks?.filter(each => all([each.pictures.base, each.pictures.alpha])), unitMeters, systems: systems as ExplosionSystem[], flash: flash as GoalExplosion['flash'] };
}

/** An explosion that shows at a moment: how old it is (seconds) and where it stands, in the scene's meters. */
export interface Explosion { seed: number, since: number, at: Triple }

/** One particle now: where it is from the plate (units, the scene's axes), the way it flies, and how it looks. */
export interface Particle { at: Triple, going: Triple, width: number, height: number, turn: number, mirror: [number, number], frame: number, palette: number, intensity: number, alpha: number, burnt: number }

const plus = (a: Triple, b: Triple, by: number): Triple => [a[0] + b[0] * by, a[1] + b[1] * by, a[2] + b[2] * by];
const cross = (a: Triple, b: Triple): Triple => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

/** How far a camera is as the effect's properties have it: 0 up close to 1 at the end of its range. */
export function cameraInput(explosion: GoalExplosion, units: number): number {
  const [near, far] = explosion.cameraRange;
  return Math.min(1, Math.max(0, (units / explosion.effectScale - near) / (far - near)));
}

/** Which of its versions is seen from this far off, in units: 0 the whole one, and -1 for none. INFERRED: by the distance alone, at each moment (the tag has a time between its looks, 0.05 to 0.15 s). */
export function versionOf({ versions }: Pick<GoalExplosion, 'versions'>, units: number): number {
  if (!versions) return 0;
  const version = versions.filter(from => units >= from).length - 1;
  return version < versions.length - 1 ? version : -1;
}
/** Of its versions, the last with the flash and the wave. */
const LAST_WITH_FLASH = 1;

/**
 * A system's particles at a moment, the same ones each time the same explosion is watched. `born` and `camera`: how far the camera was as it began
 * and is now (cameraInput). `layer`: the system's place among them.
 */
export function particlesOf(explosion: GoalExplosion, layer: number, now: Explosion, born: number, camera: number): Particle[] {
  const system = explosion.systems[layer], { scale } = explosion, out: Particle[] = [];
  // The map's axes to the scene's: its up is y
  const along: Triple = [explosion.along[0], explosion.along[2], -explosion.along[1]], side = cross([0, 1, 0], along), up = cross(along, side);
  const count = Math.min(Math.floor(gameFunction(system.count, { age: 0, system: 0, random: 0, camera: born }) + 1e-6), system.most ?? Infinity);
  for (let i = 0; i < count; i++) {
    const any = (k: number) => hash(now.seed, system.synchronized ? 0 : layer + 1, i, k);
    const numbers = Array.from({ length: 8 }, (_, k) => any(k));
    const value = (f: Drawn, age: number) => gameFunction(f, { age, system: 0, random: numbers[f.by ?? 0], camera });
    const lifespan = Math.max(value(system.lifespan, 0), 0.01), age = now.since / lifespan;
    if (age >= 1) continue;
    const lean = value(system.angle, 0) * Math.PI / 180, round = any(8) * 2 * Math.PI, radius = value(system.radius, 0);
    const outward = plus(plus([0, 0, 0], side, Math.sin(round)), up, Math.cos(round));
    const speed = value(system.speed, 0), leaves = plus(plus([0, 0, 0], along, Math.cos(lean) * speed), outward, Math.sin(lean) * speed);
    // Slowed by its drag, and pulled by its share of gravity (less than none: it rises)
    const { drag } = system, t = now.since, kept = Math.exp(-drag * t), slowed = drag > 0 ? (1 - kept) / drag : t;
    const pull = -value(system.gravity, 0) * explosion.gravity, pulled = drag > 0 ? (t - slowed) / drag : t * t / 2;
    const start = plus(plus([0, explosion.marker, 0], along, system.from * scale), outward, radius * scale);
    const at = plus(plus(start, leaves, slowed * scale), [0, 1, 0], pull * pulled * scale);
    const size = value(system.size, age) * value(system.scale, age) * scale;
    out.push({
      at, going: plus(plus([0, 0, 0], leaves, kept), [0, 1, 0], pull * slowed), width: size * value(system.scaleX, age), height: size * value(system.scaleY, age), turn: value(system.rotation, age),
      mirror: [0, 1].map(k => (system.mirrored[k] && Math.floor(numbers[k] * 256) % 2 === 1 ? -1 : 1)) as [number, number],
      frame: value(system.frame, age), palette: value(system.palette, age), intensity: value(system.intensity, age), alpha: value(system.alpha, age), burnt: value(system.burnt, age),
    });
  }
  return out;
}

/** The fades every layer has (its vertex shader's own): `depth` along the view, in units over the scale. */
const FADES = /* glsl */ `
uniform vec2 nearFade, farFade, edgeFade;   // where it is nothing, how much further it is whole
float distanceFade(float depth) { return clamp((depth - nearFade.x) / nearFade.y, 0.0, 1.0) * clamp((farFade.x - depth) / farFade.y, 0.0, 1.0); }
float edgeOn(vec3 normal, vec3 away) { return clamp((90.0 - edgeFade.x - degrees(acos(min(abs(dot(normalize(normal), normalize(away))), 1.0)))) / edgeFade.y, 0.0, 1.0); }`;
const SPRITE_VERTEX = /* glsl */ `
attribute vec3 center, going;
attribute vec4 shape;     // half width, half height, turn (of a whole one), mirrored: 1 across, 2 up
attribute vec4 look;      // frame (0 to 1), palette, intensity, alpha
attribute float burnt;
uniform float lifted, toCamera, scaled;
varying vec2 vUv;
varying vec4 vLook;
varying float vBurnt, vViewZ;
${FADES}
void main() {
  vec4 view = viewMatrix * vec4(center, 1.0);
  view.xyz -= normalize(view.xyz) * toCamera;
  float fade = distanceFade(abs(view.z) / scaled);
  vec2 corner = position.xy + vec2(0.0, lifted);
  #ifdef FLIGHT
    vec3 along = normalize(mat3(viewMatrix) * going);
    vec3 across = normalize(cross(along, view.xyz));
    #ifdef EDGE
      fade *= edgeOn(cross(along, across), view.xyz);
    #endif
    view.xyz += along * corner.x * shape.x + across * corner.y * shape.y;
  #else
    float a = shape.z * 6.28318530718;
    view.xy += mat2(cos(a), sin(a), -sin(a), cos(a)) * (corner * shape.xy);
  #endif
  gl_Position = projectionMatrix * view;
  vec2 mirror = vec2(mod(shape.w, 2.0) > 0.5 ? -1.0 : 1.0, shape.w > 1.5 ? -1.0 : 1.0);
  vUv = 0.5 + vec2(position.x, -position.y) * 0.5 * mirror;
  vLook = vec4(look.xyz, look.w * fade);
  vBurnt = burnt;
  vViewZ = view.z;
}`;
/** From black, middle and white to nothing, half and all (the shaders' own). */
const LEVELS = /* glsl */ `
float drawnApart(float v, float black, float white) {
  float middle = (black + white) * 0.5;
  return v > middle ? 1.0 - clamp(white - v, 0.0, 1.0) : clamp((v - black) / max(middle - black, 1e-4), 0.0, 1.0) * (1.0 - white + middle);
}`;
const SPRITE_FRAGMENT = /* glsl */ `
uniform sampler2D base;
uniform vec3 sheet, tint;
uniform float exposed, exposureAmount;
#ifdef PALETTE
uniform sampler2D paletteMap;
#endif
#ifdef FLOW
uniform sampler2D flowMap;
uniform float flowStrength;
#endif
varying vec2 vUv;
varying vec4 vLook;
varying float vBurnt, vViewZ;
${SOFT_EDGE_GLSL}
${LEVELS}
vec2 cell(float n, vec2 uv) {
  float i = min(n, sheet.z - 1.0);
  return (vec2(mod(i, sheet.x), floor(i / sheet.x)) + clamp(uv, 0.004, 0.996)) / sheet.xy;
}
vec4 frameOf(float n, vec2 uv) { return texture2D(base, cell(n, uv)); }
#ifdef FLOW
vec2 flowOf(float n) { return (texture2D(flowMap, cell(n, vUv)).rg * 255.0 - 128.0) / 127.0 * flowStrength; }
#endif
float linear(float v) { return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4); }
void main() {
  float at = fract(vLook.x) * sheet.z, first = floor(at);
  #ifdef FLOW
    // What this frame has moves on toward the next one's place, and what the next has comes from this one's
    vec4 one = frameOf(first, vUv - flowOf(first) * (at - first)), next = frameOf(first + 1.0, vUv + flowOf(first + 1.0) * (1.0 - at + first));
  #else
    vec4 one = frameOf(first, vUv), next = frameOf(first + 1.0, vUv);
  #endif
  float bright = mix(linear(one.r), linear(next.r), at - first);
  #ifdef SOLID_RED
    float solid = bright;
  #else
    float solid = mix(one.a, next.a, at - first);
  #endif
  #ifdef PALETTE
    vec3 color = texture2D(paletteMap, vec2(bright, vLook.y)).rgb;
  #else
    vec3 color = vec3(bright);
  #endif
  #ifdef LEVELS_BLACK
    float level = dot(color, vec3(0.2125, 0.7154, 0.0721));
    float apart = level > LEVELS_MIDDLE ? 0.5 + 0.5 * (level - LEVELS_MIDDLE) / (LEVELS_WHITE - LEVELS_MIDDLE) : 0.5 * max(level - LEVELS_BLACK, 0.0) / (LEVELS_MIDDLE - LEVELS_BLACK);
    color *= level > 0.0 ? min(apart, 1.0) / level : 1.0;
  #endif
  // The camera's exposure comes later, over the whole picture: what of it this does not take is taken off here
  gl_FragColor = vec4(color * tint * vLook.z * mix(1.0, exposed, exposureAmount) / exposed, clamp(drawnApart(solid * vLook.w * softEdge(vViewZ), vBurnt, 1.0), 0.0, 1.0));
}`;
const FLASH_VERTEX = /* glsl */ `
uniform float scaled;
varying vec2 vUv;
varying float vViewZ, vFade;
${FADES}
void main() {
  vUv = uv;
  vec4 view = modelViewMatrix * vec4(position, 1.0), middle = modelViewMatrix * vec4(0.0, 0.0, 0.0, 1.0);
  vFade = distanceFade(abs(middle.z) / scaled) * edgeOn(normalMatrix * normal, middle.xyz);
  vViewZ = view.z;
  gl_Position = projectionMatrix * view;
}`;
const FLASH_FRAGMENT = /* glsl */ `
uniform sampler2D base, paletteMap;
uniform vec3 tint;
uniform float repeated, aged, strength, alpha, exposed, exposureAmount;
varying vec2 vUv;
varying float vViewZ, vFade;
${SOFT_EDGE_GLSL}
void main() {
  vec3 color = texture2D(paletteMap, vec2(texture2D(base, vUv * repeated).r, aged)).rgb * tint * strength;
  gl_FragColor = vec4(color * mix(1.0, exposed, exposureAmount) / exposed, clamp(alpha * vFade * softEdge(vViewZ), 0.0, 1.0));
}`;

/** A spark: a sheet between its way and across it, by how level the camera looks at it (the game's own mix). */
const SPARK_VERTEX = /* glsl */ `
attribute vec3 center, going;
attribute vec3 look;      // width, height, alpha
varying vec2 vUv;
varying float vAlpha;
void main() {
  vec3 seen = normalize(center - cameraPosition), way = normalize(going + vec3(0.0, 1e-9, 0.0)), aside = cross(way, seen);
  vec3 right = mix(way, aside, seen.y), up = mix(aside, way, seen.y);
  gl_Position = projectionMatrix * viewMatrix * vec4(center + right * position.x * 0.5 * look.x + up * position.y * 0.5 * look.y, 1.0);
  vUv = vec2(0.5 + position.x * 0.5, 0.5 - position.y * 0.5);
  vAlpha = look.z;
}`;
const SPARK_FRAGMENT = /* glsl */ `
uniform sampler2D base, alphaMap;
uniform vec3 tint;
uniform float exposed, exposureAmount;
varying vec2 vUv;
varying float vAlpha;
void main() {
  gl_FragColor = vec4(texture2D(base, vUv).rgb * tint * mix(1.0, exposed, exposureAmount) / exposed, clamp(texture2D(alphaMap, vUv).r * vAlpha, 0.0, 1.0));
}`;
const smooth = (x: number): number => { const t = Math.min(1, Math.max(0, x)); return t * t * (3 - 2 * t); };

/** Mirrored across is 1, up is 2, as the shader takes them. */
const mirrorsIn = ([across, up]: [number, number]): number => (across < 0 ? 1 : 0) + (up < 0 ? 2 : 0);

/** How much of a spark is seen this far off, in units over the scale. */
const sparkFade = ({ near, far }: GoalSparks, away: number): number => (near ? smooth((away - near[0]) / near[1]) : 1) * smooth((far[0] - away) / far[1]);

/** The most explosions at once: one goal ends the round long before the next. */
const MOST = 2;

/** Draws the explosions it is told of (show). `view` is what stands behind them and the camera's exposure. */
export function gameGoalExplosion(THREE: Three, explosion: GoalExplosion, load: (url: string) => Texture, view: { behind: BehindUniforms, exposed: { value: number }, perGameValue?: number }) {
  const group = new THREE.Group(), unit = explosion.unitMeters;
  group.name = 'goal-explosion';
  const loaded = new Map<string, Texture>();
  const picture = (url: string, colors: boolean, repeats: boolean) => {
    const known = loaded.get(url);
    if (known) return known;
    const texture = load(url);
    texture.flipY = false;
    texture.colorSpace = colors ? THREE.SRGBColorSpace : THREE.NoColorSpace;
    texture.wrapS = texture.wrapT = repeats ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
    loaded.set(url, texture);
    return texture;
  };
  const quad = new THREE.PlaneGeometry(2, 2);
  const tinted = (color: Triple) => ({ value: new THREE.Vector3(...color) });
  const pair = (fade: Fade | null) => ({ value: new THREE.Vector2(...(fade ?? [0, 1])) }), scaled = explosion.scale * unit;
  const shared = { ...view.behind, exposed: view.exposed, scaled: { value: scaled } };
  const fades = (of: { near: Fade, far: Fade, edge: Fade | null }) => ({ nearFade: pair(of.near), farFade: pair(of.far), edgeFade: pair(of.edge) });
  const kinds = explosion.systems.map(system => {
    const geometry = new THREE.InstancedBufferGeometry(), most = Math.min(Math.ceil(Math.max(system.count.min, system.count.max)), system.most ?? Infinity) * MOST;
    geometry.index = quad.index;
    geometry.setAttribute('position', quad.getAttribute('position'));
    geometry.instanceCount = 0;
    const attribute = (name: string, size: number) => {
      const made = new THREE.InstancedBufferAttribute(new Float32Array(most * size), size);
      made.setUsage(THREE.DynamicDrawUsage);
      geometry.setAttribute(name, made);
      return made;
    };
    const own = { center: attribute('center', 3), going: attribute('going', 3), shape: attribute('shape', 4), look: attribute('look', 4), burnt: attribute('burnt', 1) };
    const { levels, pictures } = system, fixed = (n: number) => n.toFixed(6);
    const material = new THREE.ShaderMaterial({
      name: `goal-${system.name}`, vertexShader: SPRITE_VERTEX, fragmentShader: SPRITE_FRAGMENT, transparent: true, depthWrite: false, side: THREE.DoubleSide,
      defines: {
        ...(system.billboard === 'flight' ? { FLIGHT: '' } : {}), ...(system.edge ? { EDGE: '' } : {}), ...(pictures.flow ? { FLOW: '' } : {}), ...(pictures.palette ? { PALETTE: '' } : {}), ...(system.solidRed ? { SOLID_RED: '' } : {}),
        ...(levels ? { LEVELS_BLACK: fixed(levels[0]), LEVELS_WHITE: fixed(levels[1]), LEVELS_MIDDLE: fixed(levels[2]) } : {}),
      },
      ...(system.blend === 'add' ? { blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor } : {}),
      uniforms: {
        ...shared, base: { value: picture(pictures.base, false, false) }, ...(pictures.palette ? { paletteMap: { value: picture(pictures.palette, false, false) } } : {}),
        ...(pictures.flow ? { flowMap: { value: picture(pictures.flow, false, false) }, flowStrength: { value: system.flowStrength } } : {}),
        ...fades(system), toCamera: { value: system.toCamera * scaled }, sheet: { value: new THREE.Vector3(...system.sheet) }, tint: tinted(explosion.colors[system.color]), exposureAmount: { value: system.exposureAmount }, softRange: { value: system.depthFade * scaled }, lifted: { value: system.center * 2 },
      },
    });
    const mesh = new THREE.Mesh(geometry, material);
    mesh.name = material.name;
    mesh.frustumCulled = false;
    mesh.renderOrder = 20 - system.sort;
    group.add(mesh);
    return { system, geometry, material, own };
  });
  const { flash } = explosion, ball = new THREE.SphereGeometry(flash.radius, 32, 20);
  const domes = Array.from({ length: MOST }, () => {
    const dome = new THREE.Mesh(ball, new THREE.ShaderMaterial({
      name: 'goal-flash', vertexShader: FLASH_VERTEX, fragmentShader: FLASH_FRAGMENT, transparent: true, depthWrite: false, side: THREE.DoubleSide,
      blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor,
      uniforms: {
        ...shared, base: { value: picture(flash.pictures.base, false, true) }, paletteMap: { value: picture(flash.pictures.palette, true, false) }, tint: tinted(explosion.colors.primary),
        repeated: { value: flash.repeat }, exposureAmount: { value: flash.exposureAmount }, softRange: { value: flash.depthFade * scaled }, ...fades(flash), aged: { value: 0 }, strength: { value: 0 }, alpha: { value: 0 },
      },
    }));
    dome.name = 'goal-flash';
    dome.visible = false;
    dome.renderOrder = 32;
    group.add(dome);
    return dome;
  });
  // The map's axes to the scene's, and the marker's own: it stands forward up
  const along: Triple = [explosion.along[0], explosion.along[2], -explosion.along[1]], left = cross(along, [0, 1, 0]);
  const look = { scale: explosion.scale, unit, color: explosion.colors.primary, along }, named = (id: string) => (explosion.pictures ?? {})[id];
  const light = explosion.light ? goalLight(THREE, explosion.light, { ...look, perGameValue: view.perGameValue ?? 1 }) : null;
  const wave = explosion.wave ? goalWave(THREE, explosion.wave, look, { bends: picture(named(explosion.wave.picture), false, true), mask: picture(named(explosion.wave.mask), false, true) }, view.behind) : null;
  const flare = explosion.flare ? goalFlare(THREE, explosion.flare, look, id => picture(named(id), true, false), view.behind) : null;
  const screen = explosion.screen ? goalScreen(THREE, explosion.screen, look, view.behind) : null;
  if (light) group.add(light.lamp);
  if (flare) group.add(flare.group);
  const showers = (explosion.sparks ?? []).map((sparks, index) => {
    const geometry = new THREE.InstancedBufferGeometry();
    geometry.index = quad.index;
    geometry.setAttribute('position', quad.getAttribute('position'));
    geometry.instanceCount = 0;
    const attribute = (name: string, size: number) => {
      const made = new THREE.InstancedBufferAttribute(new Float32Array(sparks.most * size), size);
      made.setUsage(THREE.DynamicDrawUsage);
      geometry.setAttribute(name, made);
      return made;
    };
    const own = { center: attribute('center', 3), going: attribute('going', 3), look: attribute('look', 3) };
    const material = new THREE.ShaderMaterial({
      name: `goal-${sparks.name}`, vertexShader: SPARK_VERTEX, fragmentShader: SPARK_FRAGMENT, transparent: true, depthWrite: false, side: THREE.DoubleSide,
      blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor,
      uniforms: { exposed: view.exposed, exposureAmount: { value: sparks.exposureAmount }, base: { value: picture(named(sparks.pictures.base), true, false) }, alphaMap: { value: picture(named(sparks.pictures.alpha), false, false) }, tint: { value: new THREE.Vector3(...explosion.colors.primary).multiplyScalar(sparks.intensity) } },
    });
    const mesh = new THREE.Mesh(geometry, material);
    mesh.name = material.name;
    mesh.frustumCulled = false;
    mesh.renderOrder = 20;
    group.add(mesh);
    // Their own axes in the scene's
    const axes: Triple[] = sparks.turned ? [along, left, [0, -1, 0]] : [[0, 1, 0], left, along];
    const world: SparkWorld = { scale: explosion.scale, gravity: explosion.gravity, up: sparks.turned ? [0, 0, -1] : [1, 0, 0] };
    return { sparks, geometry, material, own, axes, world, index, flights: new Map<number, ReturnType<typeof sparksOf>>() };
  });
  /** An explosion with how far the camera was as it began and is now, and which of its versions that shows. */
  type Seen = Explosion & { born: number, version: number, camera: number };
  let shown: Seen[] = [];
  /** How far the camera was as each explosion began: what sets how many particles it has. */
  const begun = new Map<number, number>();
  const showSparks = (now: Explosion | undefined, eye: { x: number, y: number, z: number }) => {
    for (const { sparks, geometry, own, axes, world, index, flights } of showers) {
      geometry.instanceCount = 0;
      if (!now) {
        flights.clear();
        continue;
      }
      const flight = flights.get(now.seed) ?? sparksOf(sparks, now.seed + index, world, explosion.marker);
      flights.set(now.seed, flight);
      const marker: Triple = [now.at[0], now.at[1] + explosion.marker * unit, now.at[2]];
      const [near, far] = sparks.cameraRange ?? [0, 1], distance = Math.hypot(eye.x - marker[0], eye.y - marker[1], eye.z - marker[2]) / unit;
      const camera = Math.min(1, Math.max(0, (distance / explosion.effectScale - near) / (far - near)));
      let count = 0;
      for (const spark of flight(now.since)) {
        const place = (v: Triple, by: number, from: Triple) => axes.reduce<Triple>((sum, axis, i) => plus(sum, axis, v[i] * by), from);
        const middle = place(spark.at, unit, marker), away = Math.hypot(eye.x - middle[0], eye.y - middle[1], eye.z - middle[2]) / unit / explosion.scale;
        const [width, height] = sparkSize(sparks, spark, camera);
        own.center.setXYZ(count, ...middle);
        own.going.setXYZ(count, ...place(spark.going, 1, [0, 0, 0]));
        own.look.setXYZ(count, width * unit, height * unit, sparkFade(sparks, away));
        count++;
      }
      geometry.instanceCount = count;
      for (const attribute of Object.values(own)) attribute.needsUpdate = true;
    }
  };
  const showParticles = (current: readonly Seen[]) => {
    for (const [layer, { system, geometry, own }] of kinds.entries()) {
      let count = 0;
      const [first, last] = system.versions ?? [0, Infinity];
      for (const now of current.filter(({ version }) => version >= first && version <= last)) for (const p of particlesOf(explosion, layer, now, now.born, now.camera)) {
        own.center.setXYZ(count, now.at[0] + p.at[0] * unit, now.at[1] + p.at[1] * unit, now.at[2] + p.at[2] * unit);
        own.going.setXYZ(count, ...p.going);
        own.shape.setXYZW(count, p.width * unit, p.height * unit, p.turn, mirrorsIn(p.mirror));
        own.look.setXYZW(count, p.frame, p.palette, p.intensity, p.alpha);
        own.burnt.setX(count, p.burnt);
        count++;
      }
      geometry.instanceCount = count;
      for (const attribute of Object.values(own)) attribute.needsUpdate = true;
    }
  };
  const showFlashes = (current: readonly Seen[]) => {
    domes.forEach((dome, i) => {
      const now = current.filter(({ version }) => version >= 0 && version <= LAST_WITH_FLASH).at(i), age = now ? now.since / flash.lifespan : 1;
      dome.visible = now !== undefined && age < 1;
      if (!now || age >= 1) return;
      const inputs: Inputs = { age, system: 0, random: 0, camera: now.camera }, { uniforms } = dome.material;
      uniforms['aged'].value = gameFunction(flash.palette, inputs);
      uniforms['strength'].value = gameFunction(flash.intensity, inputs);
      uniforms['alpha'].value = gameFunction(flash.alpha, inputs);
      dome.position.set(now.at[0], now.at[1] + explosion.marker * unit, now.at[2]);
      dome.scale.setScalar(gameFunction(flash.size, inputs) * gameFunction(flash.scale, inputs) * explosion.scale * unit);
    });
  };
  /** The newest one's age and its marker's place, while it is seen in one of its versions up to this one. */
  const newest = (upTo = 0) => {
    const last = shown.at(-1);
    return last && last.version >= 0 && last.version <= upTo ? { since: last.since, at: [last.at[0], last.at[1] + explosion.marker * unit, last.at[2]] as Triple } : undefined;
  };
  return {
    group,
    seconds: explosion.seconds,
    /** What bends the picture as drawn so far: drawn over the court, when there is any. */
    over: { any: () => wave?.any() ?? false, draw: (...args: Parameters<NonNullable<typeof wave>['draw']>) => wave?.draw(...args) },
    /** What blurs the whole picture as drawn so far, after `wash` has looked through the camera. */
    blur: { any: () => screen?.any() ?? false, draw: (...args: Parameters<NonNullable<typeof screen>['draw']>) => screen?.draw(...args) },
    /** How far (0 to 1) the finished picture goes toward which color, through this camera now. */
    wash: (camera: InstanceType<Three['Camera']>) => ({ color: explosion.colors.primary, share: screen?.show(newest(), camera) ?? 0 }),
    /** The kick to a camera now, for one frame: how far it moves (the scene's meters) and turns (radians), each any way; 0 when there is none. */
    kick(eye: InstanceType<Three['Vector3']>, aim: InstanceType<Three['Vector3']>): { moves: number, turns: number } {
      const { shake } = explosion;
      const strongest = !shake ? 0 : Math.max(0, ...shown.filter(now => now.version === 0).map(now => {
        const to = new THREE.Vector3(...now.at).sub(eye);
        return shakeOf(shake, explosion.scale, now.since, to.length() / unit, to.angleTo(aim));
      }));
      const amount = strongest * (shake?.amount ?? 0);
      return { moves: amount * unit, turns: amount };
    },
    /** Shows these and no other, seen from `eye` (the scene's meters). */
    show(explosions: readonly Explosion[], eye: { x: number, y: number, z: number }) {
      const current = explosions.slice(0, MOST).map(now => {
        const units = Math.hypot(eye.x - now.at[0], eye.y - now.at[1] - explosion.marker * unit, eye.z - now.at[2]) / unit, camera = cameraInput(explosion, units);
        if (!begun.has(now.seed)) begun.set(now.seed, camera);
        return { ...now, camera, born: begun.get(now.seed) ?? camera, version: versionOf(explosion, units) };
      });
      for (const seed of [...begun.keys()]) if (!current.some(now => now.seed === seed)) begun.delete(seed);
      shown = current;
      // The light, the wave, the glint and the sparks are the newest one's: a goal ends the round long before the next
      const last = current.at(-1), marker = newest();
      light?.show(marker, new THREE.Vector3(eye.x, eye.y, eye.z));
      wave?.show(newest(LAST_WITH_FLASH), last?.camera ?? 0);
      flare?.show(marker);
      showSparks(marker && last, eye);
      showParticles(current);
      showFlashes(current);
    },
    dispose() {
      quad.dispose();
      ball.dispose();
      for (const { geometry, material } of kinds) {
        geometry.dispose();
        material.dispose();
      }
      for (const { geometry, material } of showers) {
        geometry.dispose();
        material.dispose();
      }
      wave?.dispose();
      screen?.dispose();
      flare?.dispose();
      light?.lamp.dispose();
      for (const dome of domes) dome.material.dispose();
      for (const texture of loaded.values()) texture.dispose();
    },
  };
}

export type GoalExplosions = ReturnType<typeof gameGoalExplosion>;

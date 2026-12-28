import { GameFunction, gameFunction, hash, Inputs } from './gameBeams';
import { BehindUniforms, SOFT_EDGE_GLSL } from './gameSoftEdges';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Triple = [number, number, number];

/**
 * What a goal sets off: the explosion Grifball's mode puts on the goal's plate as the ball goes in, and takes away 1.5 seconds later. It copies the
 * Forge object the map keeps far outside the court for it (labeled "user_mike"): the game's UNSC explosion, its largest, in the map's own two
 * colors and at its own scale. The render service writes it into the court file (environment.effects.models.goalExplosion).
 *
 * EXACT (effe 1192997229, its particles' tags and pixel shaders): every system's count, life, size, way, speed and fading; the fire's color, a
 * frame of its flipbook looked up in a palette that moves with the particle's age, times the map's color; what of it burns away. INFERRED: that the effect's own scale and the
 * map's multiply; that it stands up from the plate. Not drawn: the lens flare, the scorch on the plate, the wave that bends the picture, the sparks and the kick to the camera.
 */
export interface GoalExplosion {
  unitMeters: number;
  /** What its lengths and speeds are multiplied by. */
  scale: number;
  colors: { primary: Triple, secondary: Triple };
  /** How long it stands there, seconds. */
  seconds: number;
  systems: ExplosionSystem[];
  /** The dome of light it starts with: a ball of this radius. */
  flash: { radius: number, lifespan: number, size: number, scale: GameFunction, intensity: GameFunction, alpha: GameFunction, palette: GameFunction, repeat: number, exposureAmount: number, depthFade: number, pictures: { base: string, palette: string } };
}

/** Particles of one kind: sprites that all leave at once. */
export interface ExplosionSystem {
  name: string;
  pictures: { base: string, palette: string | null };
  /** The flipbook's columns, rows and frames. */
  sheet: [number, number, number];
  /** Whether what is solid is told by the picture's red, not its alpha. */
  solidRed: boolean;
  /** The black, white and middle its brightness is drawn apart by. */
  levels: [number, number, number] | null;
  color: 'primary' | 'secondary';
  blend: 'add' | 'over';
  exposureAmount: number;
  depthFade: number;
  /** Those with more are drawn first. */
  sort: number;
  billboard: 'camera' | 'flight';
  count: number;
  /** The tube they start from, the cone they leave in (degrees) and how far up it starts. */
  radius: number;
  angle: number;
  up: number;
  center: number;
  gravity: number;
  drag: number;
  lifespan: GameFunction;
  speed: GameFunction;
  size: GameFunction;
  scale: GameFunction;
  scaleX: GameFunction;
  scaleY: GameFunction;
  rotation: GameFunction;
  intensity: GameFunction;
  alpha: GameFunction;
  /** What is less solid than this is gone. */
  burnt: GameFunction;
  frame: GameFunction;
  palette: GameFunction;
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});

/** The court file's goal explosion, or null when it has none it could draw. */
export function readGoalExplosion(raw: unknown): GoalExplosion | null {
  const effects = record(record(raw)['effects']), own = record(effects['modelPictures']);
  const model = record(record(effects['models'])['goalExplosion']) as Partial<GoalExplosion>;
  const unitMeters = effects['unitMeters'];
  if (typeof unitMeters !== 'number' || !model.systems?.length || !model.flash || !model.colors || !model.scale || !model.seconds) return null;
  const picture = (id: string | null) => (id === null ? null : own[id] as string | undefined);
  const systems = model.systems.map(system => ({ ...system, pictures: { base: picture(system.pictures.base), palette: picture(system.pictures.palette) } }));
  const flash = { ...model.flash, pictures: { base: picture(model.flash.pictures.base), palette: picture(model.flash.pictures.palette) } };
  if ([...systems, flash].some(part => part.pictures.base === undefined || part.pictures.palette === undefined)) return null;
  return { ...model as GoalExplosion, unitMeters, systems: systems as ExplosionSystem[], flash: flash as GoalExplosion['flash'] };
}

/** An explosion that shows at a moment: how old it is (seconds) and where it stands, in the scene's meters. */
export interface Explosion { seed: number, since: number, at: Triple }

/** The scene's own: half of what the simulation's gravity takes off a speed a second, in units (effects.py). */
const FALLS = 3.2174 / 2;
/** The emitter's place over the object's, in units. */
const MARKER_UP = 0.2;

/** One particle now: where it is from the explosion's foot (units, y up), the way it flies, and how it looks. */
export interface Particle { at: Triple, going: Triple, width: number, height: number, turn: number, mirror: number, frame: number, palette: number, intensity: number, alpha: number, burnt: number }

/** A system's particles at a moment, the same ones each time the same explosion is watched. */
export function particlesOf(system: ExplosionSystem, now: Explosion, scale: number): Particle[] {
  const out: Particle[] = [];
  for (let i = 0; i < system.count; i++) {
    const any = (k: number) => hash(now.seed, system.sort + 100, i, k);
    const born: Inputs = { age: 0, system: 0, random: any(0) };
    const lifespan = gameFunction(system.lifespan, born), age = now.since / lifespan;
    if (age >= 1) continue;
    const of = (f: GameFunction, k: number) => gameFunction(f, { age, system: 0, random: any(k) });
    const lean = system.angle * Math.PI / 180 * (system.angle < 90 ? Math.sqrt(any(1)) : 1), round = (i + any(2)) / system.count * 2 * Math.PI, start = any(3) * 2 * Math.PI;
    const way: Triple = [Math.sin(lean) * Math.cos(round), Math.cos(lean), Math.sin(lean) * Math.sin(round)];
    const slowed = system.drag > 0 ? (1 - Math.exp(-system.drag * now.since)) / system.drag : now.since;
    const far = gameFunction(system.speed, { ...born, random: any(4) }) * slowed * scale;
    const fallen = system.drag > 0 ? system.gravity * FALLS * (now.since - slowed) / system.drag : system.gravity * FALLS * now.since ** 2 / 2;
    const size = of(system.size, 5) * of(system.scale, 6) * scale, tube = system.radius * scale;
    out.push({
      at: [Math.cos(start) * tube + way[0] * far, (system.up + MARKER_UP) * scale + way[1] * far - fallen, Math.sin(start) * tube + way[2] * far],
      going: way, width: size * of(system.scaleX, 7), height: size * of(system.scaleY, 8), turn: of(system.rotation, 9), mirror: any(10) < 0.5 ? -1 : 1,
      frame: of(system.frame, 11), palette: of(system.palette, 12), intensity: of(system.intensity, 13), alpha: of(system.alpha, 14), burnt: of(system.burnt, 15),
    });
  }
  return out;
}

const SPRITE_VERTEX = /* glsl */ `
attribute vec3 center, going;
attribute vec4 shape;     // half width, half height, turn (of a whole one), mirrored
attribute vec4 look;      // frame (0 to 1), palette, intensity, alpha
attribute float burnt;
uniform float lifted;
varying vec2 vUv;
varying vec4 vLook;
varying float vBurnt, vViewZ;
void main() {
  vec4 view = viewMatrix * vec4(center, 1.0);
  vec2 corner = position.xy + vec2(0.0, lifted);
  float a = shape.z * 6.28318530718;
  #ifdef FLIGHT
    vec3 along = normalize(mat3(viewMatrix) * going);
    vec3 across = normalize(cross(along, normalize(-view.xyz)) + vec3(1e-6, 0.0, 0.0));
    view.xyz += along * corner.x * shape.x + across * corner.y * shape.y;
  #else
    view.xy += mat2(cos(a), sin(a), -sin(a), cos(a)) * (corner * shape.xy);
  #endif
  gl_Position = projectionMatrix * view;
  vUv = vec2(0.5 + position.x * 0.5 * shape.w, 0.5 - position.y * 0.5);
  vLook = look;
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
varying vec2 vUv;
varying vec4 vLook;
varying float vBurnt, vViewZ;
${SOFT_EDGE_GLSL}
${LEVELS}
vec4 frameOf(float n) {
  float i = min(n, sheet.z - 1.0);
  return texture2D(base, (vec2(mod(i, sheet.x), floor(i / sheet.x)) + clamp(vUv, 0.004, 0.996)) / sheet.xy);
}
float linear(float v) { return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4); }
void main() {
  float at = fract(vLook.x) * sheet.z, first = floor(at);
  vec4 one = frameOf(first), next = frameOf(first + 1.0);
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
  gl_FragColor = vec4(color * tint * vLook.z * mix(1.0, exposed, exposureAmount) / exposed, clamp(drawnApart(solid * vLook.w, vBurnt, 1.0), 0.0, 1.0) * softEdge(vViewZ));
}`;
const FLASH_VERTEX = /* glsl */ `
varying vec2 vUv;
varying vec3 vFacing, vAway;
varying float vViewZ;
void main() {
  vUv = uv;
  vec4 view = modelViewMatrix * vec4(position, 1.0);
  vFacing = normalMatrix * normal;
  vAway = -view.xyz;
  vViewZ = view.z;
  gl_Position = projectionMatrix * view;
}`;
const FLASH_FRAGMENT = /* glsl */ `
uniform sampler2D base, paletteMap;
uniform vec3 tint;
uniform float repeated, aged, strength, alpha, exposed, exposureAmount;
varying vec2 vUv;
varying vec3 vFacing, vAway;
varying float vViewZ;
${SOFT_EDGE_GLSL}
void main() {
  vec3 color = texture2D(paletteMap, vec2(texture2D(base, vUv * repeated).r, aged)).rgb * tint * strength;
  // Clear where it is seen edge on: from 10 degrees of it, gone at 20 more
  float facing = abs(dot(normalize(vFacing), normalize(vAway)));
  gl_FragColor = vec4(color * mix(1.0, exposed, exposureAmount) / exposed, clamp(alpha * smoothstep(0.17, 0.5, facing) * softEdge(vViewZ), 0.0, 1.0));
}`;

/** The most explosions at once: one goal ends the round long before the next. */
const MOST = 2;

/** Draws the explosions it is told of (show). `view` is what stands behind them and the camera's exposure. */
export function gameGoalExplosion(THREE: Three, explosion: GoalExplosion, load: (url: string) => Texture, view: { behind: BehindUniforms, exposed: { value: number } }) {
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
  const shared = { ...view.behind, exposed: view.exposed };
  const kinds = explosion.systems.map(system => {
    const geometry = new THREE.InstancedBufferGeometry(), most = system.count * MOST;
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
        ...(system.billboard === 'flight' ? { FLIGHT: '' } : {}), ...(pictures.palette ? { PALETTE: '' } : {}), ...(system.solidRed ? { SOLID_RED: '' } : {}),
        ...(levels ? { LEVELS_BLACK: fixed(levels[0]), LEVELS_WHITE: fixed(levels[1]), LEVELS_MIDDLE: fixed(levels[2]) } : {}),
      },
      ...(system.blend === 'add' ? { blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor } : {}),
      uniforms: {
        ...shared, base: { value: picture(pictures.base, false, false) }, ...(pictures.palette ? { paletteMap: { value: picture(pictures.palette, false, false) } } : {}),
        sheet: { value: new THREE.Vector3(...system.sheet) }, tint: tinted(explosion.colors[system.color]), exposureAmount: { value: system.exposureAmount }, softRange: { value: system.depthFade * unit }, lifted: { value: system.center * 2 },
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
        repeated: { value: flash.repeat }, exposureAmount: { value: flash.exposureAmount }, softRange: { value: flash.depthFade * unit }, aged: { value: 0 }, strength: { value: 0 }, alpha: { value: 0 },
      },
    }));
    dome.name = 'goal-flash';
    dome.visible = false;
    dome.renderOrder = 32;
    group.add(dome);
    return dome;
  });
  return {
    group,
    seconds: explosion.seconds,
    /** Shows these and no other. */
    show(explosions: readonly Explosion[]) {
      const shown = explosions.slice(0, MOST);
      for (const { system, geometry, own } of kinds) {
        let count = 0;
        for (const now of shown) for (const p of particlesOf(system, now, explosion.scale)) {
          own.center.setXYZ(count, now.at[0] + p.at[0] * unit, now.at[1] + p.at[1] * unit, now.at[2] + p.at[2] * unit);
          own.going.setXYZ(count, ...p.going);
          own.shape.setXYZW(count, p.width * unit, p.height * unit, p.turn, p.mirror);
          own.look.setXYZW(count, p.frame, p.palette, p.intensity, p.alpha);
          own.burnt.setX(count, p.burnt);
          count++;
        }
        geometry.instanceCount = count;
        for (const attribute of Object.values(own)) attribute.needsUpdate = true;
      }
      domes.forEach((dome, i) => {
        const now = shown.at(i), age = now ? now.since / flash.lifespan : 1;
        dome.visible = now !== undefined && age < 1;
        if (!now || age >= 1) return;
        const inputs: Inputs = { age, system: 0, random: 0 }, { uniforms } = dome.material;
        uniforms['aged'].value = gameFunction(flash.palette, inputs);
        uniforms['strength'].value = gameFunction(flash.intensity, inputs);
        uniforms['alpha'].value = gameFunction(flash.alpha, inputs);
        dome.position.set(now.at[0], now.at[1] + MARKER_UP * explosion.scale * unit, now.at[2]);
        dome.scale.setScalar(flash.size * gameFunction(flash.scale, inputs) * explosion.scale * unit);
      });
    },
    dispose() {
      quad.dispose();
      ball.dispose();
      for (const { geometry, material } of kinds) {
        geometry.dispose();
        material.dispose();
      }
      for (const dome of domes) dome.material.dispose();
      for (const texture of loaded.values()) texture.dispose();
    },
  };
}

export type GoalExplosions = ReturnType<typeof gameGoalExplosion>;

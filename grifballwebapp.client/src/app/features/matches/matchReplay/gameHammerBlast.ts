import { GameFunction, gameFunction, hash, Inputs } from './gameBeams';
import { momentsAt, Replay } from './replayFile';
import { firstPersonClassOf } from './replayFirstPerson';
import { DEPTH_GLSL } from './gameDepth';
import { BehindUniforms, SOFT_EDGE_GLSL } from './gameSoftEdges';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Triple = [number, number, number];

/**
 * The Gravity Hammer's blast: the wave that goes out from its head as a swing lands. The render service writes it into the court
 * file (effects.py's MODELS, environment.effects.models.hammerBlast); this draws it as the game does.
 *
 * EXACT (effe -421839187, prt3 1813567568 and its shaders, shbc -861437242 and -2087468055): one particle that is a model, a curved
 * sheet; its life, size, widening and fading; the color, a pattern looked up in a palette that goes from white through blue to dark
 * over the wave's life; the pattern and the transparency thrown about by a sliding distortion map; clear where it is seen
 * edge on; its light added to the scene; a quarter of the camera's exposure taken; soft against what stands close behind.
 * With it: streaks that fly out ahead (prt3 287235177), a ring that bends the picture behind it (prt3 -1632800235) and a blue light (gldf 715907552).
 * MEASURED (a Grifball film): it hits 36 ticks after the swing is recorded, in each of 248 kills by it. INFERRED: where it stands and
 * which way it bulges (forward, along the aim), and how strong the light is beside the court's: it lights
 * what is seen by its own color, not by which way it faces. Not drawn: the shimmer behind each wave, its small pieces and the kick to the camera.
 */
export interface HammerBlast {
  unitMeters: number;
  /** The sheet, three corners a triangle, in game units; its z bulges forward, its u runs across and its v down. */
  mesh: { positions: number[], normals: number[], uvs: number[] };
  /** Seconds it lasts, and by its age (0 to 1): its size, how much of its width it has, and its alpha. */
  lifespan: number;
  size: number;
  scale: GameFunction;
  scaleX: GameFunction;
  alpha: GameFunction;
  tint: Triple;
  intensity: number;
  exposureAmount: number;
  depthFade: number;
  fresnel: { intensity: number, power: number };
  /** The distortion map's transform and slide a second, how far it throws the others, and the pattern's slide. */
  distortion: { scale: [number, number], slide: [number, number], strength: number };
  slide: [number, number];
  pictures: Record<typeof PICTURES[number], string>;
  /** How long after the first each of the waves goes out, seconds: its shot leaves two more behind it. */
  waves: number[];
  /** The streaks that fly out ahead: how many, each one's life and speed (units a second) between two, the cone they leave in (degrees) and the tube they start from. */
  streaks: { count: number, lifespan: [number, number], speed: [number, number], angle: number, radius: number, axis: Triple, size: number, scale: GameFunction, stretch: [number, number], thin: number, intensity: number, tint: Triple, alpha: GameFunction, palette: GameFunction };
  /** The ring that bends what is seen through it. */
  ripple: { lifespan: number, size: number, scale: GameFunction, alpha: GameFunction, strength: number };
  /** Its light on what stands round it. */
  light: { color: Triple, intensity: GameFunction, seconds: number, radius: number };
}

const PICTURES = ['pattern', 'distortion', 'alpha', 'palette', 'streak', 'streakAlpha', 'ripple'] as const;

/** Seconds from a swing's record in the film to its blast. */
export const BLAST_AFTER = 0.6;
/** INFERRED: where the wave starts, in meters: over the feet, and ahead of the player along their aim. */
const BLAST_UP = 1.1;
const BLAST_AHEAD = 1.5;

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});

/** The court file's hammer blast, or null when it has none it could draw. */
export function readHammerBlast(raw: unknown): HammerBlast | null {
  const effects = record(record(raw)['effects']);
  const model = record(record(effects['models'])['hammerBlast']) as Partial<HammerBlast>;
  const unitMeters = effects['unitMeters'];
  const mesh = model.mesh;
  const own = record(effects['modelPictures']);
  const ids = record(model.pictures);
  const pictures = Object.fromEntries(PICTURES.map(name => [name, own[String(ids[name])]]));
  if (typeof unitMeters !== 'number' || !mesh?.positions?.length || mesh.uvs?.length !== mesh.positions.length / 3 * 2 || mesh.normals?.length !== mesh.positions.length) return null;
  if (!model.streaks || !model.ripple || !model.light || !model.waves) return null;
  if (Object.values(pictures).some(uri => typeof uri !== 'string')) return null;
  return { ...model as HammerBlast, unitMeters, pictures: pictures as HammerBlast['pictures'] };
}

/** A blast that shows at a moment: how old it is (seconds), where it stands (the film's feet) and which way it goes. */
export interface Blast { seed: number, since: number, x: number, y: number, z: number | null, yaw: number, pitch: number }

/** The blasts that show at a tick: one for each swing of a hammer whose holder still lived as it landed. */
export function blastsAt(replay: Replay, tick: number, lifespan: number): Blast[] {
  const after = BLAST_AFTER * replay.tickRate;
  const blasts: Blast[] = [];
  for (const swing of replay.swings) {
    const landed = swing.tick + after;
    if (landed > tick) break;
    if (tick - landed >= lifespan * replay.tickRate) continue;
    const moment = momentsAt(replay, landed).find(m => m.player.id === swing.player);
    if (!moment || firstPersonClassOf(moment.weapon, moment.hasBall) !== 'hammer') continue;
    blasts.push({ seed: swing.tick * 64 + swing.player, since: (tick - landed) / replay.tickRate, x: moment.x, y: moment.y, z: moment.z, yaw: moment.yaw ?? moment.heading ?? 0, pitch: moment.pitch ?? 0 });
  }
  return blasts;
}

const VERTEX = /* glsl */ `
varying vec2 vUv;
varying vec3 vFacing, vAway;
varying float vViewZ;
void main() {
  vUv = uv;
  vec4 view = modelViewMatrix * vec4(position, 1.0);
  // Turned as the sheet is, whatever it is stretched by: the game does not lean it on the widening
  vFacing = normalize(mat3(viewMatrix) * mat3(turn) * normal);
  vAway = -view.xyz;
  vViewZ = view.z;
  gl_Position = projectionMatrix * view;
}`;

const FRAGMENT = /* glsl */ `
uniform sampler2D pattern, distortionMap, alphaMap, palette;
uniform vec2 distortionScale, distortionSlide, slide;
uniform float strength, age, seconds, alpha, exposed, exposureAmount;
uniform vec2 fresnel;
uniform vec3 tint;
varying vec2 vUv;
varying vec3 vFacing, vAway;
varying float vViewZ;
${SOFT_EDGE_GLSL}
void main() {
  vec2 thrown = strength * (texture2D(distortionMap, vUv * distortionScale + distortionSlide * seconds).rg * 2.0 - 1.0);
  float level = texture2D(pattern, vUv + slide * seconds + thrown).r;
  vec3 color = texture2D(palette, vec2(level, age)).rgb * tint;
  float facing = pow(clamp(abs(dot(normalize(vFacing), normalize(vAway))), 0.0, 1.0), fresnel.y) * fresnel.x;
  float solid = clamp(texture2D(alphaMap, vUv + thrown).r * alpha * facing * softEdge(vViewZ), 0.0, 1.0);
  // The camera's exposure comes later, over the whole picture: what of it the blast does not take is taken off here
  gl_FragColor = vec4(color * mix(1.0, exposed, exposureAmount) / exposed, solid);
}`;

const STREAK_VERTEX = /* glsl */ `
attribute vec3 center, going;
attribute vec4 look;     // half length, half width, age, alpha
varying vec2 vUv;
varying vec2 vLook;
varying float vViewZ;
void main() {
  vec4 view = viewMatrix * vec4(center, 1.0);
  // Along the way it flies, turned about it to face the camera
  vec3 along = normalize(mat3(viewMatrix) * going);
  vec3 across = normalize(cross(along, normalize(-view.xyz)) + vec3(1e-6, 0.0, 0.0));
  view.xyz += along * position.x * look.x + across * position.y * look.y;
  gl_Position = projectionMatrix * view;
  vUv = uv;
  vLook = look.zw;
  vViewZ = view.z;
}`;
const STREAK_FRAGMENT = /* glsl */ `
uniform sampler2D streak, streakAlpha, palette;
uniform vec3 tint;
uniform float exposed;
varying vec2 vUv;
varying vec2 vLook;
varying float vViewZ;
${SOFT_EDGE_GLSL}
void main() {
  float level = texture2D(streak, vUv).r;
  vec3 color = texture2D(palette, vec2(level, vLook.x)).rgb * tint;
  // Its tag takes none of the camera's exposure, which comes later, over the whole picture
  gl_FragColor = vec4(color / exposed, clamp(texture2D(streakAlpha, vUv).r * vLook.y * softEdge(vViewZ), 0.0, 1.0));
}`;

const OVER_VERTEX = /* glsl */ `
varying vec2 vUv;
varying float vViewZ;
void main() {
  vUv = uv;
  #ifdef FACING
    vec4 view = viewMatrix * vec4(modelMatrix[3].xyz, 1.0);
    view.xy += position.xy * modelMatrix[0].x;
  #else
    vec4 view = modelViewMatrix * vec4(position, 1.0);
  #endif
  vViewZ = view.z;
  gl_Position = projectionMatrix * view;
}`;
/** The ring: what is seen through it, taken from a little aside. */
const RIPPLE_FRAGMENT = /* glsl */ `
uniform sampler2D seen, ripple;
uniform float bend, unitMeters;
uniform vec2 lens;        // the projection's own two scales
varying vec2 vUv;
varying float vViewZ;
${SOFT_EDGE_GLSL}
void main() {
  vec2 push = (texture2D(ripple, vUv).rg * 2.0 - 1.0) * bend * 0.5 * lens * softEdge(vViewZ) / max(-vViewZ / unitMeters, 0.1);
  if (dot(push, push) < 1e-10) discard;
  gl_FragColor = vec4(texture2D(seen, clamp(gl_FragCoord.xy * gameBehindTexel - push * vec2(1.0, -1.0), 0.0, 1.0)).rgb, 1.0);
}`;
/** The light on the solid things round it: more of what is seen there. */
const LIGHT_FRAGMENT = /* glsl */ `
uniform sampler2D seen, gameBehind;
uniform vec2 gameBehindTexel;
uniform mat4 gameBehindInverse;
uniform vec3 middle, color;
uniform float radius;
${DEPTH_GLSL}
void main() {
  vec2 uv = gl_FragCoord.xy * gameBehindTexel;
  float depth = texture2D(gameBehind, uv).r;
  if (DEPTH_EMPTY(depth)) discard;
  vec4 at = gameBehindInverse * vec4(uv * 2.0 - 1.0, DEPTH_IN_CLIP(depth), 1.0);
  float near = clamp(1.0 - distance(at.xyz / at.w, middle) / radius, 0.0, 1.0);
  gl_FragColor = vec4(texture2D(seen, uv).rgb * color * near * near, 1.0);
}`;
/** EXACT: the game keeps its bends in 64ths of a pixel (x the lens's length in pixels / the depth in units). */
const BEND = 1 / 64;
/** INFERRED (chosen by eye): the light's strength beside the court's. */
const LIGHT_SHARE = 0.35;

/** The streaks of every blast at once: thin sheets that lie along the way they fly. */
function streaksOf(THREE: Three, blast: HammerBlast, own: { streak: Texture, streakAlpha: Texture }, palette: Texture, view: { behind: BehindUniforms, exposed: { value: number } }) {
  const { streaks, unitMeters: unit } = blast;
  const most = streaks.count * 8;
  const quad = new THREE.PlaneGeometry(2, 2), geometry = new THREE.InstancedBufferGeometry();
  geometry.index = quad.index;
  geometry.setAttribute('position', quad.getAttribute('position'));
  geometry.setAttribute('uv', quad.getAttribute('uv'));
  const attribute = (name: string, size: number) => {
    const made = new THREE.InstancedBufferAttribute(new Float32Array(most * size), size);
    made.setUsage(THREE.DynamicDrawUsage);
    geometry.setAttribute(name, made);
    return made;
  };
  const center = attribute('center', 3), going = attribute('going', 3), look = attribute('look', 4);
  geometry.instanceCount = 0;
  const material = new THREE.ShaderMaterial({
    name: 'hammer-streaks', vertexShader: STREAK_VERTEX, fragmentShader: STREAK_FRAGMENT, transparent: true, depthWrite: false, side: THREE.DoubleSide,
    blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor,
    uniforms: { ...view.behind, exposed: view.exposed, softRange: { value: 0.211 * unit }, streak: { value: own.streak }, streakAlpha: { value: own.streakAlpha }, palette: { value: palette },
      tint: { value: new THREE.Vector3(...streaks.tint).multiplyScalar(streaks.intensity) } },
  });
  const mesh = new THREE.Mesh(geometry, material);
  mesh.name = 'hammer-streaks';
  mesh.frustumCulled = false;
  const ahead = new THREE.Vector3(), right = new THREE.Vector3(), up = new THREE.Vector3(), way = new THREE.Vector3(), at = new THREE.Vector3();
  return {
    mesh,
    show(blasts: readonly Blast[], from: readonly InstanceType<Three['Vector3']>[]) {
      let count = 0;
      blasts.forEach((now, b) => {
        ahead.set(Math.cos(now.yaw) * Math.cos(now.pitch), Math.sin(now.pitch), -Math.sin(now.yaw) * Math.cos(now.pitch));
        right.set(Math.sin(now.yaw), 0, Math.cos(now.yaw));
        up.crossVectors(right, ahead);
        for (let i = 0; i < streaks.count && count < most; i++) {
          const any = (k: number) => hash(now.seed, i, k);
          const between = ([a, z]: [number, number], k: number) => a + (z - a) * any(k);
          const age = now.since / between(streaks.lifespan, 0);
          if (age >= 1) continue;
          const speed = between(streaks.speed, 1), inputs: Inputs = { age, system: age, random: any(2) };
          const lean = Math.sqrt(any(3)) * streaks.angle * Math.PI / 180, round = any(4) * 2 * Math.PI, start = any(5) * 2 * Math.PI, out = streaks.radius * unit;
          way.copy(ahead).multiplyScalar(Math.cos(lean)).addScaledVector(right, Math.sin(lean) * Math.cos(round)).addScaledVector(up, Math.sin(lean) * Math.sin(round));
          at.copy(from[b]).addScaledVector(right, Math.cos(start) * out * streaks.axis[1]).addScaledVector(up, Math.sin(start) * out * streaks.axis[2]).addScaledVector(way, speed * now.since * unit);
          const size = streaks.size * gameFunction(streaks.scale, inputs) * unit;
          center.setXYZ(count, at.x, at.y, at.z);
          going.setXYZ(count, way.x, way.y, way.z);
          look.setXYZW(count, size * (streaks.stretch[0] + (streaks.stretch[1] - streaks.stretch[0]) * speed / streaks.speed[1]), size * streaks.thin, gameFunction(streaks.palette, inputs), gameFunction(streaks.alpha, inputs));
          count++;
        }
      });
      geometry.instanceCount = count;
      center.needsUpdate = going.needsUpdate = look.needsUpdate = true;
    },
    dispose() {
      quad.dispose();
      geometry.dispose();
      material.dispose();
    },
  };
}

/** What a blast does to the picture behind it: a light on what stands round it, and a ring that bends it. */
function overOf(THREE: Three, blast: HammerBlast, ripple: Texture, behind: BehindUniforms) {
  const { unitMeters: unit, light } = blast;
  const scene = new THREE.Scene(), seen = { value: null as Texture | null };
  scene.name = 'hammer-over';
  const quad = new THREE.PlaneGeometry(2, 2), ball = new THREE.SphereGeometry(1, 12, 8);
  const make = () => {
    const lit = new THREE.Mesh(ball, new THREE.ShaderMaterial({
      name: 'hammer-light', vertexShader: OVER_VERTEX, fragmentShader: LIGHT_FRAGMENT, transparent: true, depthTest: false, depthWrite: false, side: THREE.BackSide, blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor,
      uniforms: { ...behind, seen, middle: { value: new THREE.Vector3() }, color: { value: new THREE.Vector3() }, radius: { value: light.radius * unit } },
    }));
    const ring = new THREE.Mesh(quad, new THREE.ShaderMaterial({
      name: 'hammer-ripple', vertexShader: OVER_VERTEX, fragmentShader: RIPPLE_FRAGMENT, defines: { FACING: '' }, depthTest: false, depthWrite: false,
      uniforms: { ...behind, seen, ripple: { value: ripple }, bend: { value: 0 }, lens: { value: new THREE.Vector2(1, 1) }, unitMeters: { value: unit }, softRange: { value: 0.25 * unit } },
    }));
    lit.frustumCulled = ring.frustumCulled = false;
    ring.renderOrder = 1;
    lit.scale.setScalar(light.radius * unit * 1.1);
    scene.add(lit, ring);
    return { lit, ring };
  };
  const pairs = [make()];
  let any = false;
  return {
    scene,
    show(blasts: readonly Blast[], from: readonly InstanceType<Three['Vector3']>[]) {
      while (pairs.length < blasts.length) pairs.push(make());
      any = blasts.length > 0;
      pairs.forEach(({ lit, ring }, i) => {
        const now = blasts.at(i);
        const aged = (seconds: number): Inputs | null => (now && now.since < seconds ? { age: now.since / seconds, system: now.since / seconds, random: 0 } : null);
        const shining = aged(light.seconds), bending = aged(blast.ripple.lifespan);
        lit.visible = shining !== null;
        ring.visible = bending !== null;
        if (shining) {
          lit.position.copy(from[i]);
          (lit.material.uniforms['color'].value as InstanceType<Three['Vector3']>).set(...light.color).multiplyScalar(gameFunction(light.intensity, shining) * LIGHT_SHARE);
        }
        if (bending) {
          ring.position.copy(from[i]);
          ring.scale.setScalar(blast.ripple.size * gameFunction(blast.ripple.scale, bending) * unit);
          ring.material.uniforms['bend'].value = blast.ripple.strength * gameFunction(blast.ripple.alpha, bending) * BEND;
        }
      });
    },
    /** Whether there is any now: the picture so far is only copied then. */
    any: () => any,
    /** Draws it over the court; `so` is the picture so far. */
    draw(renderer: { autoClear: boolean, render(scene: unknown, camera: unknown): void }, camera: InstanceType<Three['Camera']>, so: Texture) {
      seen.value = so;
      const { elements } = (camera as InstanceType<Three['PerspectiveCamera']>).projectionMatrix;
      for (const { ring } of pairs) (ring.material.uniforms['lens'].value as InstanceType<Three['Vector2']>).set(elements[0], elements[5]);
      for (const { lit } of pairs) (lit.material.uniforms['middle'].value as InstanceType<Three['Vector3']>).copy(lit.position).applyMatrix4(camera.matrixWorldInverse);
      const clearing = renderer.autoClear;
      renderer.autoClear = false;
      renderer.render(scene, camera);
      renderer.autoClear = clearing;
    },
    dispose() {
      quad.dispose();
      ball.dispose();
      for (const { lit, ring } of pairs) {
        lit.material.dispose();
        ring.material.dispose();
      }
    },
  };
}

/** Draws the blasts it is told of (show). `view` is what stands behind them and the camera's exposure. */
export function gameHammerBlast(THREE: Three, blast: HammerBlast, load: (url: string) => Texture, view: { behind: BehindUniforms, exposed: { value: number } }) {
  const group = new THREE.Group();
  group.name = 'hammer-blasts';
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.Float32BufferAttribute(blast.mesh.positions, 3));
  geometry.setAttribute('normal', new THREE.Float32BufferAttribute(blast.mesh.normals, 3));
  geometry.setAttribute('uv', new THREE.Float32BufferAttribute(blast.mesh.uvs, 2));
  const picture = (url: string, colors: boolean, repeats: boolean) => {
    const texture = load(url);
    // Its first row is the picture's top, as the file is
    texture.flipY = false;
    texture.colorSpace = colors ? THREE.SRGBColorSpace : THREE.NoColorSpace;
    texture.wrapS = texture.wrapT = repeats ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
    return texture;
  };
  const textures = {
    pattern: picture(blast.pictures.pattern, true, true), distortionMap: picture(blast.pictures.distortion, false, true),
    alphaMap: picture(blast.pictures.alpha, true, false), palette: picture(blast.pictures.palette, true, false),
  };
  const own = { streak: picture(blast.pictures.streak, true, false), streakAlpha: picture(blast.pictures.streakAlpha, false, false), ripple: picture(blast.pictures.ripple, false, false) };
  const flying = streaksOf(THREE, blast, own, textures.palette, view);
  group.add(flying.mesh);
  const over = overOf(THREE, blast, own.ripple, view.behind);
  const make = () => {
    const turn = { value: new THREE.Matrix4() };
    const material = new THREE.ShaderMaterial({
      name: 'hammer-blast', vertexShader: `uniform mat4 turn;${VERTEX}`, fragmentShader: FRAGMENT, transparent: true, depthWrite: false, side: THREE.DoubleSide,
      blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor,
      uniforms: {
        ...view.behind, exposed: view.exposed, exposureAmount: { value: blast.exposureAmount }, softRange: { value: blast.depthFade * blast.unitMeters },
        ...Object.fromEntries(Object.entries(textures).map(([name, value]) => [name, { value }])),
        distortionScale: { value: new THREE.Vector2(...blast.distortion.scale) }, distortionSlide: { value: new THREE.Vector2(...blast.distortion.slide) },
        slide: { value: new THREE.Vector2(...blast.slide) }, strength: { value: blast.distortion.strength }, fresnel: { value: new THREE.Vector2(blast.fresnel.intensity, blast.fresnel.power) },
        tint: { value: new THREE.Vector3(...blast.tint).multiplyScalar(blast.intensity) }, age: { value: 0 }, seconds: { value: 0 }, alpha: { value: 0 }, turn,
      },
    });
    const mesh = new THREE.Mesh(geometry, material);
    mesh.name = 'hammer-blast';
    mesh.frustumCulled = false;
    group.add(mesh);
    return mesh;
  };
  // One is there from the start, unseen: its shader is made with the court's
  const meshes = [make()];
  meshes[0].visible = false;
  const left = new THREE.Vector3(), up = new THREE.Vector3(), ahead = new THREE.Vector3();
  return {
    group,
    /** The longest any of it lasts, seconds. */
    lifespan: Math.max(blast.lifespan + Math.max(...blast.waves), blast.streaks.lifespan[1], blast.light.seconds),
    /** What bends or lights the picture as drawn so far (`seen`): drawn over the court, when there is any. */
    over,
    /** Shows these and no other; `feet` puts a blast's place in the group's own meters. */
    show(blasts: readonly Blast[], feet: (of: Blast) => Triple) {
      const from = blasts.map(now => {
        ahead.set(Math.cos(now.yaw) * Math.cos(now.pitch), Math.sin(now.pitch), -Math.sin(now.yaw) * Math.cos(now.pitch));
        return new THREE.Vector3(...feet(now)).addScaledVector(ahead, BLAST_AHEAD).add(new THREE.Vector3(0, BLAST_UP, 0));
      });
      flying.show(blasts, from);
      over.show(blasts, from);
      const waves = blasts.flatMap((now, i) => blast.waves.map(late => ({ ...now, since: now.since - late, at: from[i] })).filter(w => w.since >= 0 && w.since < blast.lifespan));
      while (meshes.length < waves.length) meshes.push(make());
      meshes.forEach((mesh, i) => {
        const now = waves.at(i);
        mesh.visible = now !== undefined;
        if (!now) return;
        const age = now.since / blast.lifespan, inputs: Inputs = { age, system: age, random: 0 };
        const { uniforms } = mesh.material;
        uniforms['age'].value = age;
        uniforms['seconds'].value = now.since;
        uniforms['alpha'].value = gameFunction(blast.alpha, inputs);
        ahead.set(Math.cos(now.yaw) * Math.cos(now.pitch), Math.sin(now.pitch), -Math.sin(now.yaw) * Math.cos(now.pitch));
        left.set(-Math.sin(now.yaw), 0, -Math.cos(now.yaw));
        up.crossVectors(ahead, left);
        const size = blast.size * gameFunction(blast.scale, inputs) * blast.unitMeters;
        const turn: InstanceType<Three['Matrix4']> = uniforms['turn'].value;
        turn.makeBasis(left, up, ahead);
        mesh.quaternion.setFromRotationMatrix(turn);
        mesh.scale.set(size * gameFunction(blast.scaleX, inputs), size, size);
        mesh.position.copy(now.at);
      });
    },
    dispose() {
      geometry.dispose();
      for (const mesh of meshes) mesh.material.dispose();
      for (const texture of [...Object.values(textures), ...Object.values(own)]) texture.dispose();
      flying.dispose();
      over.dispose();
    },
  };
}

export type HammerBlasts = ReturnType<typeof gameHammerBlast>;

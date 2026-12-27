import { GameFunction, gameFunction, Inputs } from './gameBeams';
import { momentsAt, Replay } from './replayFile';
import { firstPersonClassOf } from './replayFirstPerson';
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
 * MEASURED (a Grifball film): it hits 36 ticks after the swing is recorded, in each of 248 kills by it. INFERRED: where it stands and
 * which way it bulges (forward, along the aim). Not drawn: the shimmer behind it, its sparks and its blue light.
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
  pictures: { pattern: string, distortion: string, alpha: string, palette: string };
}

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
  const pictures = Object.fromEntries(['pattern', 'distortion', 'alpha', 'palette'].map(name => [name, own[String(ids[name])]]));
  if (typeof unitMeters !== 'number' || !mesh?.positions?.length || mesh.uvs?.length !== mesh.positions.length / 3 * 2 || mesh.normals?.length !== mesh.positions.length) return null;
  if (Object.values(pictures).some(uri => typeof uri !== 'string')) return null;
  return { ...model as HammerBlast, unitMeters, pictures: pictures as HammerBlast['pictures'] };
}

/** A blast that shows at a moment: how old it is (seconds), where it stands (the film's feet) and which way it goes. */
export interface Blast { since: number, x: number, y: number, z: number | null, yaw: number, pitch: number }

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
    blasts.push({ since: (tick - landed) / replay.tickRate, x: moment.x, y: moment.y, z: moment.z, yaw: moment.yaw ?? moment.heading ?? 0, pitch: moment.pitch ?? 0 });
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
  const right = new THREE.Vector3(), up = new THREE.Vector3(), ahead = new THREE.Vector3();
  return {
    group,
    lifespan: blast.lifespan,
    /** Shows these and no other; `feet` puts a blast's place in the group's own meters. */
    show(blasts: readonly Blast[], feet: (of: Blast) => Triple) {
      while (meshes.length < blasts.length) meshes.push(make());
      meshes.forEach((mesh, i) => {
        const now = blasts[i];
        mesh.visible = now !== undefined;
        if (!now) return;
        const age = now.since / blast.lifespan, inputs: Inputs = { age, system: age, random: 0 };
        const { uniforms } = mesh.material;
        uniforms['age'].value = age;
        uniforms['seconds'].value = now.since;
        uniforms['alpha'].value = gameFunction(blast.alpha, inputs);
        ahead.set(Math.cos(now.yaw) * Math.cos(now.pitch), Math.sin(now.pitch), -Math.sin(now.yaw) * Math.cos(now.pitch));
        right.set(Math.sin(now.yaw), 0, Math.cos(now.yaw));
        up.crossVectors(right, ahead);
        const size = blast.size * gameFunction(blast.scale, inputs) * blast.unitMeters;
        const turn: InstanceType<Three['Matrix4']> = uniforms['turn'].value;
        turn.makeBasis(right, up, ahead);
        mesh.quaternion.setFromRotationMatrix(turn);
        mesh.scale.set(size * gameFunction(blast.scaleX, inputs), size, size);
        mesh.position.set(...feet(now)).addScaledVector(ahead, BLAST_AHEAD);
        mesh.position.y += BLAST_UP;
      });
    },
    dispose() {
      geometry.dispose();
      for (const mesh of meshes) mesh.material.dispose();
      for (const texture of Object.values(textures)) texture.dispose();
    },
  };
}

export type HammerBlasts = ReturnType<typeof gameHammerBlast>;

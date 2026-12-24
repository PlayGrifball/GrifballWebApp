import { BEAM_FOG, GameFunction, gameFunction, NO_BEAM_FOG, SORT_PLACE } from './gameBeams';
import { fadeAt, PlacedEffect } from './gameEffects';
import { BehindUniforms, behindUniforms, SOFT_EDGE_GLSL } from './gameSoftEdges';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Camera = InstanceType<Three['Camera']>;
type Triple = [number, number, number];
type Quad = [number, number, number, number];

/**
 * The long white streaks of a map's waterfall: the Forge object "Forerunner Energy Stream Long 02", whose effect is a
 * model (two sheets back to back, wide at the top) drawn through a shader that mixes five sliding pictures and adds the result to the scene.
 * The render service writes the model, the pictures and each layer's numbers into the court file (effects.py's
 * MODELS, environment.effects.models.energyStream); this draws them as the game's pixel shader does.
 *
 * EXACT (the tags and the shader's bytecode): the model, the pictures, the mix, the slide rates, the light by camera
 * distance, the far fade, the blend. MEASURED (the game's pictures): the model's length stands up the world from the
 * object, its width lies along the object's up; only the sheet facing the camera is drawn. INFERRED: the slide is
 * steady (the rate x seconds), a layer's scale x is the model's thickness. The fog dims it (its
 * particles' tags do not say "no atmosphere fog") by what it lets through at each corner of the model, and gives it the fog's own light there (chosen by the
 * game's pictures, not read: gameEffects.ts says how). Its edges are soft
 * against what stands close behind it (gameSoftEdges.ts). Not drawn: its small generator system.
 */

/** A layer's material: the five sampled pictures' transforms (uv x its xy + its zw) and the shader's switches and strengths. */
export interface StreamMaterial { transforms: Quad[], constants: Record<string, number | boolean> }

/** One of the stream's two particle systems: the model once, tinted by one of the placed object's colors. */
export interface StreamLayer {
  color: 'primary' | 'secondary';
  /** Where the model sits in the emitter's frame (game units): its z runs down the model's length. */
  offset: Triple;
  scaleX: number;
  scaleY: number;
  /** The light and the second alpha, by the camera's distance over the effect's camera range. */
  intensity: GameFunction;
  alpha: number;
  alpha2: GameFunction;
  /** Bitmap ids in the material's order: alpha, layer 1, layer 2, distortion, alpha 2 (a sixth is not sampled). */
  pictures: number[];
  /** Cycles a second each picture slides by, by its place in `pictures`. */
  scroll: { picture: number, u?: number, v?: number }[];
  material?: StreamMaterial;
}

/** The model as the file holds it: 16-bit positions, texcoords and indices (base64), and the bounds they span. */
export interface StreamMesh {
  vertices: number;
  positions: string;
  uvs: string;
  indices: string;
  bounds: { min: Triple, max: Triple };
  uvBounds: { min: [number, number], max: [number, number] };
}

/** The court file's energy streams: the model, its layers, the pictures by bitmap id and where the map places them. */
export interface GameStream {
  unitMeters: number;
  mesh: StreamMesh;
  layers: StreamLayer[];
  fades: { nearCutoff: number, nearRange: number, farRange: number, farCutoff: number };
  cameraRange: [number, number];
  lodDropDistance: number;
  pictures: Record<string, string>;
  /** Each picture's curve by bitmap id, as its tag says: 'srgb' (the sampler turns it linear) or 'linear'. */
  curves: Record<string, string>;
  placed: PlacedEffect[];
}

/** The pictures a layer's shader samples, in the material's order. */
export const STREAM_PICTURES = ['texAlpha', 'tex01', 'tex02', 'texDistort', 'texAlpha02'] as const;
/** EXACT (the bitmaps' tags): the distortion map is linear, the other four are sRGB. Used for a file that names no curves. */
export const STREAM_LINEAR_PICTURE = 3;

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const triple = (v: unknown): v is Triple => Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number' && Number.isFinite(n));
const positive = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v > 0;

/**
 * The court file's energy streams, or null when it cannot draw one: no placed stream, no model in the file (a court
 * made before the model was exported), or a first layer without its material or one of its five pictures.
 */
export function readGameStream(raw: unknown): GameStream | null {
  const environment = record(raw);
  const effects = record(environment['effects']);
  const model = record(record(effects['models'])['energyStream']);
  const mesh = record(model['mesh']);
  const own = record(effects['modelPictures']);
  const shared = record(model['beamPictures']);
  const beam = record(record(environment['beam'])['pictures']);
  const pictures: Record<string, string> = {};
  for (const [id, uri] of Object.entries(own)) if (typeof uri === 'string') pictures[id] = uri;
  // A picture the beam's entry already carries is named there, not written twice
  for (const [id, name] of Object.entries(shared)) {
    const uri = typeof name === 'string' ? beam[name] : undefined;
    if (typeof uri === 'string') pictures[id] = uri;
  }
  const drawable = (layer: StreamLayer) => !!layer?.material && Array.isArray(layer.material.transforms) && layer.material.transforms.length >= STREAM_PICTURES.length
    && Array.isArray(layer.pictures) && STREAM_PICTURES.every((_, i) => typeof pictures[String(layer.pictures[i])] === 'string');
  const layers = (Array.isArray(model['layers']) ? model['layers'] as StreamLayer[] : []).filter(drawable);
  const placed = (Array.isArray(environment['placedEffects']) ? environment['placedEffects'] as PlacedEffect[] : [])
    .filter(p => p?.effect === 'energyStream' && triple(p.position) && triple(p.up));
  const whole = typeof mesh['positions'] === 'string' && typeof mesh['uvs'] === 'string' && typeof mesh['indices'] === 'string'
    && triple(record(mesh['bounds'])['min']) && triple(record(mesh['bounds'])['max']);
  if (!positive(effects['unitMeters']) || !whole || layers.length === 0 || placed.length === 0) return null;
  const range = model['cameraRange'];
  const fades = record(model['fades']);
  const fade = (name: string, fallback: number): number => (typeof fades[name] === 'number' ? fades[name] as number : fallback);
  return {
    unitMeters: effects['unitMeters'], mesh: mesh as unknown as StreamMesh, layers,
    fades: { nearCutoff: fade('nearCutoff', 0), nearRange: fade('nearRange', 0), farRange: fade('farRange', 160), farCutoff: fade('farCutoff', 200) },
    cameraRange: Array.isArray(range) && range.length === 2 ? range as [number, number] : [0, 200],
    lodDropDistance: positive(model['lodDropDistance']) ? model['lodDropDistance'] : 200,
    pictures, curves: record(model['pictureCurves']) as Record<string, string>, placed,
  };
}

const words = (base64: string): Uint16Array => {
  const text = atob(base64);
  const out = new Uint16Array(text.length >> 1);
  for (let i = 0; i < out.length; i++) out[i] = (text.codePointAt(2 * i) ?? 0) | ((text.codePointAt(2 * i + 1) ?? 0) << 8);
  return out;
};

/** The model's vertices in its own units (x thickness, y length, z width), its texcoords and its triangles. */
export function streamGeometry(mesh: StreamMesh): { positions: Float32Array, uvs: Float32Array, indices: Uint16Array } {
  const p = words(mesh.positions), t = words(mesh.uvs);
  const positions = new Float32Array(p.length), uvs = new Float32Array(t.length);
  const uvMin = mesh.uvBounds?.min ?? [0, 0], uvMax = mesh.uvBounds?.max ?? [1, 1];
  for (let i = 0; i < p.length; i++) positions[i] = mesh.bounds.min[i % 3] + (mesh.bounds.max[i % 3] - mesh.bounds.min[i % 3]) * p[i] / 65535;
  for (let i = 0; i < t.length; i++) uvs[i] = uvMin[i % 2] + (uvMax[i % 2] - uvMin[i % 2]) * t[i] / 65535;
  return { positions, uvs, indices: words(mesh.indices) };
}

/**
 * Where a model point stands from the placed object, in game units: [across the sheet (its thickness), up the world,
 * against the object's up (its width)]. The layer's offset slides the model down its length so its far end is at the
 * object, and the FX scale sizes it. The model is turned, not mirrored (its length points down, so its width is turned
 * too): its two sheets keep facing outward. MEASURED: which way each axis points; INFERRED: scale x is the thickness.
 */
export function streamPoint(layer: Pick<StreamLayer, 'offset' | 'scaleX' | 'scaleY'>, fxScale: number, [x, y, z]: Triple): Triple {
  return [x * layer.scaleX * fxScale, -(y * layer.scaleY + layer.offset[2]) * fxScale, -z * fxScale];
}

/** A layer's light and alpha with the camera `distance` game units from the effect: its functions of the distance over the camera range, and the far fade. */
export function streamLight(stream: Pick<GameStream, 'cameraRange' | 'fades'>, layer: Pick<StreamLayer, 'intensity' | 'alpha' | 'alpha2'>, distance: number): { intensity: number, alpha: number } {
  const [near, far] = stream.cameraRange;
  const camera = far > near ? Math.min(1, Math.max(0, (distance - near) / (far - near))) : 0;
  const of = (f: GameFunction) => gameFunction({ ...f, of: 'age' }, { age: camera, system: camera, random: 0 });
  return { intensity: of(layer.intensity), alpha: layer.alpha * of(layer.alpha2) * fadeAt(stream.fades, distance) };
}

/** How far each picture has slid at `seconds`: [u, v] by its place in the material (steady: the rate x seconds, wrapped). */
export function streamSlide(layer: Pick<StreamLayer, 'scroll'>, seconds: number): [number, number][] {
  const out: [number, number][] = STREAM_PICTURES.map(() => [0, 0]);
  for (const part of layer.scroll) {
    if (!out[part.picture]) continue;
    out[part.picture] = [((part.u ?? 0) * seconds) % 1, ((part.v ?? 0) * seconds) % 1];
  }
  return out;
}

/** The model's vertex shader, with the fog's dimming or none (gameBeams.ts's BEAM_FOG, NO_BEAM_FOG). */
export const streamVertex = (fog: string) => /* glsl */ `
varying vec2 vUv;
varying vec3 vThrough, vHaze;
varying float vViewZ;
${fog}
void main() {
  vUv = uv;
  vThrough = beamFog((modelMatrix * vec4(position, 1.0)).xyz);
  vHaze = beamHaze;
  vec4 view = modelViewMatrix * vec4(position, 1.0);
  vViewZ = view.z;
  gl_Position = projectionMatrix * view;
}`;

/**
 * The stream's pixel shader (shbc 1529962723) with its material's switches (1 or 0) and strengths: a distortion map
 * warps where the two color layers (and, when switched, the first alpha) are read; the color is the layers' sum (or
 * product) x the particle's color, the alpha that sum's red x the two alpha masks. A distortion map is BC5 signed: its
 * picture holds 128 + 127 x the value.
 */
export const STREAM_FRAGMENT = /* glsl */ `
uniform sampler2D texAlpha, tex01, tex02, texDistort, texAlpha02;
uniform vec4 transforms[5];
uniform vec2 slides[5];
uniform vec3 tint;
uniform float alpha, phase;
uniform vec2 uvCenter, distortion, rotate;
uniform vec4 polar;          // alpha 1, alpha 2, layer 1, layer 2
uniform float polarDistort;
uniform vec4 useAlpha;       // alpha 1, alpha 2, layer 1, layer 2
uniform vec4 invert;         // alpha 1, alpha 2, layer 1, layer 2
uniform vec4 randOffset;     // alpha 1, alpha 2, layer 1, layer 2
uniform float randDistort;
uniform vec3 distorted;      // alpha 1, layer 1, layer 2
uniform vec3 distortBy;      // alpha 1, layer 1, layer 2
uniform vec4 power;          // alpha 1, alpha 2, layer 1, layer 2
uniform vec4 gain;           // alpha 1, alpha 2, layer 1, layer 2
uniform float multiply, premultiplied, hazed;
varying vec2 vUv;
varying vec3 vThrough, vHaze;
varying float vViewZ;
${SOFT_EDGE_GLSL}
vec2 placed(int i, vec2 uv) { return uv * transforms[i].xy + transforms[i].zw + slides[i]; }
vec2 polarOf(vec2 uv) { vec2 d = uv - uvCenter; return vec2(atan(d.y, d.x) / 6.28318530718, 2.0 * length(d)); }
vec2 turned(vec2 uv, float a) { vec2 d = uv - 0.5; return vec2(d.x * cos(a) - d.y * sin(a), d.x * sin(a) + d.y * cos(a)) + 0.5; }
void main() {
  vec2 uv = vUv;
  vec2 uvD = mix(uv, polarOf(uv), polarDistort) + randDistort * (phase + 0.3);
  vec2 d = (texture2D(texDistort, placed(3, uvD)).rg * 255.0 - 128.0) / 127.0;
  vec2 dist = vec2((d.r * 2.0 - 1.0) * distortion.x, d.g * distortion.y);

  vec2 uvA1 = turned(uv, rotate.x) + randOffset.x * (phase + 0.6);
  uvA1 = mix(uvA1, polarOf(uv), polar.x) + distorted.x * distortBy.x * dist;
  vec4 a1s = texture2D(texAlpha, placed(0, uvA1));
  float a1 = mix(a1s.r, a1s.a, useAlpha.x);
  a1 = mix(a1, 1.0 - a1, invert.x);
  float A1 = clamp(gain.x * pow(max(a1, 0.0), power.x), 0.0, 1.0);

  vec2 uvA2 = turned(uv, rotate.y) + randOffset.y * (phase + 0.71);
  uvA2 = mix(uvA2, polarOf(uv), polar.y);
  vec4 a2s = texture2D(texAlpha02, placed(4, uvA2));
  float a2 = mix(a2s.r, a2s.a, useAlpha.y);
  a2 = mix(a2, 1.0 - a2, invert.y);
  float A2 = clamp(gain.y * pow(max(a2, 0.0), power.y), 0.0, 1.0);

  vec2 uv1 = uv + distorted.y * distortBy.y * dist + polar.z * (polarOf(uv) - uv);
  vec4 c1s = texture2D(tex01, placed(1, uv1 + randOffset.z * (phase + 0.6)));
  vec3 c1 = mix(c1s.rgb, c1s.aaa, useAlpha.z);
  c1 = mix(c1, 1.0 - c1, invert.z);
  vec3 C1 = clamp(gain.z * pow(max(c1, 0.0), vec3(power.z)), 0.0, 1.0);

  vec2 uv2 = mix(mix(uv, polarOf(uv), polar.w) + distorted.z * distortBy.z * dist, uv1 + phase + 0.3, randOffset.w);
  vec4 c2s = texture2D(tex02, placed(2, uv2));
  vec3 c2 = mix(c2s.rgb, c2s.aaa, useAlpha.w);
  c2 = mix(c2, 1.0 - c2, invert.w);
  vec3 C2 = clamp(gain.w * pow(max(c2, 0.0), vec3(power.w)), 0.0, 1.0);

  vec3 S = clamp(C1 + C2, 0.0, 1.0);
  vec3 rgb = mix(S, C1 * C2, multiply) * tint;
  float a = mix(S.r * A1 * A2, A1 * A2, premultiplied) * alpha;
  gl_FragColor = vec4(rgb * vThrough + vHaze * hazed, clamp(a * softEdge(vViewZ), 0.0, 1.0));
}`;

/** Exact: the material's DepthFadeRange, in units, for a file from before the service wrote it. */
const STREAM_SOFT_RANGE = 0.25;

const number = (constants: Record<string, number | boolean>, name: string, fallback: number): number => {
  const v = constants[name];
  return typeof v === 'number' && Number.isFinite(v) ? v : fallback;
};
const flag = (constants: Record<string, number | boolean>, name: string): number => (constants[name] === true ? 1 : 0);

/** A layer's material as the shader's uniforms (all but its pictures, tint, alpha and slides). */
export function streamUniforms(material: StreamMaterial): Record<string, number | number[] | number[][]> {
  const c = material.constants ?? {};
  const four = (names: string[], read: (name: string) => number) => names.map(read);
  return {
    transforms: material.transforms.slice(0, STREAM_PICTURES.length),
    uvCenter: [number(c, 'uvCenterU', 0.5), number(c, 'uvCenterV', 0.5)],
    distortion: [number(c, 'distortionXStrength', 0), number(c, 'yDistortionPower', 0)],
    rotate: [number(c, 'alpha01Rotate', 0), number(c, 'alpha02Rotate', 0)],
    polar: four(['texAlpha01Polar', 'texAlpha02Polar', 'tex01Polar', 'tex02Polar'], n => flag(c, n)),
    polarDistort: flag(c, 'texDistortPolar'),
    useAlpha: four(['alpha01UseAlpha', 'alpha02UseAlpha', 'tex01UseAlpha', 'tex02UseAlpha'], n => flag(c, n)),
    invert: four(['texAlpha01Invert', 'texAlpha02Invert', 'tex01Invert', 'tex02Invert'], n => flag(c, n)),
    randOffset: four(['alpha01RandOffset', 'alpha02RandOffset', 'tex01RandOffset', 'tex02RandOffset'], n => flag(c, n)),
    randDistort: flag(c, 'distRandOffset'),
    distorted: [flag(c, 'distortAlpha01'), flag(c, 'distortTex01'), flag(c, 'distortTex02')],
    distortBy: [number(c, 'alpha01DistMultiplier', 1), number(c, 'tex01DistMultiplier', 1), number(c, 'tex02DistMultiplier', 1)],
    power: four(['texAlphaPow', 'texAlpha02Pow', 'tex01Pow', 'tex02Pow'], n => number(c, n, 1)),
    gain: four(['texAlphaMult', 'texAlpha02Mult', 'tex01Mult', 'tex02Mult'], n => number(c, n, 1)),
    multiply: flag(c, 'multiplyTexs'),
    premultiplied: flag(c, 'premultipliedAlpha'),
  };
}

/**
 * The map's energy streams as a group to add to the court's model (their places are in the file's axes), played by
 * `clock` (seconds). `exposure` is 2 to the camera's exposure: the game's shader multiplies the stream's light by it.
 * `fog` is the scene's fog (gameFogUniforms), when it has one.
 * A layer whose color is black (or that the map gives none) adds nothing and is not drawn. Release with dispose.
 */
export function gameStream(THREE: Three, stream: GameStream, load: (url: string) => Texture, clock: () => number = () => performance.now() / 1000, exposure = 1,
  fog: Record<string, { value: unknown }> | null = null, behind: BehindUniforms | null = null) {
  const group = new THREE.Group();
  group.name = 'game-stream';
  const disposables: { dispose(): void }[] = [];
  const textures = new Map<string, Texture>();
  const picture = (id: number, place: number): Texture => {
    const key = String(id);
    let texture = textures.get(key);
    if (!texture) {
      texture = load(stream.pictures[key]);
      // Read as the file is (its first row the picture's top, as the game's texcoords), and tiled
      texture.flipY = false;
      texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
      // An sRGB bitmap is sampled as linear light (the game's sampler decodes it); the distortion map is numbers
      const curve = stream.curves[key] ?? (place === STREAM_LINEAR_PICTURE ? 'linear' : 'srgb');
      texture.colorSpace = curve === 'srgb' ? THREE.SRGBColorSpace : THREE.NoColorSpace;
      textures.set(key, texture);
    }
    return texture;
  };
  const model = streamGeometry(stream.mesh);
  const unit = stream.unitMeters;
  const worldUp = new THREE.Vector3(0, 1, 0);

  stream.placed.forEach((placed, p) => {
    // The sheet's frame: its length up the world, its width along the object's up (level here: the object lies on its
    // side), its thickness across both
    const width = new THREE.Vector3(...placed.up);
    width.addScaledVector(worldUp, -width.dot(worldUp));
    if (width.lengthSq() < 1e-8) width.set(...(placed.forward ?? [1, 0, 0])).addScaledVector(worldUp, -new THREE.Vector3(...(placed.forward ?? [1, 0, 0])).dot(worldUp));
    if (width.lengthSq() < 1e-8) width.set(1, 0, 0);
    width.normalize();
    const across = new THREE.Vector3().crossVectors(worldUp, width);
    const origin = new THREE.Vector3(...placed.position);

    stream.layers.forEach((layer, l) => {
      const color = layer.color === 'primary' ? placed.primary : placed.secondary;
      if (!triple(color) || color.every(v => v <= 0) || !layer.material) return;
      const positions = new Float32Array(model.positions.length);
      for (let i = 0; i < positions.length; i += 3) {
        const [a, up, w] = streamPoint(layer, placed.fxScale, [model.positions[i], model.positions[i + 1], model.positions[i + 2]]);
        positions[i] = origin.x + (across.x * a + worldUp.x * up + width.x * w) * unit;
        positions[i + 1] = origin.y + (across.y * a + worldUp.y * up + width.y * w) * unit;
        positions[i + 2] = origin.z + (across.z * a + worldUp.z * up + width.z * w) * unit;
      }
      const geometry = new THREE.BufferGeometry();
      geometry.setAttribute('position', new THREE.BufferAttribute(positions, 3));
      geometry.setAttribute('uv', new THREE.BufferAttribute(model.uvs, 2));
      geometry.setIndex(new THREE.BufferAttribute(model.indices, 1));
      const uniforms: Record<string, { value: unknown }> = {
        ...fog, ...(behind ?? behindUniforms(THREE)), hazed: { value: exposure },
        softRange: { value: number(layer.material.constants, 'depthFadeRange', STREAM_SOFT_RANGE) * placed.fxScale * unit },
      };
      for (const [name, value] of Object.entries(streamUniforms(layer.material))) {
        uniforms[name] = { value: Array.isArray(value) && Array.isArray(value[0]) ? (value as number[][]).map(v => new THREE.Vector4(...v as Quad)) : toVector(THREE, value as number | number[]) };
      }
      STREAM_PICTURES.forEach((name, i) => { uniforms[name] = { value: picture(layer.pictures[i], i) }; });
      uniforms['slides'] = { value: STREAM_PICTURES.map(() => new THREE.Vector2()) };
      uniforms['tint'] = { value: new THREE.Vector3() };
      uniforms['alpha'] = { value: 0 };
      // The particle's flipbook phase: frame index 1, no animation, so frac(1) = 0
      uniforms['phase'] = { value: 0 };
      // add_src_times_srcalpha: the destination plus the source times its alpha. MEASURED: only the sheet that faces the
      // camera is drawn (the model's two sheets face outward): with both, the fall is twice as bright as the game's
      // pictures and a rock that stands between the sheets shows as a dark notch the game does not have
      const material = new THREE.ShaderMaterial({
        vertexShader: streamVertex(fog ? BEAM_FOG : NO_BEAM_FOG), fragmentShader: STREAM_FRAGMENT, uniforms, transparent: true, depthWrite: false, side: THREE.FrontSide,
        blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor,
      });
      const mesh = new THREE.Mesh(geometry, material);
      mesh.name = `game-stream-${p}-${l}`;
      mesh.frustumCulled = false;
      mesh.userData[SORT_PLACE] = placed.position;
      group.add(mesh);
      disposables.push(geometry, material);

      const eye = new THREE.Vector3();
      mesh.onBeforeRender = (_renderer, _scene, camera: Camera) => {
        // In the court file's axes, as the stream's place (gameEffects.ts)
        group.worldToLocal(camera.getWorldPosition(eye));
        const distance = eye.distanceTo(origin) / unit;
        const light = distance > stream.lodDropDistance ? { intensity: 0, alpha: 0 } : streamLight(stream, layer, distance);
        (uniforms['tint'].value as InstanceType<Three['Vector3']>).set(color[0], color[1], color[2]).multiplyScalar(light.intensity * exposure);
        uniforms['alpha'].value = light.alpha;
        const slides = uniforms['slides'].value as InstanceType<Three['Vector2']>[];
        streamSlide(layer, clock()).forEach(([u, v], i) => slides[i].set(u, v));
      };
    });
  });

  return {
    group,
    dispose: () => {
      for (const thing of disposables) thing.dispose();
      for (const texture of textures.values()) texture.dispose();
    },
  };
}

function toVector(THREE: Three, value: number | number[]): unknown {
  if (!Array.isArray(value)) return value;
  if (value.length === 2) return new THREE.Vector2(...value as [number, number]);
  if (value.length === 3) return new THREE.Vector3(...value as Triple);
  return new THREE.Vector4(...value as Quad);
}

import { flatCamera } from './gameDepth';
import { BloomRenderer, canBloom, GameBloom, gameBloom, GameBloomSettings, LEVEL_BLOOM } from './gameBloom';
import { gameRays } from './gameRays';
import { GAME_METER, gameMeter, MeterRenderer } from './gameMeter';

/**
 * Halo Infinite's own SDR display transform, for the real court when its file carries the game's grade table
 * (scene.extras.environment.display, baked by the render service from the game's display LUTs). The scene is drawn into
 * a float target and one fullscreen pass turns it into the screen's colors as the game's final passes do:
 *
 * - the final pixel shader (exsh 16, ps -1131650826, chosen by postprocess_player_view 0x140682b10): each channel above
 *   t0 eases toward t1 (psPreGradeTonemapAndPaperWhite = 10, 50, 200 nits paper white), then PQ (ST.2084) of the value
 *   times 1e-4 times the paper white, then the grade table at (pq - 0.5) * 31/32 + 0.5 (its 32 texels);
 * - the composite to the display (cbCompositeToDisplayConstants, 0x1404a5028): back from PQ, over the paper white, and
 *   the sRGB curve, into the screen's 8 bits (clipped at 1).
 *
 * The game multiplies its light by the camera's exposure, 2^E (pvExposure), in its shaders: the lit scene, the sky, the
 * fog's light and the effects alike. Here the court is lit in the game's own units (its sun, its sky's light, its fog)
 * and the pass multiplies the whole frame by that one exposure. The game measures E from its lit scene (its
 * auto-exposure, 0x140596ca8: gameMeter.ts): see GAME_EXPOSURE_EV.
 * The game's bloom is added before the shoulder (gameBloom.ts), where the renderer can draw into its pictures.
 * With the game's temporal antialiasing (`temporal`: gameTemporal.ts) the two are apart: the graded picture is
 * antialiased between them, and the composite sharpens it. Without it (four samples a pixel, no history) nothing is.
 */
type Three = typeof import('three');

/**
 * Exact: the exposure range (minimum -1, maximum +1 stops) and the sky exposure offset (0 stops) of the level's dws
 * (dwsg -760765905, its Dynamic Camera FX block), which the game meters with while a dws is live (0x140657520), not the
 * level's own camera effects (0 to 4, sky -2.5).
 */
export const EXPOSURE_RANGE_EV = [-1, 1] as const;
export const SKY_EXPOSURE_OFFSET_EV = 0;
/**
 * The camera's exposure, in stops, where it is not measured (gameMeter.ts): the range's minimum. MEASURED on the game's
 * own pictures of Sigma Stadium: within 0.1 stops of it in most views, up to 0.8 above it where the view is mostly
 * shade (the meter drives the median light on the surfaces to 2^-0.5). A map lit far dimmer (a sky intensity near 1)
 * would sit higher.
 */
export const GAME_EXPOSURE_EV = -1;
/** Exact (ps -1131650826): the grade table is read at (pq - 0.5) * (n - 1) / n + 0.5. */
export const lutScale = (size: number): number => (size - 1) / size;

/** The game's display settings and grade table, from the court's environment; null when the file has none. */
export interface GameDisplaySettings {
  size: number;
  /** The table's PQ values, 0 to 65535, RGB, red fastest, then green, then blue. */
  lut: Uint16Array;
  paperWhite: number;
  shoulder: [number, number];
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const positive = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v > 0;

const fromBase64 = (text: string): Uint8Array | null => {
  try {
    return Uint8Array.from(atob(text), c => c.codePointAt(0) ?? 0);
  } catch {
    return null;
  }
};

/** The display transform's settings from a court's environment (scene.extras.environment), or null without a usable one. */
export function readGameDisplay(raw: unknown): GameDisplaySettings | null {
  const display = record(record(raw)['display']);
  const { size, lut, paperWhite, shoulder, encoding } = display;
  if (!positive(size) || !Number.isInteger(size) || typeof lut !== 'string' || encoding !== 'uint16-le-rgb') return null;
  if (!positive(paperWhite) || !Array.isArray(shoulder) || shoulder.length !== 2 || !shoulder.every(positive) || shoulder[1] <= shoulder[0]) return null;
  const bytes = fromBase64(lut);
  if (bytes?.length !== size ** 3 * 3 * 2) return null;
  const view = new DataView(bytes.buffer);
  const values = new Uint16Array(size ** 3 * 3);
  for (let i = 0; i < values.length; i++) values[i] = view.getUint16(i * 2, true);
  return { size, lut: values, paperWhite, shoulder: [shoulder[0], shoulder[1]] };
}

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }`;

/** Back from PQ, and the screen's curve. */
const BACK = /* glsl */ `
vec3 pqInverse(vec3 v) {
  vec3 p = exp2(log2(max(v, vec3(0.0))) * (1.0 / 78.84375));
  return exp2(log2(max(p - 0.8359375, vec3(0.0)) / (18.8515625 - 18.6875 * p)) * (1.0 / 0.159301758));
}
vec3 srgb(vec3 l) { return mix(l * 12.92, 1.055 * pow(l, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), l)); }
`;

/**
 * Exact: the composite's sharpening of the antialiased picture (`cas_`, ps -546580304 of exsh 204, set up at
 * 0x140846264): what a pixel has over the four beside it, times the strength, less where they are near black or white,
 * and 0.28 of it where the pixel is the brighter. The strength is the player's own "Sharpening" setting over 100: 60
 * unless they changed it.
 */
export const GAME_SHARPENING = { strength: 0.6, brighter: 0.28 } as const;
/** The composite on its own, for the antialiased picture: alpha is how much its last frame counted (not sharpened while new). A picture smaller than the canvas (gameScale.ts) is brought to its size here; one as big is read pixel by pixel. */
export const COMPOSITE = /* glsl */ `
precision highp float;
varying vec2 vUv;
uniform sampler2D resolved;
uniform float paperWhite, strength;
${BACK}
void main() {
  vec2 beside = 1.0 / vec2(textureSize(resolved, 0));
  vec4 c = texture2D(resolved, vUv);
  vec4 n = texture2D(resolved, vUv + vec2(0.0, beside.y)), s = texture2D(resolved, vUv - vec2(0.0, beside.y));
  vec4 e = texture2D(resolved, vUv + vec2(beside.x, 0.0)), w = texture2D(resolved, vUv - vec2(beside.x, 0.0));
  float counted = max(0.8 * max(max(n.a, s.a), max(e.a, w.a)) * max(max(n.a, s.a), max(e.a, w.a)), c.a * c.a) * 3.0;
  float low = min(c.g, min(min(n.g, s.g), min(e.g, w.g))), high = max(c.g, max(max(n.g, s.g), max(e.g, w.g)));
  float room = clamp(min(low, 1.0 - high) / max(high, 1e-5), 0.0, 1.0);
  vec3 over = 4.0 * c.rgb - n.rgb - s.rgb - e.rgb - w.rgb;
  vec3 sharp = clamp(c.rgb + over * max(1.0 - counted, 0.0) * strength * mix(vec3(1.0), vec3(${GAME_SHARPENING.brighter}), step(vec3(0.0), over)) * room * room, 0.0, 1.0);
  gl_FragColor = vec4(srgb(clamp(pqInverse(sharp) * 10000.0 / paperWhite, 0.0, 1.0)), 1.0);
}`;

/** The final pass and the composite (see the top), with their constants as the listings have them. */
export const DISPLAY = /* glsl */ `
precision highp float;
precision highp sampler3D;
varying vec2 vUv;
uniform sampler2D scene;
uniform sampler3D lut;
uniform float exposure, t0, t1, paperWhite, lutScale;
uniform vec4 wash;
#ifdef GAME_BLOOM
uniform sampler2D bloom;
#endif
// ST.2084 (PQ): from a light in units of 10000 nits
vec3 pq(vec3 l) {
  vec3 p = exp2(log2(max(l, vec3(0.0))) * 0.159301758);
  return exp2(log2((p * 18.8515625 + 0.8359375) / (p * 18.6875 + 1.0)) * 78.84375);
}
${BACK}float shoulder(float c) { return c < t0 ? c : t0 + (t1 - t0) * (1.0 - exp2((c - t0) / (t1 - t0) * -1.44269502)); }
// The table filtered by hand as the game's trilinear clamp sampler does: a GPU may not filter a float 3D texture
vec3 graded(vec3 uvw) {
  float n = float(textureSize(lut, 0).x);
  vec3 p = clamp(uvw * n - 0.5, 0.0, n - 1.0), base = min(floor(p), vec3(n - 2.0)), f = p - base;
  ivec3 a = ivec3(base);
  vec3 c00 = mix(texelFetch(lut, a, 0).rgb, texelFetch(lut, a + ivec3(1, 0, 0), 0).rgb, f.x);
  vec3 c10 = mix(texelFetch(lut, a + ivec3(0, 1, 0), 0).rgb, texelFetch(lut, a + ivec3(1, 1, 0), 0).rgb, f.x);
  vec3 c01 = mix(texelFetch(lut, a + ivec3(0, 0, 1), 0).rgb, texelFetch(lut, a + ivec3(1, 0, 1), 0).rgb, f.x);
  vec3 c11 = mix(texelFetch(lut, a + ivec3(0, 1, 1), 0).rgb, texelFetch(lut, a + ivec3(1, 1, 1), 0).rgb, f.x);
  return mix(mix(c00, c10, f.y), mix(c01, c11, f.y), f.z);
}
void main() {
  vec4 drawn = texture2D(scene, vUv);
  vec3 c = min(drawn.rgb * exposure, vec3(65504.0));
  #ifdef GAME_BLOOM
  c += texture2D(bloom, vUv).rgb;
  #endif
  c = vec3(shoulder(c.r), shoulder(c.g), shoulder(c.b));
  vec3 g = mix(graded((pq(c * 0.0001 * paperWhite) - 0.5) * lutScale + 0.5), wash.rgb, wash.a);
  #ifdef GAME_TEMPORAL
  gl_FragColor = vec4(g, 1.0);
  #else
  vec3 shown = clamp(pqInverse(g) * 10000.0 / paperWhite, 0.0, 1.0);
  #ifdef GAME_METER
  // The frame's alpha is the light measured
  drawn.a = 1.0;
  #endif
  gl_FragColor = vec4(srgb(shown), drawn.a);
  #endif
}`;

/** What the pass asks of the renderer: WebGL's own. */
export interface DisplayRenderer extends BloomRenderer, MeterRenderer {
  capabilities?: { reversedDepthBuffer?: boolean };
  getRenderTarget(): unknown;
  getDrawingBufferSize(target: InstanceType<Three['Vector2']>): InstanceType<Three['Vector2']>;
}

/** The rays of the sun `toward` it, null without one, a bloom (`glow`) to be in or a depth to read. */
const raysOf = (THREE: Three, renderer: DisplayRenderer, { texture, depthTexture }: { texture: InstanceType<Three['Texture']>, depthTexture: InstanceType<Three['Texture']> | null }, exposed: { value: number }, glow: GameBloom | null, toward: InstanceType<Three['Vector3']> | null) =>
  (glow && toward && depthTexture ? gameRays(THREE, renderer, texture, depthTexture, exposed, toward, renderer.capabilities?.reversedDepthBuffer) : null);

/**
 * The game's display transform as a pass: `begin` before drawing the frame (it is drawn into the pass's float target, as
 * big as the canvas), `end` after it (the pass draws it to the screen). `exposure`, in stops, multiplies the whole frame
 * (0: what is drawn is taken as it is; see the top). The game's `bloom` is on it where the renderer can (null: none).
 * The rays of the sun `toward` it (gameRays.ts) are in the bloom where the frame's depth can be read (`temporal`).
 * With the `metered` exposure (gameMeter.ts) it is the camera's own, from what it sees, `exposure` where it cannot be.
 */
export function gameDisplayPass(THREE: Three, renderer: DisplayRenderer, settings: GameDisplaySettings, exposure = 0, bloom: GameBloomSettings | null = LEVEL_BLOOM, metered = GAME_METER, temporal = false, toward: InstanceType<Three['Vector3']> | null = null) {
  const { size } = settings;
  const rgba = new Float32Array(size ** 3 * 4);
  for (let i = 0; i < size ** 3; i++) {
    for (let c = 0; c < 3; c++) rgba[i * 4 + c] = settings.lut[i * 3 + c] / 65535;
    rgba[i * 4 + 3] = 1;
  }
  const lut = new THREE.Data3DTexture(rgba, size, size, size);
  lut.type = THREE.FloatType;
  lut.format = THREE.RGBAFormat;
  lut.minFilter = lut.magFilter = THREE.NearestFilter;
  lut.wrapS = lut.wrapT = lut.wrapR = THREE.ClampToEdgeWrapping;
  lut.needsUpdate = true;
  const target = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, samples: temporal ? 0 : 4 });
  if (temporal) target.depthTexture = new THREE.DepthTexture(1, 1, THREE.FloatType);
  const graded = temporal ? new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, depthBuffer: false, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter }) : null;
  const exposed = { value: 2 ** exposure };
  const glow = bloom && canBloom(renderer) ? gameBloom(THREE, renderer, target.texture, exposed, bloom) : null;
  const rays = raysOf(THREE, renderer, target, exposed, glow, toward);
  const meter = metered && renderer.readRenderTargetPixelsAsync ? gameMeter(THREE, renderer, target.texture, exposed, EXPOSURE_RANGE_EV, undefined, target.depthTexture) : null;
  const material = new THREE.ShaderMaterial({
    defines: { ...(temporal && { GAME_TEMPORAL: '' }), ...(glow && { GAME_BLOOM: '' }), ...(meter && { GAME_METER: '' }) },
    vertexShader: VERTEX, fragmentShader: DISPLAY, depthTest: false, depthWrite: false,
    uniforms: {
      scene: { value: target.texture }, lut: { value: lut }, exposure: exposed, bloom: { value: glow?.texture ?? null },
      t0: { value: settings.shoulder[0] }, t1: { value: settings.shoulder[1] }, paperWhite: { value: settings.paperWhite }, lutScale: { value: lutScale(size) }, wash: { value: new THREE.Vector4(0, 0, 0, 0) },
    },
  });
  const composite = temporal ? new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: COMPOSITE, depthTest: false, depthWrite: false,
    uniforms: { resolved: { value: null as InstanceType<Three['Texture']> | null }, paperWhite: { value: settings.paperWhite }, strength: { value: GAME_SHARPENING.strength as number } },
  }) : null;
  const copied = temporal ? new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: 'varying vec2 vUv; uniform sampler2D scene; void main() { gl_FragColor = texture2D(scene, vUv); }', depthTest: false, depthWrite: false, uniforms: { scene: { value: target.texture } } }) : null;
  const quad = new THREE.Mesh<InstanceType<Three['PlaneGeometry']>, InstanceType<Three['Material']>>(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  const screen = new THREE.Scene();
  screen.name = 'game-display';
  screen.add(quad);
  const camera = flatCamera(THREE);
  const canvasSize = new THREE.Vector2();
  let before: unknown = null, seenFrom: InstanceType<Three['Camera']> | null = null;
  return {
    material,
    target,
    exposed,
    composite,
    bloom: glow,
    rays,
    meter,
    /**
     * Turns the picture this far (0 to 1) toward a color, from the next frame on. EXACT (psHueSaturationMatrix, made at 0x1405e7404, in
     * the shaders that bake the table, shbc -624221837): graded x (1 - share) + color x share, in PQ as the table's values are.
     */
    wash(color: readonly [number, number, number], share: number) {
      (material.uniforms['wash'].value as InstanceType<Three['Vector4']>).set(...color, share);
    },
    /** What `end` draws on the canvas (its shader can be made before the first frame). */
    screen,
    /** Before the frame of `shown` from `camera` (what the exposure is measured of). */
    begin(shown?: InstanceType<Three['Object3D']>, from?: InstanceType<Three['Camera']>) {
      if (shown && from) meter?.look(shown, from);
      seenFrom = from ?? null;
      renderer.getDrawingBufferSize(canvasSize);
      if (target.width !== canvasSize.x || target.height !== canvasSize.y) {
        target.setSize(canvasSize.x, canvasSize.y);
        graded?.setSize(canvasSize.x, canvasSize.y);
      }
      before = renderer.getRenderTarget();
      renderer.setRenderTarget(target);
    },
    /**
     * The frame as drawn so far, for what is drawn next to read. One sample a pixel is drawn straight into the target's
     * picture, which cannot be read meanwhile: then it is a copy.
     */
    seen(): InstanceType<Three['Texture']> {
      if (!graded || !copied) return target.texture;
      quad.material = copied;
      renderer.setRenderTarget(graded);
      renderer.render(screen, camera);
      renderer.setRenderTarget(target);
      return graded.texture;
    },
    /**
     * After it: `resolve` antialiases the graded picture. Its light is not `measured` while the graphics card is busy with
     * new shaders: reading it back would hold the page up until they are done. The exposure goes on to its last aim.
     */
    end(resolve?: (graded: InstanceType<Three['Texture']>) => InstanceType<Three['Texture']>, measured = true) {
      if (measured) meter?.measure();
      glow?.draw(target.width, target.height, rays?.draw(seenFrom, target.width / Math.max(target.height, 1)));
      quad.material = material;
      if (graded && composite) {
        renderer.setRenderTarget(graded);
        renderer.render(screen, camera);
        composite.uniforms['resolved'].value = resolve?.(graded.texture) ?? graded.texture;
        quad.material = composite;
      }
      renderer.setRenderTarget(before);
      renderer.render(screen, camera);
    },
    dispose() {
      target.dispose();
      target.depthTexture?.dispose();
      graded?.dispose();
      composite?.dispose();
      copied?.dispose();
      glow?.dispose();
      rays?.dispose();
      meter?.dispose();
      lut.dispose();
      material.dispose();
      quad.geometry.dispose();
    },
  };
}

export type GameDisplayPass = ReturnType<typeof gameDisplayPass>;

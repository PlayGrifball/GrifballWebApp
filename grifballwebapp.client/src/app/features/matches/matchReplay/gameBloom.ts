/**
 * Halo Infinite's own bloom, for the real court in the game's display pass (gameDisplay.ts): the soft light around what
 * is brighter than 1 once the camera's exposure is on it. On Sigma Stadium that is mostly the sky, which reaches over
 * the edges of the towers and cliffs in front of it; a floor line is too thin to pass the threshold.
 *
 * Exact, exe 6.10026.19225.0 (0x140692610 and what it calls) and its shaders:
 * - it runs on the frame after its exposure and before the shoulder and the grade: the final pixel shader (-1131650826)
 *   adds it to the frame, then eases and grades the sum;
 * - its pictures have fixed sizes, whatever the screen's (0x1445aa880, their "screen" bit off): 640 x 360, 320 x 180,
 *   80 x 45 and 20 x 11;
 * - the frame is reduced to the first (-805363782: nine samples a 1080p pixel apart, each weighted by 1 / (10 + its
 *   luminance)) and blurred (-1602871918, 1294161067); what is brighter than the threshold goes to the second
 *   (829889779) and is blurred; that is averaged down to the third (2081580089) and blurred; the same again to the
 *   fourth; the three are added by their weights (1238142807), and the sum is blurred once more.
 * Not ported: the level's bloom blended over time with what the camera had before, and its steadying from frame to
 * frame (both end where this is), and the lens dirt (none on this level).
 * Ours: the pictures keep the game's heights and are as wide as the canvas's shape asks (the game's own at 16:9), so the
 * light spreads round on a narrow canvas too; and a pixel that is no number (a broken shader's) counts as black.
 */
import { flatCamera } from './gameDepth';

type Three = typeof import('three');

/** What the game's bloom is made with. */
export interface GameBloomSettings {
  /** How much of a color above the threshold blooms, and the brightness (the highest channel, after exposure) it starts at. */
  highlight: number;
  threshold: number;
  /** How much of every color blooms. */
  inherent: number;
  intensity: number;
  /** The weights of the large (sharpest), medium and small pictures. */
  layers: readonly [number, number, number];
  tint: readonly [number, number, number];
  /** The brightest a blurred sample counts as. */
  maximum: number;
}

/**
 * Exact: the Bloom block of the level's dws (dwsg -760765905; Forge has no setting that reaches it), its Highlight times
 * its Highlight Offset (1); and "Bloom max pixel intensity" of the game's rasterizer globals (rasg 92).
 */
export const LEVEL_BLOOM: GameBloomSettings = { highlight: 0.1, threshold: 1, inherent: 0, intensity: 0.5, layers: [0.3, 0.5, 0.4], tint: [1, 1, 1], maximum: 64 };

/** Exact: the pictures' heights (their widths at 16:9 are 640, 320, 80 and 20). */
export const BLOOM_HEIGHTS = [360, 180, 45, 11] as const;
/** The pictures' sizes for a canvas `aspect` times as wide as high. */
export const bloomSizes = (aspect: number): [number, number][] => BLOOM_HEIGHTS.map(height => [Math.max(1, Math.round(height * aspect)), height]);

/** Exact: the blur's five weights and the offsets of its samples, in texels (between two texels, which one sample reads as both). */
export const BLUR_WEIGHTS = [0.15967594, 0.26334801, 0.1221185, 0.03057316, 0.00412237] as const;
export const BLUR_OFFSETS = [0, 1.44028640, 3.36354756, 5.29317760, 7.23147535] as const;

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }`;

const HEAD = /* glsl */ `
precision highp float;
varying vec2 vUv;
uniform sampler2D picture;
uniform vec2 step1;
`;

/** The frame at its exposure, reduced: each sample a pixel of 1080 lines apart, the bright ones held back (`step1`). */
const REDUCE = /* glsl */ `${HEAD}
uniform float exposure;
void main() {
  vec3 sum = vec3(0.0);
  float weights = 0.0;
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
    vec3 c = texture2D(picture, vUv + vec2(float(x), float(y)) * step1).rgb * exposure;
    if (!all(lessThanEqual(abs(c), vec3(65504.0)))) c = vec3(0.0);
    float w = 1.0 / (10.0 + dot(c, vec3(0.3086, 0.6094, 0.082)));
    sum += c * w;
    weights += w;
  }
  gl_FragColor = vec4(min(sum / weights, vec3(65504.0)), 1.0);
}`;

const list = (values: readonly number[]) => values.map(v => v.toFixed(8)).join(', ');
/** One way of the blur (`step1`: a texel that way). The middle sample alone is not held to the maximum, as the game's. */
const BLUR = /* glsl */ `${HEAD}
uniform float maximum;
void main() {
  float weights[5] = float[5](${list(BLUR_WEIGHTS)});
  float offsets[5] = float[5](${list(BLUR_OFFSETS)});
  vec3 sum = texture2D(picture, vUv).rgb * weights[0];
  for (int i = 1; i < 5; i++) {
    vec2 reach = step1 * offsets[i];
    sum += (min(texture2D(picture, vUv + reach).rgb, vec3(maximum)) + min(texture2D(picture, vUv - reach).rgb, vec3(maximum))) * weights[i];
  }
  gl_FragColor = vec4(sum, 1.0);
}`;

/** What blooms of a color: by its highest channel, the part above the threshold. */
const BRIGHT = /* glsl */ `${HEAD}
uniform float highlight, threshold, inherent;
void main() {
  vec3 c = texture2D(picture, vUv).rgb;
  float top = max(max(c.r, c.g), c.b);
  float share = top > threshold ? highlight * (top - threshold) / top : 0.0;
  gl_FragColor = vec4(c * (share + inherent), 1.0);
}`;

/** The mean of eight texels a side (sixteen samples, each between four; `step1`: a texel of the picture read), kept a texel off its edge. */
const SMALLER = /* glsl */ `${HEAD}
void main() {
  vec3 sum = vec3(0.0);
  for (int y = -3; y <= 3; y += 2) for (int x = -3; x <= 3; x += 2) sum += texture2D(picture, clamp(vUv + vec2(float(x), float(y)) * step1, step1, 1.0 - step1)).rgb;
  gl_FragColor = vec4(sum / 16.0, 1.0);
}`;

const MERGE = /* glsl */ `${HEAD}
uniform sampler2D medium, small, rays;
uniform vec3 layers, tint;
uniform float raysOn;
void main() {
  vec3 sum = (texture2D(picture, vUv).rgb * layers.x + texture2D(medium, vUv).rgb * layers.y + texture2D(small, vUv).rgb * layers.z) * tint;
  if (raysOn > 0.0) sum += texture2D(rays, vUv).rgb;
  gl_FragColor = vec4(sum, 1.0);
}`;

/** What the bloom asks of the renderer: WebGL's own. */
export interface BloomRenderer {
  setRenderTarget(target: unknown): void;
  render(scene: InstanceType<Three['Object3D']>, camera: InstanceType<Three['Camera']>): void;
  extensions?: { has(name: string): boolean };
}

/** Whether the renderer can draw into the bloom's pictures (half floats). */
export const canBloom = (renderer: Pick<BloomRenderer, 'extensions'>): boolean =>
  ['EXT_color_buffer_float', 'EXT_color_buffer_half_float'].some(name => renderer.extensions?.has(name) === true);

/**
 * The bloom of a picture of the frame: `draw` fills `texture` with the light to add to the frame at its `exposure` (the
 * uniform the display pass multiplies the frame with). Fifteen small draws, about a million pixels in all whatever the
 * canvas's size; its pictures take 4.7 MB at 16:9.
 */
export function gameBloom(THREE: Three, renderer: BloomRenderer, frame: InstanceType<Three['Texture']>, exposure: { value: number }, settings: GameBloomSettings = LEVEL_BLOOM) {
  // Two of each size: a blur goes there and back
  const targets = BLOOM_HEIGHTS.map(() => [0, 1].map(() => new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, depthBuffer: false })));
  const [reduced, large, medium, small] = targets;
  const step1 = { value: new THREE.Vector2() };
  const pass = (fragmentShader: string, uniforms: Record<string, { value: unknown }> = {}) => new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader, depthTest: false, depthWrite: false, uniforms: { picture: { value: null }, step1, ...uniforms },
  });
  const { highlight, threshold, inherent, intensity, layers, tint, maximum } = settings;
  const passes = {
    reduce: pass(REDUCE, { exposure }),
    blur: pass(BLUR, { maximum: { value: maximum } }),
    bright: pass(BRIGHT, { highlight: { value: highlight }, threshold: { value: threshold }, inherent: { value: inherent } }),
    smaller: pass(SMALLER),
    merge: pass(MERGE, {
      medium: { value: medium[0].texture }, small: { value: small[0].texture },
      layers: { value: new THREE.Vector3(...layers).multiplyScalar(intensity) }, tint: { value: new THREE.Vector3(...tint) },
      rays: { value: null }, raysOn: { value: 0 },
    }),
  };
  const quad = new THREE.Mesh<InstanceType<Three['PlaneGeometry']>, InstanceType<Three['ShaderMaterial']>>(new THREE.PlaneGeometry(2, 2), passes.reduce);
  quad.frustumCulled = false;
  const scene = new THREE.Scene();
  scene.name = 'game-bloom';
  scene.add(quad);
  const camera = flatCamera(THREE);
  type Target = (typeof targets)[number][number];
  const draw = (material: InstanceType<Three['ShaderMaterial']>, picture: InstanceType<Three['Texture']>, to: Target, x: number, y: number) => {
    quad.material = material;
    material.uniforms['picture'].value = picture;
    step1.value.set(x, y);
    renderer.setRenderTarget(to);
    renderer.render(scene, camera);
  };
  /** Blurs a picture in place, through the other of its size. */
  const blur = ([to, over]: Target[]) => {
    draw(passes.blur, to.texture, over, 1 / to.width, 0);
    draw(passes.blur, over.texture, to, 0, 1 / to.height);
  };
  return {
    texture: large[1].texture,
    passes,
    targets,
    /** Draws the bloom of a frame `width` by `height`, with the sun's `rays` (gameRays.ts) in it; the renderer is left drawing into the bloom's picture. */
    draw(width: number, height: number, rays: InstanceType<Three['Texture']> | null = null) {
      passes.merge.uniforms['rays'].value = rays;
      passes.merge.uniforms['raysOn'].value = rays ? 1 : 0;
      const aspect = width / Math.max(height, 1);
      bloomSizes(aspect).forEach(([w, h], i) => targets[i].forEach(target => {
        if (target.width !== w || target.height !== h) target.setSize(w, h);
      }));
      draw(passes.reduce, frame, reduced[0], 1 / (1080 * aspect), 1 / 1080);
      blur(reduced);
      draw(passes.bright, reduced[0].texture, large[0], 0, 0);
      blur(large);
      draw(passes.smaller, large[0].texture, medium[0], 1 / large[0].width, 1 / large[0].height);
      blur(medium);
      draw(passes.smaller, medium[0].texture, small[0], 1 / medium[0].width, 1 / medium[0].height);
      blur(small);
      const [brightest, sum] = large;
      draw(passes.merge, brightest.texture, sum, 0, 0);
      blur([sum, brightest]);
    },
    dispose() {
      for (const target of targets.flat()) target.dispose();
      for (const material of Object.values(passes)) material.dispose();
      quad.geometry.dispose();
    },
  };
}

export type GameBloom = ReturnType<typeof gameBloom>;

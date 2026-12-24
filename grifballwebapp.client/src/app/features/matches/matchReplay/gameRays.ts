/**
 * Halo Infinite's crepuscular rays: the bright sky smeared away from the sun over the picture, which lays a pale veil with
 * shafts in it on the towers and cliffs in front of the sun. It is added to the bloom (gameBloom.ts).
 *
 * Exact, exe 6.10026.19225.0 (0x14084762c and what it calls) and its shaders (shdv 1042758225):
 * - the frame at its exposure where it is farther than the minimum caster distance from the camera (its first pass is
 *   drawn at that depth), black elsewhere, brought toward its own gray (990768262), read into 320 x 180 (863716868);
 * - from each pixel toward the sun's place on the screen, a sample every sample density x 4 units or a little more, a
 *   unit being half a pixel of that picture, each counting less than the one before (2068896582); as many samples as
 *   count for 1/256 or more, 64 at most;
 * - the distance to the sun is taken shorter by a mask read by the way to it, which is what makes shafts;
 * - its color is the tint x the cosine between the view and the sun; none with the sun behind the camera (0x1409b5b48);
 * - the bloom's three pictures are added, then the rays, and the sum is blurred (1238142807).
 * INFERRED: how much a sample counts of the one before, 1 - the decay rate (RAYS_KEPT). FITTED: RAYS_STRENGTH.
 * Ours: the frame is read into the small picture at once, not through a full-size one; it is the finished frame, where
 * the game takes the darker of that and the frame before its nearer see-through things; the mask's row is a table.
 */
import { DEPTH_GLSL, flatCamera } from './gameDepth';

type Three = typeof import('three');
type Vector3 = InstanceType<Three['Vector3']>;
type Texture = InstanceType<Three['Texture']>;

/** Exact: the Crepuscular Ray block of the level's dws (dwsg -760765905): on, from its sun, white; Forge has no setting that reaches it. */
export const LEVEL_RAYS = { saturation: 0.3, timeVariation: 0.1, decayRate: 0.24, maximumDistance: 1000, sampleDensity: 4, minimumCasterDistance: 300 } as const;
/**
 * INFERRED: a sample counts this much of the one before it. The shader multiplies by its "decay", which reads as the
 * level's rate itself (0.24) as far as the exe was followed; the game's pictures say otherwise: of 0.24 to 0.96, 0.70 to
 * 0.76 leaves the least of what our towers lack in shots 7 to 10, and 1 - 0.24 is 0.76.
 */
export const RAYS_KEPT = 1 - LEVEL_RAYS.decayRate;
/** FITTED: how much of the rays is added, one for every picture (shots 7 to 10 of Sigma Stadium,
 * whose own best are 0.057 to 0.074; shot 15, not in the fit, has 0.08). The level's "light shaft intensity" is 0.1; where the game applies it was not found. */
export const RAYS_STRENGTH = 0.07;
/** Exact: the small picture's height (320 x 180 at 16:9). */
export const RAYS_HEIGHT = 180;
/** Exact: what a unit of the game is in meters. */
const UNIT = 3.048;
/** Exact: the material's (19018) mask intensity and how often the mask goes round the sun. */
const MASK = { intensity: 1, turns: 2 } as const;
/** Exact: the mask (bitm 16769, linear) along the one line of it the shader reads, between its last row and its first. */
export const RAYS_MASK = [
  0.107, 0.079, 0.117, 0.168, 0.334, 0.474, 0.398, 0.235, 0.09, 0.028, 0.028, 0.028, 0.055, 0.136, 0.136, 0.136,
  0.135, 0.105, 0.105, 0.216, 0.263, 0.316, 0.472, 0.672, 0.762, 0.562, 0.562, 0.398, 0.298, 0.262, 0.202, 0.152,
  0.14, 0.155, 0.155, 0.069, 0.079, 0.103, 0.159, 0.204, 0.151, 0.151, 0.19, 0.285, 0.231, 0.173, 0.173, 0.231,
  0.442, 0.442, 0.335, 0.245, 0.124, 0.061, 0.061, 0.093, 0.132, 0.086, 0.086, 0.19, 0.316, 0.489, 0.489, 0.304,
  0.204, 0.159, 0.159, 0.176, 0.129, 0.05, 0.064, 0.103, 0.157, 0.229, 0.257, 0.205, 0.187, 0.187, 0.16, 0.148,
  0.147, 0.147, 0.119, 0.086, 0.089, 0.157, 0.195, 0.296, 0.354, 0.486, 0.416, 0.162, 0.101, 0.125, 0.211, 0.211,
  0.188, 0.116, 0.116, 0.257, 0.318, 0.26, 0.204, 0.262, 0.253, 0.349, 0.349, 0.253, 0.172, 0.286, 0.286, 0.247,
  0.262, 0.386, 0.422, 0.354, 0.395, 0.439, 0.395, 0.245, 0.159, 0.159, 0.132, 0.168, 0.203, 0.175, 0.134, 0.134,
] as const;
/** Exact: how many samples count for 1/256 or more, 64 at most (0x140847803). */
export const raySamples = (kept: number): number => (kept < 1 ? Math.min(64, Math.trunc(Math.log(1 / 256) / Math.log(kept))) : 64);

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }`;

/** The far frame at its exposure, each small pixel the four pixels round its middle. */
export const RAYS_FAR = /* glsl */ `
precision highp float;
${DEPTH_GLSL}
varying vec2 vUv;
uniform sampler2D picture;
uniform highp sampler2D depth;
uniform float exposure, edge;
vec3 far(ivec2 p) {
  if (DEPTH_NEARER(texelFetch(depth, p, 0).r, edge)) return vec3(0.0);
  vec3 c = texelFetch(picture, p, 0).rgb * exposure;
  if (!all(lessThanEqual(abs(c), vec3(65504.0)))) return vec3(0.0);
  return mix(vec3(dot(c, vec3(0.3086, 0.6094, 0.082))), c, ${LEVEL_RAYS.saturation.toFixed(4)});
}
void main() {
  ivec2 last = textureSize(picture, 0) - 1;
  vec2 at = vUv * vec2(last + 1) - 0.5, f = fract(at);
  ivec2 a = clamp(ivec2(floor(at)), ivec2(0), last), b = min(a + 1, last);
  gl_FragColor = vec4(mix(mix(far(a), far(ivec2(b.x, a.y)), f.x), mix(far(ivec2(a.x, b.y)), far(b), f.x), f.y), 1.0);
}`;

/** The small picture smeared from the sun (`place`, 0 to 1 over the picture where it is on it, its height downward as the game's). */
export const RAYS_SMEAR = /* glsl */ `
precision highp float;
varying vec2 vUv;
uniform sampler2D picture;
uniform vec2 place, size;
uniform float mask[${RAYS_MASK.length}];
uniform float strength;
void main() {
  vec2 toward = (place - vec2(vUv.x, 1.0 - vUv.y)) * size;
  float at = (atan(toward.x, toward.y) / 6.28318531 + 0.5) * ${MASK.turns.toFixed(1)} * ${RAYS_MASK.length.toFixed(1)} - 0.5;
  int i = int(floor(at));
  float shaft = mix(mask[(i + ${RAYS_MASK.length}) % ${RAYS_MASK.length}], mask[(i + ${RAYS_MASK.length + 1}) % ${RAYS_MASK.length}], fract(at));
  vec2 way = toward * 2.0 * mix(${LEVEL_RAYS.timeVariation.toFixed(4)}, ${MASK.intensity.toFixed(4)}, shaft);
  float whole = length(way), reach = min(whole, ${(LEVEL_RAYS.maximumDistance * 4).toFixed(1)});
  int steps = min(int(reach / ${(LEVEL_RAYS.sampleDensity * 4).toFixed(1)}), 64), count = clamp(steps, 1, ${raySamples(RAYS_KEPT)});
  vec2 step1 = steps > 0 ? way / whole * reach / float(steps) * 0.5 / size * vec2(1.0, -1.0) : vec2(0.0);
  vec3 sum = vec3(0.0);
  float weight = 1.0, weights = 0.0;
  for (int k = 0; k < count; k++) {
    sum += texture2D(picture, vUv + step1 * float(k)).rgb * weight;
    weights += weight;
    weight *= ${RAYS_KEPT.toFixed(4)};
  }
  gl_FragColor = vec4(sum / weights * strength, 1.0);
}`;

/** What the rays ask of the renderer: WebGL's own. */
export interface RaysRenderer {
  setRenderTarget(target: unknown): void;
  render(scene: InstanceType<Three['Object3D']>, camera: InstanceType<Three['Camera']>): void;
}
/** The camera a frame was drawn from. */
export type RaysCamera = Pick<InstanceType<Three['Camera']>, 'matrixWorldInverse' | 'projectionMatrix'>;

/**
 * The depth the casters end at. A camera that does not see that far has it among the pieces kept just inside its far
 * plane (gameFar.ts), at the depth they are given; a piece of the court in the last stretch before that plane has the
 * same depths, and counts as far too.
 */
function castersEnd(p: readonly number[], reversed: boolean): number {
  const meters = LEVEL_RAYS.minimumCasterDistance * UNIT, seen = (p[14] - p[10] * meters) / meters;
  if (reversed) return seen > 0 ? seen : p[14] / (p[10] + 1) / meters / 2;
  return ((seen < 1 ? seen : 1 - p[14] / (p[10] - 1) / meters) + 1) / 2;
}

/**
 * Where the sun (`toward` it, a unit vector in the scene) stands on the picture, 0 to 1 with its height downward, how much
 * it counts, and the depth the casters end at. Null with the sun behind the camera: there are no rays then.
 */
export function raysFrom(toward: Vector3, camera: RaysCamera, reversed: boolean): { x: number, y: number, facing: number, edge: number } | null {
  const seen = toward.clone().transformDirection(camera.matrixWorldInverse);
  if (seen.z > -1e-4) return null;
  const p = camera.projectionMatrix.elements;
  return {
    x: 0.5 - (p[0] * seen.x + p[8] * seen.z) / seen.z / 2, y: 0.5 + (p[5] * seen.y + p[9] * seen.z) / seen.z / 2,
    facing: -seen.z, edge: castersEnd(p, reversed),
  };
}

/** The rays of a frame with its depth: `draw` gives the light to add to its bloom. Two small draws, 115200 pixels in all at 16:9. */
export function gameRays(THREE: Three, renderer: RaysRenderer, frame: Texture, depth: Texture, exposure: { value: number }, toward: Vector3, reversed = false) {
  const target = () => new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, depthBuffer: false });
  const far = target(), smeared = target();
  const material = (fragmentShader: string, uniforms: Record<string, { value: unknown }>) => new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader, depthTest: false, depthWrite: false, uniforms });
  const size = new THREE.Vector2(), place = new THREE.Vector2();
  const passes = {
    far: material(RAYS_FAR, { picture: { value: frame }, depth: { value: depth }, exposure, edge: { value: 0 } }),
    smear: material(RAYS_SMEAR, { picture: { value: far.texture }, place: { value: place }, size: { value: size }, mask: { value: [...RAYS_MASK] }, strength: { value: 0 } }),
  };
  const quad = new THREE.Mesh<InstanceType<Three['PlaneGeometry']>, InstanceType<Three['ShaderMaterial']>>(new THREE.PlaneGeometry(2, 2), passes.far);
  quad.frustumCulled = false;
  const scene = new THREE.Scene();
  scene.name = 'game-rays';
  scene.add(quad);
  const flat = flatCamera(THREE);
  return {
    passes,
    /**
     * The rays of the frame `camera` saw, `aspect` times as wide as high, drawn; null, and nothing drawn, with the sun
     * behind it. Without a camera (the passes drawn once ahead, for their shaders) it draws black and gives null.
     */
    draw(camera: RaysCamera | null, aspect: number): Texture | null {
      const from = camera ? raysFrom(toward, camera, reversed) : { x: 0, y: 0, facing: 0, edge: 0 };
      if (!from) return null;
      const width = Math.max(1, Math.round(RAYS_HEIGHT * aspect));
      for (const one of [far, smeared]) if (one.width !== width || one.height !== RAYS_HEIGHT) one.setSize(width, RAYS_HEIGHT);
      size.set(width, RAYS_HEIGHT);
      place.set(from.x, from.y);
      passes.far.uniforms['edge'].value = from.edge;
      passes.smear.uniforms['strength'].value = from.facing * RAYS_STRENGTH;
      for (const [pass, to] of [[passes.far, far], [passes.smear, smeared]] as const) {
        quad.material = pass;
        renderer.setRenderTarget(to);
        renderer.render(scene, flat);
      }
      return camera ? smeared.texture : null;
    },
    dispose() {
      far.dispose();
      smeared.dispose();
      for (const pass of Object.values(passes)) pass.dispose();
      quad.geometry.dispose();
    },
  };
}

export type GameRays = ReturnType<typeof gameRays>;

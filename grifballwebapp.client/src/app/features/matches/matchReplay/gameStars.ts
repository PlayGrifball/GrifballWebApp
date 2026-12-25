/**
 * The stars of Halo Infinite's sky dome, which show by day: the level's sky object carries a star sphere drawn
 * additively over the sky pass. The court's file carries what it draws with (scene.extras.environment.stars, written by
 * the render service's stars.py): the material's constants, the dome's UVs and its two pictures.
 *
 * Exact, read from the game's material and its pixel shader:
 *   base = colorIntensity * color(uv * tiling) * tint
 *   light = (skyColorPosZ + the view's sky tint) * skyIntensity + primarySunColor * the view's sun intensity
 *           + staticTint * staticTintIntensity
 *   rgb = light * base + (emissive(uv * emissiveTiling) * emissiveColor + base) * emissiveIntensity, added to the sky,
 *   times lerp(pvExposure, pvAltExposure, saturate(luminance(rgb))): the view's exposure, since the game gives both
 *   the same value here (pvAltExposure = pvExposure x 2^(self-illumination exposure - exposure), 0x14085398c; the
 *   level's dws has no offset between them).
 * Measured on the dome's mesh: its UVs, two stereographic discs split a little above the horizon (domeUv).
 * The view's sky tint and sun intensity are set by the game's native code (starsView: the level's sky tint times the
 * map's sky light intensity, and the sun's intensity).
 *
 * The stars are part of the sky the game's fog pass then covers (gameFog.ts: color x T + light on every pixel, the
 * sky's too), so they reach the camera times the fog's own transmittance for the sky in their direction
 * (starsThroughFog): an eighth level with the horizon, more higher up. Exact: the pass and its transmittance.
 * INFERRED from the game's own pictures of Sigma Stadium (2026-12-23), not traced: that the dome is drawn before the
 * pass. MEASURED there (shots 8 and 10, a sky of about 180 / 240 / 255): 682 and 643 star peaks per megapixel of sky
 * at 1080p, the median adding 0.06 and 0.10 linear display light. MEASURED in this scene through the fog (1280x720,
 * the same sky boxes): 745 and 868 as at 1080p, medians 0.12; with nothing in the way the same formula gives
 * (MODELED on the game's sky) 1300 and 0.23.
 *
 * A star is two or three texels of the picture across and a texel is about 0.8 of a pixel at 1080p (the picture tiled
 * 8 x 8 over a disc): the game's stars are two pixels or so wide there for that reason alone. On a smaller canvas
 * they are one pixel. The game's sampler is the material's (a plain Sample); whether its bitmap has smaller copies was
 * not read, and none are used here.
 * The stars drift: the material (mat -1094149138) slides both pictures on their tiles by time (STARS_SLIDE). Its UV
 * offset map adds nothing (a single texel of zero). Not drawn: its fifth time function, a noise 50 times a second on
 * the emissive intensity (a twinkle; how the game puts it on the constant was not read).
 */
import { BEHIND, FARTHEST } from './gameDepth';
import { leaveOut } from './gameSharedUniforms';
import { FOG_GLSL, SKY_FOG_METERS } from './gameFog';
import { GAME_AXES } from './gameSky';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;

type Rgb = [number, number, number];
type Pair = [number, number];

/** One of the dome's two discs: uv = center + matrix q, rows u and v (v down the picture). */
export interface StarDisc {
  center: Pair;
  matrix: [Pair, Pair];
}

/** The star sphere, from the court's environment. */
export interface GameStars {
  tint: Rgb;
  colorIntensity: number;
  tiling: Pair;
  emissiveColor: Rgb;
  emissiveIntensity: number;
  emissiveTiling: Pair;
  skyColorPosZ: Rgb;
  skyIntensity: number;
  primarySunColor: Rgb;
  staticTint: Rgb;
  staticTintIntensity: number;
  /** The unit direction's height (the game's z) at and above which the upper disc is used. */
  split: number;
  upper: StarDisc;
  lower: StarDisc;
  /** The star picture (sRGB) and the emissive mask (linear), as URLs. */
  pictures: { color: string, twinkle: string };
}

/**
 * How far the star pictures slide on their tiles, in tiles a second along u and v. Exact: the material's time functions,
 * sawtooths of 0.001 a second from 0 to 1 on the u of both pictures' transforms and from 0 to -1 on their v. MEASURED:
 * in the game's pictures of Sigma Stadium (one paused moment) 398 of 414 stars lie within 2 texels of the picture slid by
 * (-0.0962, 0.0962) tiles, 903.8 s of it. INFERRED: the wave is a sawtooth.
 */
export const STARS_SLIDE: Pair = [0.001, -0.001];

/** A slide of so much a second at `seconds`, within one turn of the picture. */
export const slideAt = (perSecond: number, seconds: number): number => (perSecond * seconds) % 1;

/** What the game's native code gives the star shader each view; not in its files. */
export interface StarsView {
  skyTint: readonly number[];
  sunIntensity: readonly number[];
}

/** A view that adds nothing: no sky tint, no sun term. The light is then the material's own. */
export const STARS_VIEW: StarsView = { skyTint: [0, 0, 0], sunIntensity: [0, 0, 0] };

/**
 * What the game gives the star shader in a view of this court: pvSkyTint, the level's sky tint times the sky light
 * intensity (the map's own when it sets one, else the level's), and pvSunIntensity, the sun's intensity (the map's,
 * else the level's). STARS_VIEW's nothing for whatever the environment does not carry.
 */
export function starsView(environment: unknown): StarsView {
  const raw = environment as { dws?: { sky?: { skyTint?: unknown, intensity?: unknown }, sun?: { intensity?: unknown } }, mapLighting?: { skyLightIntensity?: unknown, sunIntensity?: unknown } } | null;
  const finite = (value: unknown) => typeof value === 'number' && Number.isFinite(value) ? value : null;
  const tint = numbers(raw?.dws?.sky?.skyTint, 3);
  const sky = finite(raw?.mapLighting?.skyLightIntensity) ?? finite(raw?.dws?.sky?.intensity);
  const sun = finite(raw?.mapLighting?.sunIntensity) ?? finite(raw?.dws?.sun?.intensity) ?? 0;
  return {
    skyTint: tint && sky !== null ? tint.map(v => v * sky) : STARS_VIEW.skyTint,
    sunIntensity: [sun, sun, sun],
  };
}

function numbers(raw: unknown, count: number): number[] | null {
  return Array.isArray(raw) && raw.length === count && raw.every(v => typeof v === 'number' && Number.isFinite(v)) ? raw as number[] : null;
}

function disc(raw: unknown): StarDisc | null {
  const d = raw as { center?: unknown, matrix?: unknown } | null;
  const center = numbers(d?.center, 2);
  const rows = Array.isArray(d?.matrix) && d.matrix.length === 2 ? d.matrix.map(row => numbers(row, 2)) : null;
  return center && rows?.[0] && rows[1] ? { center: center as Pair, matrix: [rows[0] as Pair, rows[1] as Pair] } : null;
}

/** The star sphere in the court's environment; null when the file carries none (an older file, a phone's copy). */
export function readGameStars(environment: unknown): GameStars | null {
  const raw = (environment as { stars?: Record<string, unknown> } | null)?.stars;
  if (!raw || typeof raw !== 'object') return null;
  const dome = raw['dome'] as { split?: unknown, upper?: unknown, lower?: unknown } | undefined;
  const pictures = raw['pictures'] as { color?: unknown, twinkle?: unknown } | undefined;
  const upper = disc(dome?.upper), lower = disc(dome?.lower);
  const rgb = (key: string) => numbers(raw[key], 3) as Rgb | null;
  const pair = (key: string) => numbers(raw[key], 2) as Pair | null;
  const number = (key: string) => typeof raw[key] === 'number' && Number.isFinite(raw[key]) ? raw[key] : null;
  const read = {
    tint: rgb('tint'), colorIntensity: number('colorIntensity'), tiling: pair('tiling'),
    emissiveColor: rgb('emissiveColor'), emissiveIntensity: number('emissiveIntensity'), emissiveTiling: pair('emissiveTiling'),
    skyColorPosZ: rgb('skyColorPosZ'), skyIntensity: number('skyIntensity'), primarySunColor: rgb('primarySunColor'),
    staticTint: rgb('staticTint'), staticTintIntensity: number('staticTintIntensity'),
    split: typeof dome?.split === 'number' && Number.isFinite(dome.split) ? dome.split : null, upper, lower,
    pictures: typeof pictures?.color === 'string' && typeof pictures.twinkle === 'string' ? { color: pictures.color, twinkle: pictures.twinkle } : null,
  };
  return Object.values(read).every(value => value !== null) ? read as GameStars : null;
}

/** A scene direction (x, y up, z) in the game's axes (z up), as the court's file is turned: x = -z, y = -x, z = y. */
export function gameDirection(scene: readonly number[]): Rgb {
  return [-scene[2], -scene[0], scene[1]];
}

/**
 * Where the dome's mesh puts a direction (the game's axes, any length but 0) in the star picture, before the tiling:
 * above the split q = (x, y) / (1 + z) on the upper disc, below it q = (x, y) / (1 - z) on the lower. The shader does
 * the same.
 */
export function domeUv(stars: Pick<GameStars, 'split' | 'upper' | 'lower'>, direction: readonly number[]): Pair {
  const length = Math.hypot(direction[0], direction[1], direction[2]);
  const [x, y, z] = [direction[0] / length, direction[1] / length, direction[2] / length];
  const above = z >= stars.split;
  const { center, matrix } = above ? stars.upper : stars.lower;
  const pole = above ? 1 + z : 1 - z;
  const qx = x / pole, qy = y / pole;
  return [center[0] + matrix[0][0] * qx + matrix[0][1] * qy, center[1] + matrix[1][0] * qx + matrix[1][1] * qy];
}

/** The light the star's base is multiplied by, per channel: the material's own and the view's. */
export function starsLight(stars: GameStars, view: StarsView = STARS_VIEW): Rgb {
  return [0, 1, 2].map(i => (stars.skyColorPosZ[i] + view.skyTint[i]) * stars.skyIntensity
    + stars.primarySunColor[i] * view.sunIntensity[i] + stars.staticTint[i] * stars.staticTintIntensity) as Rgb;
}

const VERTEX = /* glsl */ `${FARTHEST}varying vec3 vDirection;
uniform mat4 inverseProjection, cameraWorld;
void main() {
  vec4 v = inverseProjection * vec4(position.xy, 1.0, 1.0);
  vDirection = (cameraWorld * vec4(v.xyz / v.w, 0.0)).xyz;
  gl_Position = vec4(position.xy, FARTHEST, 1.0);
}`;

const FRAGMENT = /* glsl */ `
varying vec3 vDirection;
uniform sampler2D color, twinkle;
uniform vec3 tint, emissiveColor, light;
uniform vec2 slide, tiling, emissiveTiling, upperCenter, upperU, upperV, lowerCenter, lowerU, lowerV;
uniform float colorIntensity, emissiveIntensity, split, exposure;
void main() {
  vec3 g = normalize(vDirection);
  // The game's axes (z up), as the court's file is turned
  vec3 d = vec3(-g.z, -g.x, g.y);
  bool above = d.z >= split;
  vec2 q = d.xy / (above ? 1.0 + d.z : 1.0 - d.z);
  vec2 uv = above ? upperCenter + vec2(dot(upperU, q), dot(upperV, q)) : lowerCenter + vec2(dot(lowerU, q), dot(lowerV, q));
  vec3 base = colorIntensity * texture2D(color, uv * tiling + slide).rgb * tint;
  vec3 em = texture2D(twinkle, uv * emissiveTiling + slide).rgb * emissiveColor;
  vec3 rgb = (light * base + (em + base) * emissiveIntensity) * exposure;
  gl_FragColor = vec4(rgb, 1.0);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;

/**
 * The stars as a mesh drawn over the sky and behind everything else (put it in the scene with the sky's mesh): added to
 * what is there, as the game adds them. `load` gives a picture's texture; `exposure` is the view's (2 to the camera's
 * exposure in stops, as the beams take it); `view` the game's per-view sky tint and sun intensity (starsView). Under
 * the game's fog, starsThroughFog its material. The stars drift by `clock` (seconds). Release with dispose.
 */
export function gameStarsMesh(THREE: Three, stars: GameStars, load: (url: string) => Texture, exposure = 1, view: StarsView = STARS_VIEW,
  clock: () => number = () => performance.now() / 1000) {
  const picture = (url: string, srgb: boolean) => {
    const texture = load(url);
    texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
    // The picture's rows as the game samples them, and no smaller copies: the two discs' edges would smear across them
    texture.flipY = false;
    texture.generateMipmaps = false;
    texture.minFilter = texture.magFilter = THREE.LinearFilter;
    texture.colorSpace = srgb ? THREE.SRGBColorSpace : THREE.NoColorSpace;
    return texture;
  };
  const textures = [picture(stars.pictures.color, true), picture(stars.pictures.twinkle, false)];
  const v2 = (c: readonly number[]) => new THREE.Vector2(c[0], c[1]);
  const v3 = (c: readonly number[]) => new THREE.Vector3(c[0], c[1], c[2]);
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: FRAGMENT, depthWrite: false,
    // Not `transparent`: three.js draws those after every solid piece, whatever their order, and the stars would lie over the court
    blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor,
    uniforms: {
      color: { value: textures[0] }, twinkle: { value: textures[1] },
      inverseProjection: { value: new THREE.Matrix4() }, cameraWorld: { value: new THREE.Matrix4() },
      tint: { value: v3(stars.tint) }, colorIntensity: { value: stars.colorIntensity }, tiling: { value: v2(stars.tiling) },
      slide: { value: new THREE.Vector2() },
      emissiveColor: { value: v3(stars.emissiveColor) }, emissiveIntensity: { value: stars.emissiveIntensity },
      emissiveTiling: { value: v2(stars.emissiveTiling) }, light: { value: v3(starsLight(stars, view)) },
      split: { value: stars.split }, exposure: { value: exposure },
      upperCenter: { value: v2(stars.upper.center) }, upperU: { value: v2(stars.upper.matrix[0]) }, upperV: { value: v2(stars.upper.matrix[1]) },
      lowerCenter: { value: v2(stars.lower.center) }, lowerU: { value: v2(stars.lower.matrix[0]) }, lowerV: { value: v2(stars.lower.matrix[1]) },
    },
  });
  const mesh = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  mesh.name = 'game-stars';
  mesh.frustumCulled = false;
  mesh.renderOrder = BEHIND.stars;
  mesh.onBeforeRender = (_renderer, _scene, camera) => {
    material.uniforms['inverseProjection'].value.copy(camera.projectionMatrixInverse);
    material.uniforms['cameraWorld'].value.copy(camera.matrixWorld);
    const seconds = clock();
    material.uniforms['slide'].value.set(slideAt(STARS_SLIDE[0], seconds), slideAt(STARS_SLIDE[1], seconds));
  };
  return {
    mesh,
    uniforms: material.uniforms,
    dispose: () => {
      for (const texture of textures) texture.dispose();
      material.dispose();
      mesh.geometry.dispose();
    },
  };
}

/**
 * The stars (gameStarsMesh's material) seen through the game's fog as the sky behind them is (gameFog.ts's fogTheSky):
 * their light times the fog's transmittance for the sky in each pixel's direction; the fog's own light is the sky's to
 * add, once. `uniforms` are the fog's (gameFogUniforms). Whether it was done (once).
 */
export function starsThroughFog(stars: { fragmentShader: string, uniforms: Record<string, { value: unknown }>, needsUpdate: boolean }, uniforms: Record<string, { value: unknown }>): boolean {
  const main = 'void main() {', drawn = 'gl_FragColor = vec4(rgb, 1.0);';
  if (!stars.fragmentShader.includes(main) || !stars.fragmentShader.includes(drawn) || stars.fragmentShader.includes('starsThrough')) return false;
  Object.assign(stars.uniforms, uniforms);
  leaveOut(stars.uniforms);
  stars.fragmentShader = stars.fragmentShader
    .replace(main, `${GAME_AXES}\n${FOG_GLSL}${main}`)
    .replace(drawn, `vec3 starsThrough;
  gameFog(cameraPosition + g * ${SKY_FOG_METERS.toFixed(1)}, cameraPosition, starsThrough);
  gl_FragColor = vec4(rgb * starsThrough, 1.0);`);
  stars.needsUpdate = true;
  return true;
}

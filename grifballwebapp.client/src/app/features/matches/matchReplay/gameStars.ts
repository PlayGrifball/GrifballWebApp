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
 *   times the view's exposure.
 * Measured on the dome's mesh: its UVs, two stereographic discs split a little above the horizon (domeUv).
 * Not in the game's files (its native code sets them each view): the sky tint and the sun intensity. They are
 * `view` here, 0 until they are traced, so the light is the material's own.
 * The stars neither drift nor twinkle: the material's UV offset map is a single texel of zero.
 */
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

/** What the game's native code gives the star shader each view; not in its files. */
export interface StarsView {
  skyTint: readonly number[];
  sunIntensity: readonly number[];
}

/** Until the game's own values are traced: no sky tint, no sun term. */
export const STARS_VIEW: StarsView = { skyTint: [0, 0, 0], sunIntensity: [0, 0, 0] };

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

const VERTEX = /* glsl */ `
varying vec3 vDirection;
uniform mat4 inverseProjection, cameraWorld;
void main() {
  vec4 v = inverseProjection * vec4(position.xy, 1.0, 1.0);
  vDirection = (cameraWorld * vec4(v.xyz / v.w, 0.0)).xyz;
  gl_Position = vec4(position.xy, 1.0, 1.0);
}`;

const FRAGMENT = /* glsl */ `
varying vec3 vDirection;
uniform sampler2D color, twinkle;
uniform vec3 tint, emissiveColor, light;
uniform vec2 tiling, emissiveTiling, upperCenter, upperU, upperV, lowerCenter, lowerU, lowerV;
uniform float colorIntensity, emissiveIntensity, split, exposure;
void main() {
  vec3 g = normalize(vDirection);
  // The game's axes (z up), as the court's file is turned
  vec3 d = vec3(-g.z, -g.x, g.y);
  bool above = d.z >= split;
  vec2 q = d.xy / (above ? 1.0 + d.z : 1.0 - d.z);
  vec2 uv = above ? upperCenter + vec2(dot(upperU, q), dot(upperV, q)) : lowerCenter + vec2(dot(lowerU, q), dot(lowerV, q));
  vec3 base = colorIntensity * texture2D(color, uv * tiling).rgb * tint;
  vec3 em = texture2D(twinkle, uv * emissiveTiling).rgb * emissiveColor;
  gl_FragColor = vec4((light * base + (em + base) * emissiveIntensity) * exposure, 1.0);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;

/**
 * The stars as a mesh drawn over the sky and behind everything else (put it in the scene with the sky's mesh): added to
 * what is there, as the game adds them. `load` gives a picture's texture; `exposure` is the view's (2 to the camera's
 * exposure in stops, as the beams take it); `view` the game's per-view sky tint and sun intensity. Release with dispose.
 */
export function gameStarsMesh(THREE: Three, stars: GameStars, load: (url: string) => Texture, exposure = 1, view: StarsView = STARS_VIEW) {
  const picture = (url: string, srgb: boolean) => {
    const texture = load(url);
    texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
    // The picture's rows as the game samples them, and no smaller copies: the two discs' edges would smear across them
    texture.flipY = false;
    texture.generateMipmaps = false;
    texture.minFilter = texture.magFilter = THREE.LinearFilter;
    texture.colorSpace = srgb ? THREE.SRGBColorSpace : THREE.NoColorSpace;
    texture.needsUpdate = true;
    return texture;
  };
  const textures = [picture(stars.pictures.color, true), picture(stars.pictures.twinkle, false)];
  const v2 = (c: readonly number[]) => new THREE.Vector2(c[0], c[1]);
  const v3 = (c: readonly number[]) => new THREE.Vector3(c[0], c[1], c[2]);
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: FRAGMENT, depthTest: false, depthWrite: false,
    // Not `transparent`: three.js draws those after every solid piece, whatever their order, and the stars would lie over the court
    blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor,
    uniforms: {
      color: { value: textures[0] }, twinkle: { value: textures[1] },
      inverseProjection: { value: new THREE.Matrix4() }, cameraWorld: { value: new THREE.Matrix4() },
      tint: { value: v3(stars.tint) }, colorIntensity: { value: stars.colorIntensity }, tiling: { value: v2(stars.tiling) },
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
  // Right after the sky (-1000), before the court
  mesh.renderOrder = -999;
  mesh.onBeforeRender = (_renderer, _scene, camera) => {
    material.uniforms['inverseProjection'].value.copy(camera.projectionMatrixInverse);
    material.uniforms['cameraWorld'].value.copy(camera.matrixWorld);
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

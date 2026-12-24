/**
 * Halo Infinite's global reflection cubemap: what a surface mirrors where none of the level's placed reflection
 * cubemaps reaches it (the map's towers, rocks, water and far rings; the court's own floor lies in the map's Reflection
 * Volume, gameReflectionVolume.ts).
 *
 * EXACT (the game's deferred reflection pass, compute shaders with cbCubemapConstants, and the code that fills them):
 *   reflection = cube(reflect(view, normal), 10 x roughness) x tint x (sky visibility^2 x factor) x Fresnel x exposure
 * - the cube is the level's own bitmap (its dwsg's "Global Cubemap Texture"), sampled with the reflected ray as it is,
 *   in the level's axes. The Forge canvas's is an authored dusk landscape (a low orange sun, mountains, ground, stars),
 *   its sky 0.03 to 0.11: a hundredth of the sky the game draws over a map. A map's metal towers are dark for that;
 * - tint is the dwsg's Cubemap Tint x its intensity (1 on the canvas), the factor a render setting whose default is 1;
 * - the sky visibility is the light probes' at the pixel, squared.
 * The court's file carries the cube's largest level (environment.globalCubemap, the render service's cubemap.py): six
 * faces side by side in the top half of one picture, each pixel's color scaled by a power of two, that power as a gray
 * in the bottom half: color = top / 255 x 2^(bottom - 128), linear.
 *
 * REDUCED: the game reads a rougher surface from the bitmap's smaller levels, each blurred by its own filter; here the
 * largest level goes through three.js's filter for the surroundings picture (the same as the sky's did).
 * The probe pass keeps the visibility's square root, which this pass squares: it is the sky light's own visibility
 * (gameProbes.ts), in a court whose file carries the map's light probes.
 * INFERRED, in one that does not: the sky visibility is taken as the sky light's own stand-in (gameAmbient.ts: GAME_SKY_REACH x (0.6 + 0.4 x the normal's rise)), squared as the game squares it. Inside
 * the map's Reflection Volume nothing is changed (that cubemap has its own).
 *
 * A court's file without the cubemap keeps the stand-in it had: the level's own sky (gameSky.ts's asLevelSky).
 */
import { GAME_SKY_REACH, PROBE_LIGHT } from './gameAmbient';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Rgb = [number, number, number];

/** The level's global cubemap, from the court's environment. */
export interface GameCubemap {
  /** A face's side, in pixels. */
  size: number;
  /** The picture (see above), as a URL. */
  picture: string;
  /** What the game multiplies the cube by: the level's cubemap tint times its intensity. */
  tint: Rgb;
  /** The factor on the squared sky visibility (0: the visibility is not applied). */
  skyVisibilityFactor: number;
}

/** The picture's encoding this reads: what the render service names it. */
export const CUBEMAP_ENCODING = 'rgb / 255 * 2^(exponent - 128)';
/** The faces, in the picture's order: the game's axes (x forward, y left, z up). */
export const CUBEMAP_FACES = ['+x', '-x', '+y', '-y', '+z', '-z'] as const;

const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);

/** The global cubemap in the court's environment; null when the file carries none, or one stored another way. */
export function readGameCubemap(environment: unknown): GameCubemap | null {
  const raw = (environment as { globalCubemap?: Record<string, unknown> } | null)?.globalCubemap;
  if (!raw || typeof raw !== 'object') return null;
  const { size, picture, encoding, faces, tint, skyVisibilityFactor } = raw;
  const named = Array.isArray(faces) && faces.length === CUBEMAP_FACES.length && faces.every((face, i) => face === CUBEMAP_FACES[i]);
  if (!finite(size) || size < 1 || typeof picture !== 'string' || typeof encoding !== 'string' || !encoding.startsWith(CUBEMAP_ENCODING) || !named) return null;
  const tinted = Array.isArray(tint) && tint.length === 3 && tint.every(finite) ? [tint[0], tint[1], tint[2]] as Rgb : [1, 1, 1] as Rgb;
  return { size, picture, tint: tinted, skyVisibilityFactor: finite(skyVisibilityFactor) ? Math.max(0, skyVisibilityFactor) : 1 };
}

/**
 * Which face a direction (the game's axes) looks at and where on it, u and v in 0..1 with v down the face: Direct3D's
 * cube faces, as the game's bitmap has them. The shader does the same.
 */
export function cubemapFace(direction: readonly number[]): { face: number, u: number, v: number } {
  const [x, y, z] = direction, ax = Math.abs(x), ay = Math.abs(y), az = Math.abs(z);
  // The face, and u and v before they are scaled by the largest part
  let side: [number, number, number, number];
  if (ax >= ay && ax >= az) side = x > 0 ? [0, -z, -y, ax] : [1, z, -y, ax];
  else if (ay >= az) side = y > 0 ? [2, x, z, ay] : [3, x, -z, ay];
  else side = z > 0 ? [4, x, -y, az] : [5, -x, -y, az];
  const [face, u, v, m] = side;
  return { face, u: (u / m + 1) / 2, v: (v / m + 1) / 2 };
}

/** A pixel of the picture as its color: the top half's bytes and the bottom half's power of two. */
export function cubemapColor(top: readonly number[], exponent: number): Rgb {
  if (exponent === 0) return [0, 0, 0];
  const scale = 2 ** (exponent - 128) / 255;
  return [top[0] * scale, top[1] * scale, top[2] * scale];
}

const VERTEX = /* glsl */ `
varying vec3 vDirection;
void main() {
  vDirection = (modelMatrix * vec4(position, 0.0)).xyz;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`;

export const CUBEMAP_FRAGMENT = /* glsl */ `
varying vec3 vDirection;
uniform sampler2D picture;
uniform float size;
uniform vec3 tint;
// One pixel of a face: the color's bytes on top, its power of two under them
vec3 texel(float face, vec2 p) {
  vec2 at = (vec2(face * size, 0.0) + clamp(p, 0.0, size - 1.0) + 0.5) / vec2(6.0 * size, 2.0 * size);
  float power = floor(texture2D(picture, at + vec2(0.0, 0.5)).r * 255.0 + 0.5);
  return power < 0.5 ? vec3(0.0) : texture2D(picture, at).rgb * exp2(power - 128.0);
}
void main() {
  vec3 g = normalize(vDirection);
  // The game's axes (z up), as the court's file is turned
  vec3 d = vec3(-g.z, -g.x, g.y), a = abs(d);
  float face;
  vec2 uv;
  if (a.x >= a.y && a.x >= a.z) { face = d.x > 0.0 ? 0.0 : 1.0; uv = vec2(d.x > 0.0 ? -d.z : d.z, -d.y) / a.x; }
  else if (a.y >= a.z) { face = d.y > 0.0 ? 2.0 : 3.0; uv = vec2(d.x, d.y > 0.0 ? d.z : -d.z) / a.y; }
  else { face = d.z > 0.0 ? 4.0 : 5.0; uv = vec2(d.z > 0.0 ? d.x : -d.x, -d.y) / a.z; }
  // Between four pixels, each read whole: the powers of two do not blend
  vec2 p = (uv * 0.5 + 0.5) * size - 0.5, f = fract(p);
  p = floor(p);
  vec3 color = mix(mix(texel(face, p), texel(face, p + vec2(1.0, 0.0)), f.x), mix(texel(face, p + vec2(0.0, 1.0)), texel(face, p + vec2(1.0, 1.0)), f.x), f.y);
  gl_FragColor = vec4(color * tint, 1.0);
}`;

/**
 * The cubemap as a box round the origin, seen from inside, in the game's units: what a surroundings picture is drawn
 * from (the graphics' environmentOf). `picture` is the loaded picture's texture, which this sets up and owns. Release
 * with dispose.
 */
export function gameCubemapMesh(THREE: Three, cubemap: GameCubemap, picture: Texture) {
  // Each pixel as it is stored: the rows from the top, no blending, no color curve, no smaller copies
  picture.flipY = false;
  picture.generateMipmaps = false;
  picture.minFilter = picture.magFilter = THREE.NearestFilter;
  picture.colorSpace = THREE.NoColorSpace;
  picture.needsUpdate = true;
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: CUBEMAP_FRAGMENT, side: THREE.BackSide, depthTest: false, depthWrite: false,
    uniforms: { picture: { value: picture }, size: { value: cubemap.size }, tint: { value: new THREE.Vector3(...cubemap.tint) } },
  });
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(100, 100, 100), material);
  mesh.name = 'game-global-cubemap';
  mesh.frustumCulled = false;
  return {
    mesh,
    dispose: () => {
      picture.dispose();
      material.dispose();
      mesh.geometry.dispose();
    },
  };
}

/** A surroundings picture, as the graphics make one. */
export interface Surroundings {
  readonly texture: Texture;
  dispose(): void;
}

/**
 * The cubemap's surroundings picture, once its own picture has loaded: drawn through `environmentOf` from a scene that
 * holds the cubemap alone. Null when the graphics make none.
 */
export async function globalSurroundings(THREE: Three, cubemap: GameCubemap, load: (url: string) => Promise<Texture>, environmentOf: (scene: Object3D) => Surroundings | null): Promise<Surroundings | null> {
  const cube = gameCubemapMesh(THREE, cubemap, await load(cubemap.picture));
  const holder = new THREE.Scene();
  holder.add(cube.mesh);
  try {
    return environmentOf(holder);
  } finally {
    cube.dispose();
  }
}

/** The sky visibility's name in a lit material's program cache key. */
export const CUBEMAP_PATCH = 'game-global-cubemap';
/** three.js's line that takes a surface's reflection of its surroundings, in its standard shader's lights. */
export const CUBEMAP_LINE = 'vec3 iblRadiance = getIBLRadiance( geometryViewDir, geometryNormal, material.roughness );';
/** The chunk that line is in. */
export const CUBEMAP_CHUNK = 'lights_fragment_maps';
/**
 * The game's factor on the global cubemap: the sky's visibility squared, times the level's factor (none at 0, as in
 * the game). 1 while the cubemap is not shown (gameCubeReach 0) and inside the map's reflection volume.
 */
export const CUBEMAP_GLSL = /* glsl */ `
${PROBE_LIGHT}
uniform float gameCubeReach, gameCubeFactor;
uniform vec3 gameCubeBoxMin, gameCubeBoxMax;
float gameCubeVisibility( vec3 viewNormal, vec3 viewPosition ) {
	if ( gameCubeReach <= 0.0 || gameCubeFactor <= 0.0 ) return 1.0;
	vec3 gameCubeWorld = cameraPosition + ( vec4( - viewPosition, 0.0 ) * viewMatrix ).xyz;
	if ( all( greaterThan( gameCubeWorld, gameCubeBoxMin ) ) && all( lessThan( gameCubeWorld, gameCubeBoxMax ) ) ) return 1.0;
	if ( gameProbeLight.a >= 0.0 ) return gameProbeLight.a * gameCubeFactor;
	float gameCubeSeen = gameCubeReach * ( 0.6 + 0.4 * ( vec4( viewNormal, 0.0 ) * viewMatrix ).y );
	return gameCubeSeen * gameCubeSeen * gameCubeFactor;
}
`;
export const CUBEMAP_TAKEN = `${CUBEMAP_LINE.slice(0, -1)} * gameCubeVisibility( geometryNormal, vViewPosition );`;

/** The uniforms the sky visibility reads: off (a reach of 0) until the cubemap is shown, with no box. */
export function gameCubemapUniforms(THREE: Three) {
  return {
    gameCubeReach: { value: 0 }, gameCubeFactor: { value: 1 },
    gameCubeBoxMin: { value: new THREE.Vector3(1, 1, 1) }, gameCubeBoxMax: { value: new THREE.Vector3(-1, -1, -1) },
  };
}

/**
 * The cubemap is what the court mirrors now: its sky visibility on, with the level's factor; `box` is the map's
 * reflection volume in the scene (its two corners), where nothing is changed. Null takes it off again.
 */
export function showCubemap(uniforms: ReturnType<typeof gameCubemapUniforms>, cubemap: GameCubemap | null, box: { min: readonly number[], max: readonly number[] } | null = null, reach = GAME_SKY_REACH): void {
  uniforms.gameCubeReach.value = cubemap ? reach : 0;
  uniforms.gameCubeFactor.value = cubemap ? cubemap.skyVisibilityFactor : 1;
  uniforms.gameCubeBoxMin.value.set(...(box ? [box.min[0], box.min[1], box.min[2]] : [1, 1, 1]) as Rgb);
  uniforms.gameCubeBoxMax.value.set(...(box ? [box.max[0], box.max[1], box.max[2]] : [-1, -1, -1]) as Rgb);
}

/**
 * Every lit standard material under `root` takes the sky visibility on what it mirrors of its surroundings (its own
 * shader joined first; after the sky light's and the reflection volume's own joins, whose lines it leaves as they
 * are). `uniforms` are shared by all.
 */
export function withGameCubemap(THREE: Three, root: Object3D, uniforms: ReturnType<typeof gameCubemapUniforms>, ready: WeakSet<Material>) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
      ready.add(material);
      joinShader(material, CUBEMAP_PATCH, shader => {
        // The chunk as another join left it in the shader, or three.js's own still to be included
        const include = `#include <${CUBEMAP_CHUNK}>`;
        const fragment = shader.fragmentShader.includes(CUBEMAP_LINE) ? shader.fragmentShader
          : shader.fragmentShader.replace(include, THREE.ShaderChunk[CUBEMAP_CHUNK]);
        if (!fragment.includes(CUBEMAP_LINE) || !fragment.includes('void main() {')) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = fragment.replace('void main() {', `${CUBEMAP_GLSL}void main() {`).replace(CUBEMAP_LINE, CUBEMAP_TAKEN);
      });
    }
  });
}

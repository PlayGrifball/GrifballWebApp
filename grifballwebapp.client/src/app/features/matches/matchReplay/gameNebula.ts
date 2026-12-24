/**
 * The nebula of Halo Infinite's sky dome: the dome's second material, one band of the Milky Way's kind across the sky,
 * added to the sky pass as the stars are (gameStars.ts). The court's file carries what it draws with
 * (scene.extras.environment.nebula, written by the render service's stars.py).
 *
 * Exact, read from the game's material and its pixel shader:
 *   base = colorIntensity * picture(uv) * tint                                   (the picture untiled, sRGB)
 *   light = the stars' light (gameStars.ts's starsLight, with the nebula's own constants)
 *   rgb = light * base + (picture(uv) * emissiveColor + base) * emissiveIntensity * nebulaIntensity
 *   added to the sky times alpha = nebulaIntensity * the picture's alpha (1 everywhere), times the view's exposure.
 * Measured on the dome's mesh: the band is a surface of revolution of 13 rings about a tilted axis, its center off the
 * level's origin; u is the angle about the axis, v runs evenly ring by ring (nebulaUv; against the mesh u within 0.0003
 * and v within 0.001).
 * INFERRED: the band's vertex alpha is 1 (not in the file; the picture goes to black toward the band's edges). Like the
 * stars it is part of the sky the game's fog pass covers (starsThroughFog takes its material too).
 * It drifts round the band: the material slides its picture by time (NEBULA_SLIDE).
 */
import { GameStars, slideAt, starsLight, STARS_VIEW, StarsView } from './gameStars';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Rgb = [number, number, number];

/** Where the band lies on the dome, in the game's axes (z up), lengths in units of its mean radius. */
export interface NebulaBand {
  /** The point the rings turn about. */
  center: Rgb;
  axis: Rgb;
  /** The directions u is measured between: u = uOffset + atan2(e . side, e . zero) / 2 pi, e the direction from the center. */
  zero: Rgb;
  side: Rgb;
  uOffset: number;
  /** Each ring's latitude about the axis (degrees, from the center) and radius, from v = 1 (the first) to v = 0 (the last). */
  rings: [number, number][];
}

/** The nebula, from the court's environment. */
export interface GameNebula extends Pick<GameStars, 'tint' | 'colorIntensity' | 'emissiveColor' | 'emissiveIntensity' | 'skyColorPosZ' | 'skyIntensity' | 'primarySunColor' | 'staticTint' | 'staticTintIntensity'> {
  nebulaIntensity: number;
  band: NebulaBand;
  /** The band's picture (sRGB), as a URL. */
  picture: string;
}

/** The steps the ray's meeting with the band is found in (the band's center is off the origin). */
export const NEBULA_STEPS = 4;

/**
 * How far the picture slides along u, in pictures a second. Exact: the time function of the material (mat -321442371) on
 * its transform's u, from 0 to -1 at 0.0001 a second. INFERRED: the wave is a sawtooth, as the stars' (STARS_SLIDE).
 */
export const NEBULA_SLIDE = -0.0001;

const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
const triple = (v: unknown): Rgb | null => (Array.isArray(v) && v.length === 3 && v.every(finite) ? [v[0], v[1], v[2]] : null);

/** The nebula in the court's environment; null when the file carries none (an older file, a phone's copy). */
export function readGameNebula(environment: unknown): GameNebula | null {
  const raw = (environment as { nebula?: Record<string, unknown> } | null)?.nebula;
  if (!raw || typeof raw !== 'object') return null;
  const band = raw['band'] as Record<string, unknown> | undefined;
  const rings = Array.isArray(band?.['rings']) && band['rings'].length >= 2 && band['rings'].every(r => Array.isArray(r) && r.length === 2 && r.every(finite))
    ? band['rings'] as [number, number][] : null;
  const read = {
    tint: triple(raw['tint']), colorIntensity: finite(raw['colorIntensity']) ? raw['colorIntensity'] : null,
    emissiveColor: triple(raw['emissiveColor']), emissiveIntensity: finite(raw['emissiveIntensity']) ? raw['emissiveIntensity'] : null,
    skyColorPosZ: triple(raw['skyColorPosZ']), skyIntensity: finite(raw['skyIntensity']) ? raw['skyIntensity'] : null,
    primarySunColor: triple(raw['primarySunColor']), staticTint: triple(raw['staticTint']),
    staticTintIntensity: finite(raw['staticTintIntensity']) ? raw['staticTintIntensity'] : null,
    nebulaIntensity: finite(raw['nebulaIntensity']) ? raw['nebulaIntensity'] : null,
    picture: typeof raw['picture'] === 'string' ? raw['picture'] : null,
  };
  const place = { center: triple(band?.['center']), axis: triple(band?.['axis']), zero: triple(band?.['zero']), side: triple(band?.['side']), uOffset: finite(band?.['uOffset']) ? band['uOffset'] : null, rings };
  if (Object.values(read).some(value => value === null) || Object.values(place).some(value => value === null)) return null;
  return { ...read, band: place } as GameNebula;
}

const dot = (a: readonly number[], b: readonly number[]) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

/** Where a latitude about the band's axis (degrees) lies between its rings (0 at the first, clamped) and the radius there. */
function ring(band: NebulaBand, latitude: number): [number, number] {
  const rings = band.rings;
  if (latitude <= rings[0][0]) return [0, rings[0][1]];
  for (let i = 0; i < rings.length - 1; i++) {
    const [low, r0] = rings[i], [high, r1] = rings[i + 1];
    if (latitude <= high) {
      const t = (latitude - low) / (high - low);
      return [i + t, r0 + (r1 - r0) * t];
    }
  }
  return [rings.length - 1, rings[rings.length - 1][1]];
}

/**
 * Where the band puts a direction seen from the level's origin (the game's axes, any length but 0) in the nebula's
 * picture: [u, v], v down the rows; null where the band does not reach. The shader does the same: the ring radius at
 * the latitude so far, the ray's crossing of the sphere of that radius about the center, its latitude from there.
 */
export function nebulaUv(band: NebulaBand, direction: readonly number[]): [number, number] | null {
  const length = Math.hypot(direction[0], direction[1], direction[2]);
  const d = [direction[0] / length, direction[1] / length, direction[2] / length];
  const along = dot(d, band.center), off = dot(band.center, band.center);
  const latitudeOf = (e: readonly number[]) => Math.asin(Math.max(-1, Math.min(1, dot(e, band.axis)))) * 180 / Math.PI;
  let e = d;
  for (let step = 0; step < NEBULA_STEPS; step++) {
    const radius = ring(band, latitudeOf(e))[1];
    const t = along + Math.sqrt(along * along - off + radius * radius);
    const p = [t * d[0] - band.center[0], t * d[1] - band.center[1], t * d[2] - band.center[2]];
    const norm = Math.hypot(p[0], p[1], p[2]);
    e = [p[0] / norm, p[1] / norm, p[2] / norm];
  }
  const latitude = latitudeOf(e), rings = band.rings;
  if (latitude < rings[0][0] || latitude > rings[rings.length - 1][0]) return null;
  const u = band.uOffset + Math.atan2(dot(e, band.side), dot(e, band.zero)) / (2 * Math.PI);
  return [u - Math.floor(u), 1 - ring(band, latitude)[0] / (rings.length - 1)];
}

/**
 * What the picture is multiplied by, per channel: light x base + (emissive + base) x emissive intensity x nebula
 * intensity, times the alpha (the nebula intensity again), for a picture value of 1.
 */
export function nebulaStrength(nebula: GameNebula, view: StarsView = STARS_VIEW): Rgb {
  const light = starsLight(nebula as unknown as GameStars, view);
  return [0, 1, 2].map(i => {
    const base = nebula.colorIntensity * nebula.tint[i];
    return (light[i] * base + (nebula.emissiveColor[i] + base) * nebula.emissiveIntensity * nebula.nebulaIntensity) * nebula.nebulaIntensity;
  }) as Rgb;
}

const VERTEX = /* glsl */ `
varying vec3 vDirection;
uniform mat4 inverseProjection, cameraWorld;
void main() {
  vec4 v = inverseProjection * vec4(position.xy, 1.0, 1.0);
  vDirection = (cameraWorld * vec4(v.xyz / v.w, 0.0)).xyz;
  gl_Position = vec4(position.xy, 1.0, 1.0);
}`;

const f = (v: number) => (Number.isInteger(v) ? v.toFixed(1) : String(v));
const v3 = (c: readonly number[]) => `vec3(${c.map(f).join(', ')})`;

/** The band's shader: its rings written out, the ray's meeting with the band found as nebulaUv finds it. */
export function nebulaFragment(band: NebulaBand): string {
  const rings = band.rings, last = rings.length - 1;
  const steps = rings.slice(0, -1).map(([low, r0], i) => {
    const [high, r1] = rings[i + 1];
    return `  if (latitude > ${f(low)}) { float t = min((latitude - ${f(low)}) / ${f(high - low)}, 1.0); found = vec2(${f(i)} + t, ${f(r0)} + ${f(r1 - r0)} * t); }`;
  }).join('\n');
  return /* glsl */ `
varying vec3 vDirection;
uniform sampler2D picture;
uniform vec3 strength;
uniform float exposure, slide;
const vec3 CENTER = ${v3(band.center)}, AXIS = ${v3(band.axis)}, ZERO = ${v3(band.zero)}, SIDE = ${v3(band.side)};
// Where a latitude about the axis (degrees) lies between the rings, and the radius there
vec2 ring(float latitude) {
  vec2 found = vec2(0.0, ${f(rings[0][1])});
${steps}
  return found;
}
void main() {
  vec3 g = normalize(vDirection);
  // The game's axes (z up), as the court's file is turned
  vec3 d = vec3(-g.z, -g.x, g.y), e = d;
  float along = dot(d, CENTER);
  for (int i = 0; i < ${NEBULA_STEPS}; i++) {
    float radius = ring(degrees(asin(clamp(dot(e, AXIS), -1.0, 1.0)))).y;
    e = normalize((along + sqrt(along * along - dot(CENTER, CENTER) + radius * radius)) * d - CENTER);
  }
  float latitude = degrees(asin(clamp(dot(e, AXIS), -1.0, 1.0)));
  vec2 uv = vec2(${f(band.uOffset)} + atan(dot(e, SIDE), dot(e, ZERO)) / 6.283185307179586 + slide, 1.0 - ring(latitude).x / ${f(last)});
  float inside = step(${f(rings[0][0])}, latitude) * step(latitude, ${f(rings[last][0])});
  // The angle jumps once round the band: the picture's own smaller copies are not used, so the jump shows no seam
  vec3 rgb = texture2D(picture, uv).rgb * strength * exposure * inside;
  gl_FragColor = vec4(rgb, 1.0);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;
}

/**
 * The nebula as a mesh drawn over the sky and the stars and behind everything else: added to what is there, as the
 * game adds it. `load` gives the picture's texture; `exposure` is the view's; `view` the game's per-view sky tint and
 * sun intensity (gameStars.ts's starsView). Under the game's fog, starsThroughFog its material. It drifts by `clock` (seconds).
 * Release with dispose.
 */
export function gameNebulaMesh(THREE: Three, nebula: GameNebula, load: (url: string) => Texture, exposure = 1, view: StarsView = STARS_VIEW,
  clock: () => number = () => performance.now() / 1000) {
  const picture = load(nebula.picture);
  picture.wrapS = THREE.RepeatWrapping;
  picture.wrapT = THREE.ClampToEdgeWrapping;
  // The picture's rows as the game samples them, and no smaller copies (the angle's jump would smear across them)
  picture.flipY = false;
  picture.generateMipmaps = false;
  picture.minFilter = picture.magFilter = THREE.LinearFilter;
  picture.colorSpace = THREE.SRGBColorSpace;
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: nebulaFragment(nebula.band), depthTest: false, depthWrite: false,
    // Not \`transparent\`: three.js draws those after every solid piece, and the band would lie over the court
    blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor,
    uniforms: {
      picture: { value: picture }, inverseProjection: { value: new THREE.Matrix4() }, cameraWorld: { value: new THREE.Matrix4() },
      strength: { value: new THREE.Vector3(...nebulaStrength(nebula, view)) }, exposure: { value: exposure }, slide: { value: 0 },
    },
  });
  const mesh = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  mesh.name = 'game-nebula';
  mesh.frustumCulled = false;
  // After the sky (-1000) and the stars (-999), before the court
  mesh.renderOrder = -998;
  mesh.onBeforeRender = (_renderer, _scene, camera) => {
    material.uniforms['inverseProjection'].value.copy(camera.projectionMatrixInverse);
    material.uniforms['cameraWorld'].value.copy(camera.matrixWorld);
    material.uniforms['slide'].value = slideAt(NEBULA_SLIDE, clock());
  };
  return {
    mesh,
    uniforms: material.uniforms,
    dispose: () => {
      picture.dispose();
      material.dispose();
      mesh.geometry.dispose();
    },
  };
}

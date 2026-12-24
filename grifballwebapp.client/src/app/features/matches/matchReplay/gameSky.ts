/**
 * Halo Infinite's own sky, as its Dynamic World State draws it: a port of the game's sky_atmospheric_scattering_rendering
 * pixel shader (a Bruneton & Neyret atmosphere) over the two lookup tables its sky_atmospheric_scattering_precompute
 * compute shaders build at load time (the transmittance, and the in-scattering: the first order only, which is all the
 * game keeps), built here the same way on the GPU from the level's own atmosphere density, ozone and wavelength
 * variance. The court's file carries what it draws with (scene.extras.environment): the level's dws (its sun, sky and
 * atmosphere, read from its dwsg tag) and the map's mapLighting (its Light & Atmosphere settings).
 *
 * Exact, read from the game's shaders and executable: the formulas below and their constants (the tables' sizes and
 * coordinates, the phases, the sun's disc and glare, the observer's radius, the precompute's passes and physical
 * constants), and the sun's direction and light as its native code makes them of the level's and the map's settings
 * (sunDirection, sunLight). A value that is not the game's own is marked INFERRED or FITTED where it is set.
 */
import { BEHIND, FARTHEST, flatCamera } from './gameDepth';
import { SKY_EXPOSURE_OFFSET_EV } from './gameDisplay';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Vector3 = InstanceType<Three['Vector3']>;

/** What building the tables needs of the renderer: WebGL's own. */
export interface SkyRenderer {
  setRenderTarget(target: unknown, activeCubeFace?: number, activeMipmapLevel?: number): void;
  getRenderTarget(): unknown;
  autoClear: boolean;
  render(scene: InstanceType<Three['Object3D']>, camera: InstanceType<Three['Camera']>): void;
}

/** The tables' sizes: the game's (its sky shader's coordinate constants are made for these). */
export const TRANSMITTANCE_SIZE = [256, 64] as const;
export const SCATTERING = { r: 32, mu: 128, muS: 32, nu: 8 } as const;

/**
 * Exact, from the game's precompute (function 0x140a7b1bc), in its units (km, so the shaders' offsets of 0.01 and 0.001
 * are the 10 m and 1 m they are meant as: in meters they would be lost in a float's precision at the planet's radius):
 * ground, top and limit radii, the Mie scale height, the Mie scattering and extinction coefficients (per km).
 * The tables hold beta times a distance, unitless, so the sky shader
 * (which works in meters) reads them as they are.
 */
export const ATMOSPHERE = { rg: 6360, rt: 6420, rl: 6421, hm: 1.2, betaMSca: 0.004, betaMEx: 0.00444 } as const;
/** Exact: the Rayleigh scale height is the level's atmosphere density plus 8 km (the ozone's follows it, see TRANSMITTANCE). */
export const HR_BASE = 8;
/** Exact (per km): Rayleigh's beta, and the ozone's before the level's contribution scales it. */
export const BETA_R_PER_KM = [0.0058, 0.0135, 0.0331] as const;
export const BETA_O_PER_KM = [0.0020556, 0.0049788, 0.0002136] as const;
/** The Mie strength of a level whose file has no Mie scale (fo11_blank's own: its dwsg's Sky Rendering Mie Scale). */
export const MIE_STRENGTH = 150;
/**
 * Exact (the map's Light & Atmosphere settings as the game's code applies them: field id -> the settings object's offset
 * in its serializer 0x143311e34, the offset's override bit in the notifiers at 0x140ac9c6c.., the dws parameter each
 * copies its value into at 0x1423908a4..): the map's sky settings. Each replaces the level's dws value when its bit of
 * the first flag set (field 11) is set, a plain copy:
 *
 *   field 23, bit 25 -> Sky Rendering \ Rayleigh Scale                       (the sky shader's rayleigh_strength)
 *   field 24, bit 26 -> Sky Rendering \ Mie Scale                            (mie_strength)
 *   field 27, bit 28 -> Sky Rendering \ Rayleigh Multiplied Tint Strength
 *   field 30, bit 30 -> Sky Rendering \ Mie Multiplied Tint Strength
 *
 * A court's file names them so under mapLighting.skyRendering; an older file has them only among its raw fields (and
 * names fields 16 and 17 skyRendering.rayleighIntensity and mieIntensity, which are the volumetric fog's near and far
 * range: gameFog.ts), so each is read by its name, else by its field. Not read here: the two tints' colors, which a
 * map sets by a palette index (fields 25 / 26 with bit 27, 28 / 29 with bit 29); a map that sets them keeps the level's.
 */
export const MAP_SKY_FIELDS = {
  rayleighScale: { field: 23, bit: 25 }, mieScale: { field: 24, bit: 26 },
  rayleighTintStrength: { field: 27, bit: 28 }, mieTintStrength: { field: 30, bit: 30 },
} as const;
/**
 * Exact (the sky pixel shader and 0x140a7ca74): the sky is multiplied by pvExposure and by scaled_exposure, 2 to the
 * sky exposure offset of the level's dws (0 stops: 1). pvExposure, 2 to the camera's exposure, multiplies the whole
 * frame in the game's display pass (gameDisplay.ts's GAME_EXPOSURE_EV), the sky with it; gameSkyMesh's cameraExposure
 * is for a sky drawn apart from it.
 */
export const SKY_EXPOSURE = 2 ** SKY_EXPOSURE_OFFSET_EV;

/**
 * Exact (the game's sun, 0x1408e56c0 -> 0x1405db374, emulated): toward the sun, in the game's axes (z up), from the
 * dws sun's time of day, latitude modifier, azimuth (degrees) and season modifier. The time is wrapped to -180..180;
 * v = (-sin L cos T, cos L cos T, sin T) is turned about +y by the azimuth, the season added to its y, and normalized
 * (y up); the game's light direction is (v.z, v.x, -v.y), so toward the sun is its opposite.
 */
export function sunDirection(timeOfDay: number, latitude: number, azimuth: number, season: number): [number, number, number] {
  const radians = Math.PI / 180;
  const t = ((((timeOfDay + 180) % 360) + 360) % 360 - 180) * radians, l = latitude * radians, a = azimuth * radians;
  const v = [-Math.sin(l) * Math.cos(t), Math.cos(l) * Math.cos(t), Math.sin(t)];
  const x = v[0] * Math.cos(a) + v[2] * Math.sin(a), y = v[1] + season, z = v[2] * Math.cos(a) - v[0] * Math.sin(a);
  const length = Math.hypot(x, y, z);
  // + 0: a -0 is the 0 it is
  return [-z / length + 0, -x / length + 0, y / length + 0];
}

/**
 * Whether the map overrides a Light & Atmosphere setting: the bit is in one of its two flag sets (fields 11 and 12 of
 * its lighting, as the map file has them; the game applies a setting only when its bit is set). Exact: the game
 * writes each set as the indices of the bits set in a flags word of the settings (m_overrideFlags, 32 bits, field 11:
 * 0x14334d1e0; m_overrideFlags2, 16 bits, field 12: 0x142063bc4), the words its setters test. A file without the sets
 * (an older one) is taken to override what it carries.
 */
export function mapOverrides(mapLighting: unknown, set: 11 | 12, bit: number): boolean {
  const fields = record(mapLighting)['fields'];
  if (fields === null || typeof fields !== 'object') return true;
  const bits = record(fields)[String(set)];
  return Array.isArray(bits) && bits.includes(bit);
}

/**
 * Exact (the game's forg tag, its "forge colors" list, which a map's sun color index reads: its palette type 1): the
 * colors maps here use, by index. 103 is forge_color_eggshell.
 */
export const FORGE_COLORS: Readonly<Record<number, readonly [number, number, number]>> = { 103: [0.875138, 0.827726, 0.68002] };

/**
 * A Light & Atmosphere setting of the map's, when the map overrides it (its bit of flag set `set`), else null: the
 * value the file names (`named`), else its raw field by id (a file from before the name). A file without the raw
 * fields and their flag sets has none: the level's values stand.
 */
export function mapField(mapLighting: unknown, set: 11 | 12, bit: number, field: number, named?: unknown): number | null {
  const fields = record(mapLighting)['fields'];
  if (fields === null || typeof fields !== 'object' || !mapOverrides(mapLighting, set, bit)) return null;
  const value = typeof named === 'number' && Number.isFinite(named) ? named : record(fields)[String(field)];
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

/** The game sky's settings, from the court's environment; null when the file carries no dws. */
export interface GameSkySettings {
  /** Toward the sun, in the game's axes (x forward, y left, z up). */
  sun: [number, number, number];
  sunDiskSize: number;
  aerosolDensity: number;
  /** The level's atmosphere density (the Rayleigh scale height is this plus 8 km), ozone contribution and wavelength variance. */
  atmosphereDensity: number;
  ozoneContribution: number;
  wavelengthVariance: [number, number, number];
  cameraHeight: number;
  sunColor: [number, number, number];
  /**
   * The sun's light in the game's units (pvSunIntensity: its color x intensity x 2^EV scalar, exact, 0x1408e56c0). The
   * game shades with no 1 / pi, so a three.js light of this color has an intensity of pi.
   */
  sunLight: [number, number, number];
  rayleighStrength: number;
  mieStrength: number;
  rayleigh: { mul: [number, number, number], mulStrength: number, add: [number, number, number], addStrength: number };
  mie: { mul: [number, number, number], mulStrength: number, add: [number, number, number], addStrength: number };
  /** The level's own four strengths, before the map's (LEVEL_SKY_UNIFORMS, in their order): the sky of asLevelSky. */
  level: [number, number, number, number];
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const num = (v: unknown, otherwise: number): number => (typeof v === 'number' && Number.isFinite(v) ? v : otherwise);
const rgb = (v: unknown, otherwise: [number, number, number]): [number, number, number] =>
  (Array.isArray(v) && v.length >= 3 && v.slice(0, 3).every(c => typeof c === 'number' && Number.isFinite(c)) ? [v[0], v[1], v[2]] : otherwise);

/** The game sky's settings from a court's environment (scene.extras.environment), or null without its dws. */
export function readGameSky(raw: unknown): GameSkySettings | null {
  const environment = record(raw);
  if (!environment['dws'] || typeof environment['dws'] !== 'object') return null;
  const atmosphere = record(record(environment['dws'])['atmosphere']);
  const lighting = record(environment['mapLighting']);
  const direction = record(lighting['sunDirection']);
  const sun = record(record(environment['dws'])['sun']);
  // The map's Sun Direction is the dws sun's azimuth (its yaw) and latitude modifier (its pitch), where the map
  // overrides them (bits 8 and 9 of its second flag set, or bit 2 of its first): exact, 0x142cacfac and 0x142cacf70.
  // Each replaces the level's value (a plain copy: the pitch is not added to the level's latitude), and a map sets
  // no time of day or season, which stay the level's. MEASURED on Sigma Stadium in a screenshot of the game: the
  // shadows of its corner posts and the sun's glint on the water put the sun within a degree of this one (the spec)
  const all = mapOverrides(lighting, 11, 2);
  const azimuth = num(all || mapOverrides(lighting, 12, 8) ? direction['yaw'] : null, num(sun['azimuth'], 0));
  const latitude = num(all || mapOverrides(lighting, 12, 9) ? direction['pitch'] : null, num(sun['latitudeModifier'], 0));
  // Its Sun Intensity and Sun Color (bits 0 and 1 of its first flag set) are the dws sun's too
  const intensity = mapOverrides(lighting, 11, 0) ? num(lighting['sunIntensity'], num(sun['intensity'], 5)) : num(sun['intensity'], 5);
  const palette = mapOverrides(lighting, 11, 1) ? FORGE_COLORS[num(lighting['sunColorIndex'], -1)] : undefined;
  const color = palette ? [...palette] : rgb(sun['color'], [1, 1, 1]);
  const scale = intensity * 2 ** num(sun['intensityEvScalar'], 0);
  const level: GameSkySettings['level'] = [num(atmosphere['rayleighScale'], 22), num(atmosphere['mieScale'], MIE_STRENGTH),
    num(atmosphere['rayleighMultipliedTintStrength'], 1), num(atmosphere['mieMultipliedTintStrength'], 0)];
  const mapSky = (name: keyof typeof MAP_SKY_FIELDS) => mapField(lighting, 11, MAP_SKY_FIELDS[name].bit, MAP_SKY_FIELDS[name].field, record(lighting['skyRendering'])[name]);
  return {
    sun: sunDirection(num(sun['timeOfDayAngle'], 0), latitude, azimuth, num(sun['seasonModifier'], 0)),
    sunLight: [color[0] * scale, color[1] * scale, color[2] * scale],
    sunDiskSize: num(atmosphere['sunDiskSize'], 1.5),
    aerosolDensity: num(atmosphere['aerosolDensity'], 10000),
    atmosphereDensity: num(atmosphere['atmosphereDensity'], 5),
    ozoneContribution: num(atmosphere['ozoneContribution'], 0.6),
    wavelengthVariance: rgb(atmosphere['wavelengthVariance'], [0, 0, 0]),
    cameraHeight: num(atmosphere['cameraHeight'], 0),
    sunColor: rgb(atmosphere['sunLightColor'], [1, 1, 1]),
    // The map's Rayleigh and Mie scales and tint strengths where it overrides them, else the level's
    level,
    rayleighStrength: num(mapSky('rayleighScale'), level[0]),
    mieStrength: num(mapSky('mieScale'), level[1]),
    rayleigh: {
      mul: rgb(atmosphere['rayleighMultipliedTint'], [1, 1, 1]),
      mulStrength: num(mapSky('rayleighTintStrength'), level[2]),
      add: rgb(atmosphere['rayleighAdditiveTint'], [1, 1, 1]), addStrength: num(atmosphere['rayleighAdditiveTintStrength'], 0),
    },
    mie: {
      mul: rgb(atmosphere['mieMultipliedTint'], [1, 1, 1]),
      mulStrength: num(mapSky('mieTintStrength'), level[3]),
      add: rgb(atmosphere['mieAdditiveTint'], [1, 1, 1]), addStrength: num(atmosphere['mieAdditiveTintStrength'], 0),
    },
  };
}

/** The sky material's uniforms a map's sky settings replace: the Rayleigh and Mie scales and their multiplied tints' strengths. */
export const LEVEL_SKY_UNIFORMS = ['rayleighStrength', 'mieStrength', 'rayleighMulStrength', 'mieMulStrength'] as const;

/**
 * INFERRED: `draw` with the sky at the level's own strengths, for the picture the court's shiny pieces reflect. The
 * game reflects its surroundings from the level's reflection probes, which no file read here carries and which are
 * made of the level, not of a map's Light & Atmosphere settings: so the reflected sky is the level's (its sun where
 * the map puts it). The game's own pictures agree in kind: its metal towers stay dark under a sky the map makes
 * several times brighter than the level's (Sigma Stadium: Rayleigh 100 x 4 against the level's 22 x 1).
 */
export function asLevelSky<T>(uniforms: Record<string, { value: unknown }>, settings: GameSkySettings, draw: () => T): T {
  const own = LEVEL_SKY_UNIFORMS.map(name => uniforms[name].value);
  LEVEL_SKY_UNIFORMS.forEach((name, i) => { uniforms[name].value = settings.level[i]; });
  try {
    return draw();
  } finally {
    LEVEL_SKY_UNIFORMS.forEach((name, i) => { uniforms[name].value = own[i]; });
  }
}

/**
 * A direction of the game's (z up) in the scene's axes (y up), as a court's file is turned: its root is turned a
 * quarter about the vertical, so the game's x is the scene's -z and the game's y the scene's -x. The shaders here
 * (GAME_AXES) go the other way.
 */
export const inScene = (game: readonly number[]): [number, number, number] => [-game[1], game[2], -game[0]];
/** The way to the sun in the scene's axes (see inScene), of unit length. */
export const sunInScene = (THREE: Three, sun: readonly number[]): Vector3 => new THREE.Vector3(...inScene(sun)).normalize();
/** GLSL: a scene vector (y up) in the game's axes (z up), as a court's file is turned (see inScene). */
export const GAME_AXES = /* glsl */ `vec3 gameAxes(vec3 scene) { return vec3(-scene.z, -scene.x, scene.y); }`;

const COMMON = /* glsl */ `
precision highp float;
precision highp sampler3D;
const float RG = ${ATMOSPHERE.rg.toFixed(1)}, RT = ${ATMOSPHERE.rt.toFixed(1)}, RL = ${ATMOSPHERE.rl.toFixed(1)};  // km
// The distance along a ray to the top (RL) or the ground, whichever comes first
float limit(float r, float mu) {
  float dout = sqrt(RL * RL + r * r * (mu * mu - 1.0)) - r * mu;
  float delta2 = RG * RG + r * r * (mu * mu - 1.0);
  float dgr = -r * mu - sqrt(max(delta2, 0.0));
  return (delta2 >= 0.0 && dgr >= 0.0) ? min(dout, dgr) : dout;
}
`;

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }
`;

const f1 = (v: number) => v.toFixed(1);
const SIZE = { r: f1(SCATTERING.r), mu: f1(SCATTERING.mu), muS: f1(SCATTERING.muS), nu: f1(SCATTERING.nu) };

/** What every precompute shader shares: the level's scale height and betas (uniforms), and the fixed ones. */
const PRECOMPUTE = /* glsl */ `${COMMON}
const float HM = ${ATMOSPHERE.hm.toFixed(1)};  // km
const vec3 BETA_M_SCA = vec3(${ATMOSPHERE.betaMSca}), BETA_M_EX = vec3(${ATMOSPHERE.betaMEx});  // per km
uniform float hr;
uniform vec3 betaR, betaO;
// The (r, mu, mu_s, nu) of a texel of the in-scattering tables (one r layer a pass)
void decode(float layer, out float r, out float mu, out float muS, out float nu, out float nuT) {
  float x = floor(gl_FragCoord.x), y = floor(gl_FragCoord.y);
  float dr = layer / ${(SCATTERING.r - 1).toFixed(1)};
  r = sqrt(dr * dr * (RT * RT - RG * RG) + RG * RG) + (layer == 0.0 ? 0.00999999978 : (layer == ${(SCATTERING.r - 1).toFixed(1)} ? -0.00100000005 : 0.0));
  float rho = sqrt(r * r - RG * RG), H = sqrt(RT * RT - RG * RG), halfMu = ${(SCATTERING.mu * 0.5).toFixed(1)};
  if (y < halfMu) {
    float d = min(max(r - RG, (1.0 - y / (halfMu - 1.0)) * rho), rho * 0.999000013);
    mu = min((-r * r - d * d + RG * RG) / (2.0 * r * d), -sqrt(1.0 - (RG / r) * (RG / r)) - 0.00100000005);
  } else {
    float dmax = H + rho;
    float d = min(max(RT - r, (y - halfMu) / (halfMu - 1.0) * dmax), dmax * 0.999000013);
    mu = (-r * r - d * d + RT * RT) / (2.0 * r * d);
  }
  float nuIndex = floor(x / ${SIZE.muS}), muSIndex = x - ${SIZE.muS} * nuIndex;
  muS = tan((muSIndex / ${(SCATTERING.muS - 1).toFixed(1)}) * 2.20000005 - 0.81400001) * 0.186929032;
  nuT = nuIndex / ${(SCATTERING.nu - 1).toFixed(1)};
  nu = nuT * 2.0 - 1.0;
}
`;

/**
 * The transmittance lookups (the BilinearClamp sampler of the game's passes), and what they make of a stretch of a ray.
 * The table is read as full floats and filtered by hand (float filtering is an extension in WebGL): a half float's
 * smallest values are 0, and the ratios of two transmittances along a grazing ray (0 / 0) would be NaN.
 */
const LOOKUPS = /* glsl */ `${PRECOMPUTE}
uniform sampler2D transmittance;
vec3 bilinearClamp(vec2 uv) {
  vec2 size = vec2(textureSize(transmittance, 0)), p = uv * size - 0.5, base = floor(p), fr = p - base;
  ivec2 a = ivec2(clamp(base, vec2(0.0), size - 1.0)), b = ivec2(clamp(base + 1.0, vec2(0.0), size - 1.0));
  return (texelFetch(transmittance, a, 0).rgb * (1.0 - fr.x) + texelFetch(transmittance, ivec2(b.x, a.y), 0).rgb * fr.x) * (1.0 - fr.y)
    + (texelFetch(transmittance, ivec2(a.x, b.y), 0).rgb * (1.0 - fr.x) + texelFetch(transmittance, b, 0).rgb * fr.x) * fr.y;
}
vec3 T(float r, float mu, bool negative) {
  float u = atan(((negative ? 0.150000006 - mu : mu + 0.150000006)) * 12.262105) * 0.666666687;
  float v = sqrt((r - RG) / (RT - RG));
  return bilinearClamp(vec2(u, v));
}
// The transmittance from r (direction mu) to r1 (direction mu1) further along the same ray, at most 1
vec3 transmittanceAlong(float r, float mu, float r1, float mu1) {
  vec3 t = mu > 0.0 ? T(r, mu, false) / T(r1, mu1, false) : T(r1, mu1, true) / T(r, mu, true);
  return min(t, vec3(1.0));
}
`;

/**
 * The transmittance table (cs -1967476280): the optical depths of Rayleigh (betaR, scale height HR), Mie (betaMEx, HM)
 * and ozone (betaO, and the same HR: the listing's third integral reads HR too, so the ozone follows Rayleigh's profile).
 */
const TRANSMITTANCE = /* glsl */ `${PRECOMPUTE}
uniform vec2 size;
float opticalDepth(float H, float r, float mu) {
  float d = limit(r, mu), dx = d / 500.0, prev = exp(-(r - RG) / H), s = 0.0;
  for (int i = 1; i <= 500; i++) {
    float xi = float(i) * dx;
    float ri = sqrt(xi * xi + 2.0 * r * mu * xi + r * r);
    float yi = exp(-(ri - RG) / H);
    s += (yi + prev) * (d * 0.00100000005);
    prev = yi;
  }
  return mu < -sqrt(1.0 - (RG / r) * (RG / r)) ? 1e9 : s;
}
void main() {
  vec2 cell = floor(gl_FragCoord.xy) / size;
  float r = RG + cell.y * cell.y * (RT - RG);
  float mu = tan(cell.x * 1.5) * 0.0815520659 - 0.150000006;
  float rayleigh = opticalDepth(hr, r, mu), mie = opticalDepth(HM, r, mu), ozone = opticalDepth(hr, r, mu);
  vec3 depth = betaR * rayleigh + BETA_M_EX * mie + betaO * ozone;
  gl_FragColor = vec4(exp(-depth), 1.0);
}`;

/** The transmittance table as the sky reads it: the precompute's full floats into half floats the GPU filters. */
const COPY_TRANSMITTANCE = /* glsl */ `precision highp float;
uniform sampler2D source;
void main() { gl_FragColor = texelFetch(source, ivec2(gl_FragCoord.xy), 0); }`;

/**
 * One r layer of the first order of in-scattering (cs 851302694): Rayleigh into deltaSR, Mie into deltaSM, the pass's
 * output picked by mieOutput (the game writes both at once).
 */
const INSCATTER1 = /* glsl */ `${LOOKUPS}
uniform float layer;
uniform int mieOutput;
void main() {
  float r, mu, muS, nu, nuT;
  decode(layer, r, mu, muS, nu, nuT);
  float d = limit(r, mu), dx = d / 50.0, halfDx = d * 0.00999999978;
  vec3 rayPrev = vec3(0.0), miePrev = vec3(0.0), ray = vec3(0.0), mie = vec3(0.0);
  for (int i = 0; i <= 50; i++) {
    float t = float(i) * dx;
    float riRaw = sqrt(r * r + t * t + 2.0 * r * mu * t);
    float muSi = (nu * t + muS * r) / riRaw;
    float ri = max(RG, riRaw);
    vec3 rayI = vec3(0.0), mieI = vec3(0.0);
    if (muSi >= -sqrt(1.0 - (RG / ri) * (RG / ri))) {
      vec3 ti = transmittanceAlong(r, mu, riRaw, (r * mu + t) / riRaw) * T(ri, muSi, false);
      rayI = exp(-(ri - RG) / hr) * ti;
      mieI = exp(-(ri - RG) / HM) * ti;
    }
    if (i > 0) { ray += (rayPrev + rayI) * halfDx; mie += (miePrev + mieI) * halfDx; }
    rayPrev = rayI; miePrev = mieI;
  }
  gl_FragColor = mieOutput == 1 ? vec4(BETA_M_SCA * mie, 0.0) : vec4(betaR * ray, 0.0);
}`;

/** The first order into the in-scattering table (cs -1720732008): deltaSR's rgb, and deltaSM's red for the Mie. */
const COPY_INSCATTER1 = /* glsl */ `${PRECOMPUTE}
uniform sampler3D deltaSR, deltaSM;
uniform float layer;
void main() {
  ivec3 at = ivec3(int(floor(gl_FragCoord.x)), int(floor(gl_FragCoord.y)), int(layer));
  gl_FragColor = vec4(texelFetch(deltaSR, at, 0).rgb, texelFetch(deltaSM, at, 0).r);
}`;

/** The sky (the game's sky_atmospheric_scattering_rendering pixel shader, shbc 30578652), behind everything. */
const SKY_VERTEX = /* glsl */ `${FARTHEST}varying vec3 vDirection;
uniform mat4 inverseProjection, cameraWorld;
void main() {
  vec4 v = inverseProjection * vec4(position.xy, 1.0, 1.0);
  vDirection = (cameraWorld * vec4(v.xyz / v.w, 0.0)).xyz;
  gl_Position = vec4(position.xy, FARTHEST, 1.0);
}`;

const SKY = /* glsl */ `${COMMON}
varying vec3 vDirection;
uniform sampler2D transmittance;
uniform sampler3D scattering;
uniform vec3 sun, sunColor, rayleighMul, rayleighAdd, mieMul, mieAdd;
uniform float cameraZ, sunDiskSize, aerosol, cameraHeight, rayleighStrength, mieStrength;
uniform float rayleighMulStrength, rayleighAddStrength, mieMulStrength, mieAddStrength, exposure;
${GAME_AXES}
void main() {
  vec3 d = gameAxes(normalize(vDirection));
  vec3 s = normalize(sun);
  float nu = dot(d, s);
  // The sun's disc, and the aerosols' glare around it
  float glare = aerosol * 9.5492787e-08 / pow(1.9604001 - nu * 1.96000004, 1.5);
  vec3 sunDisc = clamp(((nu < cos(sunDiskSize * 0.00872664619) ? 0.0 : 20.0) + glare) * sunColor, 0.0, 100.0);
  // The observer's radius: looking down raises it
  float r0 = 6360010.0 + cameraZ * 0.0304800011 + cameraHeight + (clamp(-d.z, -0.00999999978, 0.349999994) + 0.00999999978) * 55555.5547;
  float r = r0, rmu = r0 * d.z;
  vec3 at = vec3(0.0, 0.0, r0);
  float t = max(-rmu - sqrt(41216402000000.0 - r * r + rmu * rmu), 0.0);
  if (t > 0.0) { at = d * t + vec3(0.0, 0.0, r0); r = 6420000.0; rmu = t + rmu; }
  float muS = dot(at, s) / r, mu = rmu / r;
  float rho = sqrt(r * r - 40449599340544.0);
  float disc = rmu * rmu - r * r + 40449599340544.0;
  bool ground = rmu < 0.0 && disc > 0.0;
  float sg = ground ? 1.0 : -1.0;
  float c1 = ground ? 0.0 : 766802657280.0, c2 = ground ? 0.0 : 875672.6875, c3 = ground ? 0.49609375 : 0.50390625;
  float uR = rho * 1.1062923e-06 + 0.015625;
  float uMu = c3 + (sg * rmu + sqrt(c1 + disc)) / (c2 + rho) * 0.4921875;
  float uMuS = atan(max(muS, -0.197500005) * 5.34962368) * 0.440340906 + 0.374062508;
  float f = (nu + 1.0) * 3.5, k = floor(f), fr = f - k;
  vec4 sc = texture(scattering, vec3((uMuS + k) * 0.125, uMu, uR)) * (1.0 - fr) + texture(scattering, vec3((uMuS + k + 1.0) * 0.125, uMu, uR)) * fr;
  float vT = min(max(sqrt((r - 6360000.0) * 1.66666669e-05), 0.0250000004), 1.0);
  float uT = atan((mu + 0.150000006) * 12.262105) * 0.666666687;
  vec3 through = vec3(1.0), light = vec3(0.0);
  if (!(r > 6420000.0)) {
    through = texture2D(transmittance, vec2(uT, vT)).rgb;
    float p1 = nu * nu + 1.0;
    vec3 R = rayleighMul * (p1 * 0.0596831031) * rayleighMulStrength * (rayleighAddStrength * rayleighAdd + sc.rgb);
    float phaseM = p1 * 0.0162772071 * pow(max(0.0, 1.6400001 - nu * 1.60000002), -1.5);
    vec3 m = sc.rgb * sc.a / max(sc.r, 9.99999975e-05);
    vec3 M = mieMul * phaseM * mieMulStrength * (mieAddStrength * mieAdd + vec3(m.r, m.g * 0.429629624, m.b * 0.175226569) * mieStrength);
    light = M + R;
  }
  vec3 S = rayleighStrength * light;
  gl_FragColor = vec4(((through * sunDisc) * S + S) * exposure, 1.0);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;

/** What the tables need of the level's atmosphere (the game sky's settings carry it). */
export type SkyAtmosphere = Pick<GameSkySettings, 'atmosphereDensity' | 'ozoneContribution' | 'wavelengthVariance'>;

/**
 * The level's scale height (km) and betas (per km) for the precompute. Exact: HR = atmosphere_density + 8 km, betaO is the
 * ozone beta times the level's ozone contribution, betaR the Rayleigh beta plus the level's wavelength variance.
 * INFERRED: the variance's unit. The exe adds it to betaR, so it is read per km like betaR; the sky pixel shader does not use
 * it (it only reaches the cbuffer), so nothing else tells. This level's is 0.
 */
export function atmosphereTerms(atmosphere: SkyAtmosphere) {
  const variance = atmosphere.wavelengthVariance;
  return {
    hr: HR_BASE + atmosphere.atmosphereDensity,
    betaR: BETA_R_PER_KM.map((b, i) => b + variance[i]) as [number, number, number],
    betaO: BETA_O_PER_KM.map(b => b * atmosphere.ozoneContribution) as [number, number, number],
  };
}

type Uniforms = Record<string, { value: unknown }>;

/** A fullscreen pass of `fragmentShader`, drawn into a target (one layer of a 3D one). */
function fullscreenPass(THREE: Three, renderer: SkyRenderer, fragmentShader: string, uniforms: Uniforms) {
  const material = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader, uniforms, depthTest: false, depthWrite: false });
  const scene = new THREE.Scene();
  const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  scene.add(quad);
  const camera = flatCamera(THREE);
  return {
    uniforms: material.uniforms,
    run: (target: unknown, layer = 0) => {
      const before = renderer.getRenderTarget(), clear = renderer.autoClear;
      renderer.autoClear = false;
      try {
        renderer.setRenderTarget(target, layer);
        renderer.render(scene, camera);
      } finally {
        renderer.setRenderTarget(before);
        renderer.autoClear = clear;
      }
    },
    dispose: () => { quad.geometry.dispose(); material.dispose(); },
  };
}

/**
 * The two tables the sky draws with, built on the GPU as the game's precompute (host 0x140a7b1bc) leaves them, one pass
 * per r layer for the 3D table: the transmittance, and the first order of in-scattering (deltaSR, deltaSM) copied into
 * the table. The game goes on to compute orders 2 to 4 (inscatterS, irradianceN, inscatterN) but never adds them: its
 * copyInscatterN copies the first order's table between a ping-pong pair, and the later deltaSR are released unread, so
 * they are not computed here. Every intermediate target is released on return.
 */
export function buildSkyTables(THREE: Three, renderer: SkyRenderer, atmosphere: SkyAtmosphere) {
  const { hr, betaR, betaO } = atmosphereTerms(atmosphere);
  const physics: Uniforms = { hr: { value: hr }, betaR: { value: new THREE.Vector3(...betaR) }, betaO: { value: new THREE.Vector3(...betaO) } };
  const [tw, th] = TRANSMITTANCE_SIZE;
  const width = SCATTERING.muS * SCATTERING.nu;
  const named = <T extends { texture: { name: string } }>(target: T, name: string): T => { target.texture.name = name; return target; };
  const nearest = { minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter };
  const table = (type: Three['HalfFloatType'] | Three['FloatType'], name: string, filter: object) => named(new THREE.WebGL3DRenderTarget(width, SCATTERING.mu, SCATTERING.r, { type, depthBuffer: false, ...filter }), name);
  // The sky reads the transmittance with the GPU's filtering, from half floats; the precompute reads full floats (see LOOKUPS)
  const transmittance = named(new THREE.WebGLRenderTarget(tw, th, { type: THREE.HalfFloatType, depthBuffer: false }), 'skyTransmittance');
  const exact = named(new THREE.WebGLRenderTarget(tw, th, { type: THREE.FloatType, depthBuffer: false, ...nearest }), 'transmittance');
  const scattering = table(THREE.HalfFloatType, 'skyScattering', {});
  scattering.texture.wrapS = scattering.texture.wrapT = scattering.texture.wrapR = THREE.RepeatWrapping;
  // Filtered as the game's sampler does: a 3D target's texture is nearest unless told, and its rows show as bands
  scattering.texture.minFilter = scattering.texture.magFilter = THREE.LinearFilter;
  // The intermediates are full floats read by texel (no filtering), and gone when the tables are built
  const deltaSR = table(THREE.FloatType, 'deltaSR', nearest), deltaSM = table(THREE.FloatType, 'deltaSM', nearest);
  const passes: { dispose: () => void }[] = [];
  const make = (shader: string, uniforms: Uniforms) => {
    const made = fullscreenPass(THREE, renderer, shader, { ...physics, ...uniforms });
    passes.push(made);
    return made;
  };
  const layers = (made: ReturnType<typeof make>, target: unknown, each?: () => void) => {
    for (let layer = 0; layer < SCATTERING.r; layer++) {
      made.uniforms['layer'].value = layer;
      each?.();
      made.run(target, layer);
    }
  };
  try {
    make(TRANSMITTANCE, { size: { value: new THREE.Vector2(tw, th) } }).run(exact);
    make(COPY_TRANSMITTANCE, { source: { value: exact.texture } }).run(transmittance);
    const t = { value: exact.texture as Texture };
    const first = make(INSCATTER1, { transmittance: t, layer: { value: 0 }, mieOutput: { value: 0 } });
    // The game writes both of these in one pass; here a pass each
    for (let layer = 0; layer < SCATTERING.r; layer++) {
      first.uniforms['layer'].value = layer;
      first.uniforms['mieOutput'].value = 0;
      first.run(deltaSR, layer);
      first.uniforms['mieOutput'].value = 1;
      first.run(deltaSM, layer);
    }
    layers(make(COPY_INSCATTER1, { deltaSR: { value: deltaSR.texture }, deltaSM: { value: deltaSM.texture }, layer: { value: 0 } }), scattering);
  } catch (error) {
    transmittance.dispose();
    scattering.dispose();
    throw error;
  } finally {
    for (const made of passes) made.dispose();
    for (const target of [exact, deltaSR, deltaSM]) target.dispose();
  }
  return { transmittance, scattering, dispose: () => { transmittance.dispose(); scattering.dispose(); } };
}

/**
 * The game's sky as a mesh drawn behind everything (put it in the scene): its tables built on `renderer`. `floor` is the
 * height (scene units, meters) the court's file is lowered by, so the camera's height is the file's; `cameraExposure` the
 * camera's exposure in stops (pvExposure is 2 to it). Release with dispose.
 */
export function gameSkyMesh(THREE: Three, renderer: SkyRenderer, settings: GameSkySettings, floor = 0, cameraExposure = 0) {
  const tables = buildSkyTables(THREE, renderer, settings);
  const v3 = (c: readonly number[]) => new THREE.Vector3(c[0], c[1], c[2]);
  const material = new THREE.ShaderMaterial({
    vertexShader: SKY_VERTEX, fragmentShader: SKY, depthWrite: false,
    uniforms: {
      transmittance: { value: tables.transmittance.texture as Texture }, scattering: { value: tables.scattering.texture as Texture },
      inverseProjection: { value: new THREE.Matrix4() }, cameraWorld: { value: new THREE.Matrix4() }, cameraZ: { value: 0 },
      sun: { value: v3(settings.sun) }, sunColor: { value: v3(settings.sunColor) }, sunDiskSize: { value: settings.sunDiskSize },
      aerosol: { value: settings.aerosolDensity }, cameraHeight: { value: settings.cameraHeight },
      rayleighStrength: { value: settings.rayleighStrength }, mieStrength: { value: settings.mieStrength }, exposure: { value: 2 ** cameraExposure * SKY_EXPOSURE },
      rayleighMul: { value: v3(settings.rayleigh.mul) }, rayleighMulStrength: { value: settings.rayleigh.mulStrength },
      rayleighAdd: { value: v3(settings.rayleigh.add) }, rayleighAddStrength: { value: settings.rayleigh.addStrength },
      mieMul: { value: v3(settings.mie.mul) }, mieMulStrength: { value: settings.mie.mulStrength },
      mieAdd: { value: v3(settings.mie.add) }, mieAddStrength: { value: settings.mie.addStrength },
    },
  });
  const mesh = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  mesh.name = 'game-sky';
  mesh.frustumCulled = false;
  mesh.renderOrder = BEHIND.sky;
  mesh.onBeforeRender = (_renderer, _scene, camera) => {
    material.uniforms['inverseProjection'].value.copy(camera.projectionMatrixInverse);
    material.uniforms['cameraWorld'].value.copy(camera.matrixWorld);
    // The camera's height in the file's own units (3.048 m each), as the shader takes it
    material.uniforms['cameraZ'].value = (camera.position.y + floor) / 3.048;
  };
  return {
    mesh,
    dispose: () => { tables.dispose(); material.dispose(); mesh.geometry.dispose(); },
  };
}

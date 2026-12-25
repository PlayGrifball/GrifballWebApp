import { readGameAmbient } from './gameAmbient';
import { leaveOut } from './gameSharedUniforms';
import { GAME_AXES, mapField, readGameSky } from './gameSky';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Triple = [number, number, number];

/**
 * The game's haze over everything it draws, as its "Screen Space Fog Pass" composes it (compute shader -717736853,
 * cbPerViewConstants SkyAtm.*, run on every pixel after the sky is drawn: 0x141f657e0 draws "Sky Atmospheric", then
 * calls the pass 0x140ac01b4):
 *
 *   color = color x T + pvExposure x light             T and light by red, green and blue
 *
 * of two fogs. The atmospheric ("Bruneton") fog: the sky's own two tables (the pass and the sky read the same pair,
 * 0x144e619f8 and 0x144d647b8) between the camera and the pixel, with the map's Light & Atmosphere fog settings and the
 * level's. And the volumetric fog, a thin gray haze between its near and far range from the camera (VOLUME_FOG).
 * Here per vertex (the game's forward shaders do the same, shbc -1006103978), by pixel on the sky. Not ported: the
 * pass's dither (a blue noise of +-1/1020 on the light), and the level's old height fog (its intensity is 0).
 */
export interface GameFogSettings {
  /**
   * The map's (mapLighting.atmosphericFog). Exact, traced through the game's code as gameSky.ts's MAP_SKY_FIELDS are:
   * field 31 -> Fog Extinction Offset (bit 31 of flag set 11), 32 -> Fog Extinction Fade Distance, 33 -> Bruneton Fog
   * Intensity, 34 -> Fog Depth Scale, 35 / 36 -> Bruneton Fog Falloff End Up / Down, 37 -> Rayleigh Strength, 38 ->
   * Inscattering Strength (bits 0 to 6 of flag set 12).
   */
  extinctionOffset: number;
  rayleighFadeDistance: number;
  intensity: number;
  depthScale: number;
  falloffEndUp: number;
  falloffEndDown: number;
  rayleighStrength: number;
  inscatteringStrength: number;
  /** The level's (its dwsg, fo11_blank -760765905, as dumped): not set by the map. */
  mieFadeDistance: number;
  mieStrength: number;
  fakeInscatteringIntensity: number;
  fakeInscatteringExtinction: number;
  fakeInscatteringDistance: number;
  fakeInscatteringColor: Triple;
  falloffStartUp: number;
  falloffStartDown: number;
  falloffPower: number;
  /** The volumetric fog, or null where the level has none or the file has not the lights it scatters. */
  volume: GameVolumeFog | null;
}

/** The volumetric fog as the pass composes it: see VOLUME_FOG. Distances in the game's units. */
export interface GameVolumeFog {
  /** Extinction per unit along a ray. */
  extinction: number;
  nearRange: number;
  farRange: number;
  /** The fog's color where the natural light is at its near intensity, and at its far one. */
  color1: Triple;
  color2: Triple;
  /** The natural light's intensity near and far, between its near and far distance from the camera. */
  naturalNear: number;
  naturalFar: number;
  naturalFrom: number;
  naturalTo: number;
  /** The sun's light on the fog (pvSunIntensity x VolFog Sun Intensity). */
  sun: Triple;
  /** The sky's light on it, by the way the ray points: pvSkyTint x the five sky colors x VolFog Indirect Light Intensity / pi. */
  sky: [Triple, Triple, Triple, Triple, Triple];
}

/**
 * The level's volumetric fog (its dwsg -760765905, Dynamic Fog \ Volumetric Fog, as the tag's bytes have it) and how
 * the game draws it. Exact:
 *
 * - It is on: a view draws it when the "VolumetricFog" render toggle (default true), VolumetricFogTextureResolution
 *   (default 16) > 0, the fog's flag bit 0 and a density above 0 hold (0x140657b34).
 * - The map sets its density (field 14, bit 21 of flag set 11), near range (16, bit 23) and far range (17, bit 24):
 *   mapLighting.volumetricFog in a court's file, its raw fields in an older one.
 * - A froxel (cs 991908321 and its variants; constants filled by 0x1406596d4) holds extinction = density x terrain
 *   factor x noise and light = extinction x (the natural light's color x (sky + sun) + the local lights); the pass
 *   "VolumetricFog::AccumulateAndScatter" (cs 2090117299) integrates them slice by slice from the near range to the
 *   far one, light += T x (L - L exp(-extinction x length)) / extinction and T x= exp(-extinction x length), and the
 *   fog pass adds the light and multiplies T at the pixel's depth.
 * - The terrain factor: with the fog's flag bit 1 and a maximum terrain fog height above 0 (both here), a froxel with
 *   no terrain under it takes Terrain Density High (0.01); the level has no terrain (its tag depends on none).
 * - The natural light: intensity = lerp(near, far, sat((d - from) / (to - from))) over the froxel's distance d to the
 *   camera, nothing where it is 0; color = lerp(color 1, color 2, intensity); sky = pvSkyTint x (0.6 + 0.4 v.z) x
 *   cube(v) x Indirect Light Intensity / pi for the ray's direction v (gameAmbient.ts's cube; no light probes), sun =
 *   pvSunIntensity x Sun Intensity x its shadow.
 *
 * INFERRED: the noise's mean (the noise texture was not read: its values below 0.45 give 0.9, above 0.55 give 1), and
 * the sun's shadow (unshadowed here). Not ported: the local lights' glow in the fog, the froxels' jitter and blur.
 */
export const VOLUME_FOG = {
  color1: [0.0742136, 0.0742136, 0.0742136] as Triple, color2: [0.693872, 0.693872, 0.693872] as Triple,
  density: 0.01, indirectLightIntensity: 1, sunIntensity: 0.18, nearRange: 0.1, farRange: 60,
  terrainDensityHigh: 0.01, noise: 0.95,
  naturalNear: 0, naturalFar: 1, naturalFrom: 80, naturalTo: 200,
  /** The map's fields and their bits of flag set 11. */
  fields: { density: { field: 14, bit: 21 }, nearRange: { field: 16, bit: 23 }, farRange: { field: 17, bit: 24 } },
} as const;

/** The level template's fog settings the map does not set: EXACT, its dwsg (-760765905) as the game copies it into the
 * view's constants (0x140a7c828), which takes a fake-inscattering distance of 0 as 0.1. */
export const LEVEL_FOG = {
  mieFadeDistance: 20000, mieStrength: 400, fakeInscatteringIntensity: 1, fakeInscatteringExtinction: 0.25,
  fakeInscatteringDistance: 0.1, fakeInscatteringColor: [0.35153, 0.56471, 0.84687] as Triple,
  falloffStartUp: 0, falloffStartDown: 0, falloffPower: 1,
};

/**
 * Whether the court is drawn through the fog. Exact: the game fogs every pixel in a full-screen pass (cs -717736853,
 * "Screen Space Fog Pass") whenever the level's dws has a sky and the map's fog intensity is above 0, its toggles on
 * by default; its own pictures of Sigma Stadium show the haze. Nothing scales its light but the map's and the
 * level's settings and the camera's exposure: the Rayleigh light takes the sky's Rayleigh Multiplied Tint Strength
 * and the Mie light the sky's Mie Scale, both the map's own (gameSky.ts's MAP_SKY_FIELDS).
 */
export const GAME_FOG_ACTIVE = true;

const num = (v: unknown): number | null => (typeof v === 'number' && Number.isFinite(v) ? v : null);

/** The fog from a court's environment: its map's atmospheric fog, or null when the file has none. */
export function readGameFog(raw: unknown): GameFogSettings | null {
  const fog = (raw as { mapLighting?: { atmosphericFog?: Record<string, unknown> } } | null)?.mapLighting?.atmosphericFog;
  if (!fog) return null;
  const read = {
    extinctionOffset: num(fog['offset']), rayleighFadeDistance: num(fog['nearFalloff']), intensity: num(fog['intensity']),
    depthScale: num(fog['depthScale']), falloffEndUp: num(fog['falloffUp']), falloffEndDown: num(fog['falloffDown']),
    rayleighStrength: num(fog['skyFogIntensity']), inscatteringStrength: num(fog['inscattering']),
  };
  if (Object.values(read).some(v => v === null)) return null;
  return { ...(read as Record<keyof typeof read, number>), ...LEVEL_FOG, volume: readVolumeFog(raw) };
}

/** The volumetric fog from a court's environment: the level's with the map's density and ranges, lit by the file's sky and sun. */
export function readVolumeFog(raw: unknown): GameVolumeFog | null {
  const lighting = (raw as { mapLighting?: { volumetricFog?: Record<string, unknown> } } | null)?.mapLighting;
  const ambient = readGameAmbient(raw), sky = readGameSky(raw);
  if (!ambient || !sky) return null;
  const own = (name: keyof typeof VOLUME_FOG.fields) => mapField(lighting, 11, VOLUME_FOG.fields[name].bit, VOLUME_FOG.fields[name].field, lighting?.volumetricFog?.[name]) ?? VOLUME_FOG[name];
  const extinction = own('density') * VOLUME_FOG.terrainDensityHigh * VOLUME_FOG.noise;
  if (extinction <= 0) return null;
  const indirect = VOLUME_FOG.indirectLightIntensity / Math.PI;
  return {
    extinction, nearRange: own('nearRange'), farRange: own('farRange'), color1: VOLUME_FOG.color1, color2: VOLUME_FOG.color2,
    naturalNear: VOLUME_FOG.naturalNear, naturalFar: VOLUME_FOG.naturalFar, naturalFrom: VOLUME_FOG.naturalFrom, naturalTo: VOLUME_FOG.naturalTo,
    sun: sky.sunLight.map(c => c * VOLUME_FOG.sunIntensity) as Triple,
    sky: ambient.colors.map(color => color.map((c, i) => c * ambient.tint[i] * indirect) as Triple) as GameVolumeFog['sky'],
  };
}

/** The fog's GLSL: gameFog (its light; `through`, its transmittance by color) for a world position in the scene's meters, seen from the camera's. */
export const FOG_GLSL = /* glsl */ `
uniform sampler2D gameFogTransmittance;
uniform sampler3D gameFogScattering;
uniform vec3 gameFogSun, gameFogRayleighMul, gameFogRayleighAdd, gameFogMieMul, gameFogMieAdd, gameFogFakeColor;
uniform float gameFogFloor, gameFogRayleighMulStrength, gameFogRayleighAddStrength, gameFogMieMulStrength, gameFogMieAddStrength, gameFogSkyMieStrength;
uniform vec4 gameFogA;  // extinction offset, rayleigh fade distance, mie fade distance, depth scale
uniform vec4 gameFogB;  // intensity, rayleigh strength, mie strength, inscattering strength
uniform vec4 gameFogC;  // fake extinction, fake intensity, fake distance, falloff power
uniform vec4 gameFogD;  // falloff start up, end up, start down, end down
uniform vec4 gameFogVolume;  // the volumetric fog's extinction per unit, near range, far range, 1 / (natural light's to - from)
uniform vec4 gameFogNatural;  // its natural light's near intensity, far intensity, from
uniform vec3 gameFogVolumeColor1, gameFogVolumeColor2, gameFogVolumeSun, gameFogVolumeSky[5];
vec4 gameFogS(float r, float mu, float muS, float k, float fr) {
  float rho = sqrt(r * r - 40449599300000.0), rmu = mu * r, disc = rmu * rmu - r * r + 40449599300000.0;
  bool ground = rmu < 0.0 && disc > 0.0;
  float sg = ground ? 1.0 : -1.0, c1 = ground ? 0.0 : 766802657000.0, c2 = ground ? 0.0 : 875672.688, c3 = ground ? 0.49609375 : 0.50390625;
  float uR = rho * 1.1062923e-06 + 0.015625;
  float uMu = (sqrt(c1 + disc) + sg * rmu) / (rho + c2) * 0.4921875 + c3;
  float uMuS = atan(max(muS, -0.197500005) * 5.34962368) * 0.440340906 + 0.374062508;
  return textureLod(gameFogScattering, vec3((uMuS + k) * 0.125, uMu, uR), 0.0) * (1.0 - fr)
    + textureLod(gameFogScattering, vec3((uMuS + k + 1.0) * 0.125, uMu, uR), 0.0) * fr;
}
vec3 gameFogT(float r, float mu) {
  float v = min(max(sqrt((r - 6360000.0) * 1.66666669e-05), 0.0250000004), 1.0);
  float u = atan((mu + 0.150000006) * 12.262105) * 0.666666687;
  return textureLod(gameFogTransmittance, vec2(u, v), 0.0).rgb;
}
vec3 gameFog(vec3 worldMeters, vec3 cameraMeters, out vec3 through) {
  // The game's axes (x, y across, z up) in its units (3.048 m), the floor's height added back
  vec3 P = gameAxes(worldMeters + vec3(0.0, gameFogFloor, 0.0)) / 3.048;
  vec3 C = gameAxes(cameraMeters + vec3(0.0, gameFogFloor, 0.0)) / 3.048;
  vec3 s = normalize(gameFogSun);
  vec3 dv = P - C;
  float D = length(dv);
  vec3 n = dv / max(D, 1e-6);
  vec3 v = normalize(vec3(n.xy, max(abs(n.z), 0.00999999978)));
  vec3 cam = vec3(C.xy * 0.328083992, C.z * 0.328083992 + 6366370.5);
  float r0 = length(cam), rmu = dot(cam, v);
  float t = max(-rmu - sqrt(41216402000000.0 - r0 * r0 + rmu * rmu), 0.0);
  vec3 at = cam;
  float r = r0;
  if (t > 0.0) { at = cam + t * v; r = 6420000.0; rmu = t + rmu; }
  float mu = rmu / r, nu = dot(n, s), muS = dot(at, s) / r;
  float Dd = D * 0.328083992 * gameFogA.w;
  float r1 = min(max(sqrt((Dd + 2.0 * r * mu) * Dd + r * r), 6360000.0), 6420000.0);
  float mu1 = min(max((Dd + mu * r) / r1, -1.0), 1.0);
  float muS1 = (Dd * nu + muS * r) / r1;
  vec3 T0 = gameFogT(r, mu), T1 = gameFogT(r1, mu1);
  vec3 Tseg = min(T0 / T1, vec3(1.0));
  float f = (nu + 1.0) * 3.5, k = floor(f), fr = f - k;
  vec4 S0 = gameFogS(r, mu, muS, k, fr), S1 = gameFogS(r1, mu1, muS1, k, fr);
  vec3 ins = max(S0.rgb - S1.rgb * Tseg, 0.0);
  float sR = clamp(Dd / max(gameFogA.y * gameFogA.w, 1.0), 0.0, 1.0);
  vec3 rayleigh = vec3(0.0), mie = vec3(0.0);
  vec3 T = vec3(1.0);
  if (!(r > 6420000.0)) {
    T = clamp(Tseg - sR * Tseg * gameFogA.x - clamp((D * 0.328083992 - gameFogA.y) * gameFogA.w, 0.0, 1.0) / max(gameFogA.y * gameFogA.w, 1.0) * 0.200000003, 0.0, 1.0);
    float sM = clamp(Dd / max(gameFogA.z * gameFogA.w, 10.0), 0.0, 1.0);
    float mieA = max(S0.a - S1.a * Tseg.r, 0.0);
    float shade = clamp(muS * 50.0, 0.0, 1.0);
    float mieShadowed = shade * shade * (3.0 - 2.0 * shade) * mieA;
    float p1 = nu * nu + 1.0;
    rayleigh = gameFogB.y * sR * p1 * 0.0596831031 * gameFogRayleighMul * (gameFogRayleighAddStrength * gameFogRayleighAdd + ins) * gameFogRayleighMulStrength;
    float phaseM = p1 * 0.0162772071 * exp2(log2(max(0.0, 1.6400001 - nu * 1.60000002)) * -1.5);
    vec3 m = mieShadowed * ins / max(ins.r, 9.99999975e-05) * gameFogSkyMieStrength * vec3(1.0, 0.429629624, 0.175226569);
    mie = gameFogB.z * sM * phaseM * gameFogMieMul * (gameFogMieAddStrength * gameFogMieAdd + m) * gameFogMieMulStrength;
  }
  // The fake inscattering beyond its distance (every distance when it is 0)
  if (D > gameFogC.z) {
    float g = clamp(max(D - gameFogC.z, 0.0) / gameFogC.z, 0.0, 1.0);
    vec3 delta = (gameFogFakeColor * ((rayleigh.r + rayleigh.g + rayleigh.b) * 0.333333343) * gameFogC.y - rayleigh) * g;
    rayleigh = rayleigh + delta - delta * gameFogB.w;
    vec3 dT = (gameFogC.x - T) * g;
    T = T + dT - dT * gameFogB.w;
  }
  vec3 light = rayleigh + mie;
  // The falloff up and down (the falloff direction straight down)
  if (gameFogD.x + gameFogD.z < 2.0) {
    float down = -n.z;
    float start = down < 0.0 ? gameFogD.z : gameFogD.x, end = down < 0.0 ? gameFogD.w : gameFogD.y;
    float fall = exp2(log2(clamp(max(abs(down) - start, 0.0) / max(end - start, 9.99999997e-07), 0.0, 1.0)) * gameFogC.w);
    light *= 1.0 - fall;
    T = fall * (1.0 - T) + T;
  }
  light *= gameFogB.x;
  T = clamp(gameFogB.x * (T - 1.0) + 1.0, 0.0, 1.0);
  // The volumetric fog: from its near range to its far one along the view's depth, or to the surface
  float facing = max(dot(normalize(worldMeters - cameraMeters), -vec3(viewMatrix[0][2], viewMatrix[1][2], viewMatrix[2][2])), 0.001);
  float from = gameFogVolume.y / facing, to = min(D, gameFogVolume.z / facing);
  if (gameFogVolume.x > 0.0 && to > from) {
    vec3 c = n * n;
    vec3 lit = (0.6 + 0.4 * n.z) * (c.z * (n.z > 0.0 ? gameFogVolumeSky[0] : 0.5 * gameFogVolumeSky[0]) + c.x * (n.x > 0.0 ? gameFogVolumeSky[1] : gameFogVolumeSky[2])
      + c.y * (n.y > 0.0 ? gameFogVolumeSky[3] : gameFogVolumeSky[4])) + gameFogVolumeSun;
    float stride = (to - from) * 0.25;
    vec3 glow = vec3(0.0);
    for (int i = 0; i < 4; i++) {
      float along = from + (float(i) + 0.5) * stride;
      float natural = mix(gameFogNatural.x, gameFogNatural.y, clamp((along - gameFogNatural.z) * gameFogVolume.w, 0.0, 1.0));
      if (natural > 0.0) glow += mix(gameFogVolumeColor1, gameFogVolumeColor2, natural) * exp(-gameFogVolume.x * (along - from));
    }
    light += glow * lit * (1.0 - exp(-gameFogVolume.x * stride));
    T *= exp(-gameFogVolume.x * (to - from));
  }
  through = T;
  return light;
}
`;
/** A lit material's vertex shader's: vGameFog and vGameFogThrough, the fog's light and transmittance at the vertex. */
export const FOG_VERTEX = /* glsl */ `varying vec3 vGameFog, vGameFogThrough;
${GAME_AXES}
${FOG_GLSL}`;

/**
 * How far away the fog takes the sky to be, in meters: beyond every fade distance of the fog (its longest, the Mie's
 * 20000 units), so the sky takes the fog's far limit. Exact: the game draws the sky and then runs the fog pass on
 * every pixel (0x141f657e0), the sky's too (their depth is 0: the pass has a branch for it, which gives them the whole
 * fake inscattering). INFERRED: the distance itself, the view's far plane, which was not read; every term of the fog
 * is at its limit beyond 914 units but the Mie's fade, which is next to nothing at any distance.
 */
export const SKY_FOG_METERS = 1e6;

/**
 * The game's sky (gameSky.ts's material) seen through the fog as the farthest thing there is: its color x the fog's
 * transmittance + the fog's inscatter x `gameFogExposure`, by pixel. `uniforms` are the fog's (gameFogUniforms).
 */
export function fogTheSky(sky: { fragmentShader: string, uniforms: Record<string, { value: unknown }>, needsUpdate: boolean }, uniforms: Record<string, { value: unknown }>): boolean {
  const main = 'void main() {', end = '#include <tonemapping_fragment>';
  if (!sky.fragmentShader.includes(main) || !sky.fragmentShader.includes(end) || sky.fragmentShader.includes('skyFog')) return false;
  Object.assign(sky.uniforms, uniforms);
  leaveOut(sky.uniforms);
  sky.fragmentShader = sky.fragmentShader
    .replace(main, `${FOG_GLSL}uniform float gameFogExposure;\n${main}`)
    .replace(end, `vec3 skyFogThrough;
  vec3 skyFog = gameFog(cameraPosition + normalize(vDirection) * ${SKY_FOG_METERS.toFixed(1)}, cameraPosition, skyFogThrough);
  gl_FragColor.rgb = gl_FragColor.rgb * skyFogThrough + skyFog * gameFogExposure;
  ${end}`);
  sky.needsUpdate = true;
  return true;
}

/** A fogged material's fragment shader's: what it declares, and its color through the fog (after its own light, before the display). */
export const FOG_FRAGMENT = 'varying vec3 vGameFog, vGameFogThrough;\nuniform float gameFogExposure;';
export const FOG_COLOR = 'gl_FragColor.rgb = gl_FragColor.rgb * vGameFogThrough + vGameFog * gameFogExposure;';
/** The same for light added to what is behind it: what the fog lets through of it. */
export const FOG_THROUGH = 'gl_FragColor.rgb *= vGameFogThrough;';

/**
 * The fog at a lit piece's vertex, from where the vertex stands in the world: a piece drawn with others in one go stands
 * by its own instance's matrix too (without it a tower 300 m out was hazed as if it stood at the court's middle).
 */
export const FOG_PLACE = `	vec4 gameFogAt = vec4(transformed, 1.0);
	#ifdef USE_INSTANCING
		gameFogAt = instanceMatrix * gameFogAt;
	#endif
	#ifdef USE_BATCHING
		gameFogAt = batchingMatrix * gameFogAt;
	#endif
	vGameFog = gameFog((modelMatrix * gameFogAt).xyz, cameraPosition, vGameFogThrough);`;

const FOG_VARYINGS = 'varying vec3 vGameFog, vGameFogThrough;', PLACE_VARYING = 'varying vec3 vGameFogAt;';
const FOG_AT_VERTEX = 'vGameFog = gameFog((modelMatrix * gameFogAt).xyz, cameraPosition, vGameFogThrough);';

/**
 * The fog of a fogged lit material (withGameFog's) worked out at each pixel, not between its corners' (once). Exact:
 * the game's fog is a full-screen pass, by each pixel's depth. By vertex it is the same but for a piece whose
 * triangles are hundreds of meters long, whose corners' fog says nothing about what is between them: Sigma Stadium's
 * ring has faces 1.5 km long, and had twice the fog's light where it passes behind the towers. For the far pieces
 * alone (gameFar.ts): a pixel's fog is a dozen reads of its tables. False when the shader has no fog by vertex.
 */
export function fogByPixel(shader: { vertexShader: string, fragmentShader: string }): boolean {
  const { vertexShader, fragmentShader } = shader;
  if (![FOG_VARYINGS, FOG_AT_VERTEX].every(line => vertexShader.includes(line)) || ![FOG_FRAGMENT, FOG_COLOR].every(line => fragmentShader.includes(line))) return false;
  shader.vertexShader = vertexShader.replace(FOG_VARYINGS, PLACE_VARYING).replace(FOG_AT_VERTEX, 'vGameFogAt = (modelMatrix * gameFogAt).xyz;');
  shader.fragmentShader = fragmentShader
    .replace(FOG_VARYINGS, PLACE_VARYING)
    // Right before main: another patch may have the game's axes already
    .replace('void main() {', `#ifndef GAME_AXES
#define GAME_AXES
${GAME_AXES}
#endif
${FOG_GLSL}
void main() {`)
    .replace(FOG_COLOR, `vec3 gameFogThrough;
	vec3 gameFogLight = gameFog(vGameFogAt, cameraPosition, gameFogThrough);
	gl_FragColor.rgb = gl_FragColor.rgb * gameFogThrough + gameFogLight * gameFogExposure;`);
  return true;
}

/** The fog's name in a lit material's program cache key. */
export const FOG_PATCH = 'game-fog';

/**
 * Every lit material under `root` takes the game's fog (its own shader joined first): the vertex's fog in its vertex
 * shader, color x transmittance + inscatter x `exposure` at the end of its fragment shader. `uniforms` are shared by all.
 * The fog is named in the material's program cache key (joinShader): its two tables are samplers, and a material
 * without the fog must never draw with a fogged one's program.
 */
export function withGameFog(root: Object3D, uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material>) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material)) continue;
      if ((material as { isShaderMaterial?: boolean }).isShaderMaterial) {
        if (material.userData['hardLight'] && fogHardLight(material as unknown as Drawn, uniforms)) ready.add(material);
        continue;
      }
      ready.add(material);
      joinShader(material, FOG_PATCH, shader => {
        Object.assign(shader.uniforms, uniforms);
        shader.vertexShader = FOG_VERTEX + shader.vertexShader.replace('#include <worldpos_vertex>',
          `#include <worldpos_vertex>\n${FOG_PLACE}`);
        shader.fragmentShader = `${FOG_FRAGMENT}\n` + shader.fragmentShader.replace('#include <opaque_fragment>', `#include <opaque_fragment>\n\t${FOG_COLOR}`);
      });
    }
  });
}

/** A material drawn by its own shaders (a light bridge's hard light). */
interface Drawn { userData?: Record<string, unknown>, vertexShader: string, fragmentShader: string, uniforms: Record<string, { value: unknown }>, needsUpdate: boolean }

/**
 * A light bridge's hard light through the fog, as the game's forward shaders take it (per vertex, color x
 * transmittance + inscatter before the blend). INFERRED: the forward pass's switch (ecUseAtmosphericFog) is filled at
 * run time and was not read; the game's pictures show the bridges as hazed as the walls beside them.
 * The light beam is added to what is behind it, which has the fog's light already: it takes the transmittance alone.
 * Exact: its vertex shader multiplies the fog's light by ecInscatterScale. INFERRED: that scale is 0 for an additive
 * material (its fill was not read; the beam's pixel shader adds the fog's light after the exposure, where the hard
 * light's adds it before, which only agree when there is none).
 */
export function fogHardLight(material: Drawn, uniforms: Record<string, { value: unknown }>): boolean {
  const placed = 'vec4 mv = modelViewMatrix * local;', colored = '#include <tonemapping_fragment>';
  if (!material.vertexShader.includes(placed) || !material.fragmentShader.includes(colored) || material.vertexShader.includes('vGameFog')) return false;
  Object.assign(material.uniforms, uniforms);
  leaveOut(material.uniforms);
  material.vertexShader = material.vertexShader
    .replace('void main() {', `${FOG_VERTEX}\nvoid main() {`)
    .replace(placed, `vGameFog = gameFog((modelMatrix * local).xyz, cameraPosition, vGameFogThrough);\n  ${placed}`);
  material.fragmentShader = material.fragmentShader
    .replace('void main() {', `${FOG_FRAGMENT}\nvoid main() {`)
    .replace(colored, `${material.userData?.['hardLight'] === 'lightBeam' ? FOG_THROUGH : FOG_COLOR}\n  ${colored}`);
  material.needsUpdate = true;
  return true;
}

/** The uniforms the fog reads: the sky's tables, tints and strengths (its material's), the fog's settings, the camera's exposure. */
export function gameFogUniforms(THREE: Three, sky: Record<string, { value: unknown }>, fog: GameFogSettings, floorMeters: number, exposure: number) {
  const volume = fog.volume;
  const v3 = (c?: Triple) => new THREE.Vector3(...(c ?? [0, 0, 0]));
  return {
    gameFogTransmittance: sky['transmittance'], gameFogScattering: sky['scattering'], gameFogSun: sky['sun'],
    gameFogRayleighMul: sky['rayleighMul'], gameFogRayleighAdd: sky['rayleighAdd'], gameFogMieMul: sky['mieMul'], gameFogMieAdd: sky['mieAdd'],
    gameFogRayleighMulStrength: sky['rayleighMulStrength'], gameFogRayleighAddStrength: sky['rayleighAddStrength'],
    gameFogMieMulStrength: sky['mieMulStrength'], gameFogMieAddStrength: sky['mieAddStrength'], gameFogSkyMieStrength: sky['mieStrength'],
    gameFogFakeColor: { value: new THREE.Vector3(...fog.fakeInscatteringColor) },
    gameFogFloor: { value: floorMeters },
    gameFogA: { value: new THREE.Vector4(fog.extinctionOffset, fog.rayleighFadeDistance, fog.mieFadeDistance, fog.depthScale) },
    gameFogB: { value: new THREE.Vector4(fog.intensity, fog.rayleighStrength, fog.mieStrength, fog.inscatteringStrength) },
    gameFogC: { value: new THREE.Vector4(fog.fakeInscatteringExtinction, fog.fakeInscatteringIntensity, fog.fakeInscatteringDistance, fog.falloffPower) },
    gameFogD: { value: new THREE.Vector4(fog.falloffStartUp, fog.falloffEndUp, fog.falloffStartDown, fog.falloffEndDown) },
    gameFogVolume: { value: new THREE.Vector4(volume?.extinction ?? 0, volume?.nearRange ?? 0, volume?.farRange ?? 0, volume ? 1 / Math.max(volume.naturalTo - volume.naturalFrom, 1e-4) : 0) },
    gameFogNatural: { value: new THREE.Vector4(volume?.naturalNear ?? 0, volume?.naturalFar ?? 0, volume?.naturalFrom ?? 0, 0) },
    gameFogVolumeColor1: { value: v3(volume?.color1) }, gameFogVolumeColor2: { value: v3(volume?.color2) }, gameFogVolumeSun: { value: v3(volume?.sun) },
    gameFogVolumeSky: { value: [0, 1, 2, 3, 4].map(i => v3(volume?.sky[i])) },
    gameFogExposure: { value: exposure },
  };
}

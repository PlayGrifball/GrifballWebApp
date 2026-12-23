import { GAME_AXES } from './gameSky';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Triple = [number, number, number];

/**
 * The game's atmospheric fog on opaque surfaces (its "Bruneton" fog), as the game's material vertex shader computes it
 * (shbc -1006103978, cbPerViewConstants SkyAtm.*; render README "Sky"): per vertex, the sky's own scattering tables
 * between the camera and the vertex, the map's Light & Atmosphere fog settings and the level's, then in the pixel
 * shader color x transmittance + inscatter, before the camera's exposure.
 */
export interface GameFogSettings {
  /** The map's (mapLighting.atmosphericFog; Forge ids 31..38, their DWS fields INFERRED by the menu's order). */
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
}

/** The level template's fog settings the map does not set: EXACT, its dwsg (-760765905) as the game copies it into the
 * view's constants (0x140a7c828), which takes a fake-inscattering distance of 0 as 0.1. */
export const LEVEL_FOG = {
  mieFadeDistance: 20000, mieStrength: 400, fakeInscatteringIntensity: 1, fakeInscatteringExtinction: 0.25,
  fakeInscatteringDistance: 0.1, fakeInscatteringColor: [0.35153, 0.56471, 0.84687] as Triple,
  falloffStartUp: 0, falloffStartDown: 0, falloffPower: 1,
};

/**
 * Whether the court is drawn through the fog. Exact: the game fogs every opaque pixel in a full-screen pass (cs
 * -717736853, "Screen Space Fog Pass") whenever the level's dws has a sky and the map's fog intensity is above 0, its
 * toggles on by default; its own pictures of Sigma Stadium show the haze. That pass has this vertex shader's formula
 * per pixel, the transmittance per color channel (this one takes the red for all three), and adds
 * color x transmittance + inscatter x exposure after the lighting.
 */
export const GAME_FOG_ACTIVE = true;

/**
 * FITTED, the fog's one number that is: its inscattered light against the formula's. The game's own pictures of Sigma
 * Stadium (the sky, a far peak, the towers' shaded faces, through the game's display undone) have 5.4 to 6.2 times the
 * formula's haze on red, green and blue alike, at every distance; what scales it in the game (the tables' sun, a
 * setting read by the wrong name) was not found. One value for every surface, the sky and every view.
 */
export const GAME_FOG_LIGHT = 5.5;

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
  return { ...(read as Record<keyof typeof read, number>), ...LEVEL_FOG };
}

/** The fog's GLSL: gameFog (rgb inscatter, a transmittance) for a world position in the scene's meters, seen from the camera's. */
export const FOG_GLSL = /* glsl */ `
uniform sampler2D gameFogTransmittance;
uniform sampler3D gameFogScattering;
uniform vec3 gameFogSun, gameFogRayleighMul, gameFogRayleighAdd, gameFogMieMul, gameFogMieAdd, gameFogFakeColor;
uniform float gameFogFloor, gameFogRayleighMulStrength, gameFogRayleighAddStrength, gameFogMieMulStrength, gameFogMieAddStrength, gameFogSkyMieStrength;
uniform vec4 gameFogA;  // extinction offset, rayleigh fade distance, mie fade distance, depth scale
uniform vec4 gameFogB;  // intensity, rayleigh strength, mie strength, inscattering strength
uniform vec4 gameFogC;  // fake extinction, fake intensity, fake distance, falloff power
uniform vec4 gameFogD;  // falloff start up, end up, start down, end down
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
vec4 gameFog(vec3 worldMeters, vec3 cameraMeters) {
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
  float T = 1.0;
  if (!(r > 6420000.0)) {
    T = clamp(Tseg.r - sR * Tseg.r * gameFogA.x - clamp((D * 0.328083992 - gameFogA.y) * gameFogA.w, 0.0, 1.0) / max(gameFogA.y * gameFogA.w, 1.0) * 0.200000003, 0.0, 1.0);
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
    float dT = (gameFogC.x - T) * g;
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
  return vec4(gameFogB.x * light, clamp(gameFogB.x * (T - 1.0) + 1.0, 0.0, 1.0));
}
`;
/** A lit material's vertex shader's: vGameFog, the fog at the vertex. */
export const FOG_VERTEX = /* glsl */ `varying vec4 vGameFog;
${GAME_AXES}
${FOG_GLSL}`;

/**
 * INFERRED: how far away the fog takes the sky to be, in meters: beyond every fade distance of the fog (its longest,
 * the Mie's 20000 units), so the sky takes the fog's far limit. The game's fog pass runs on sky pixels too (it gives
 * them a distance for its near ramp, and the level's fog has a sky contribution of 1), and its own pictures show the
 * sky in the far haze's color; the depth it takes for them was not read.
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
  sky.fragmentShader = sky.fragmentShader
    .replace(main, `${FOG_GLSL}uniform float gameFogExposure;\n${main}`)
    .replace(end, `vec4 skyFog = gameFog(cameraPosition + normalize(vDirection) * ${SKY_FOG_METERS.toFixed(1)}, cameraPosition);
  gl_FragColor.rgb = gl_FragColor.rgb * skyFog.a + skyFog.rgb * gameFogExposure;
  ${end}`);
  sky.needsUpdate = true;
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
          '#include <worldpos_vertex>\n\tvGameFog = gameFog((modelMatrix * vec4(transformed, 1.0)).xyz, cameraPosition);');
        shader.fragmentShader = 'varying vec4 vGameFog;\nuniform float gameFogExposure;\n' + shader.fragmentShader.replace('#include <opaque_fragment>',
          '#include <opaque_fragment>\n\tgl_FragColor.rgb = gl_FragColor.rgb * vGameFog.a + vGameFog.rgb * gameFogExposure;');
      });
    }
  });
}

/** A material drawn by its own shaders (a light bridge's hard light). */
interface Drawn { vertexShader: string, fragmentShader: string, uniforms: Record<string, { value: unknown }>, needsUpdate: boolean }

/**
 * A light bridge's hard light through the fog, as the game's forward shaders take it (per vertex, color x
 * transmittance + inscatter before the blend). INFERRED: the forward pass's switch (ecUseAtmosphericFog) is filled at
 * run time and was not read; the game's pictures show the bridges as hazed as the walls beside them.
 */
export function fogHardLight(material: Drawn, uniforms: Record<string, { value: unknown }>): boolean {
  const placed = 'vec4 mv = modelViewMatrix * local;', colored = '#include <tonemapping_fragment>';
  if (!material.vertexShader.includes(placed) || !material.fragmentShader.includes(colored) || material.vertexShader.includes('vGameFog')) return false;
  Object.assign(material.uniforms, uniforms);
  material.vertexShader = material.vertexShader
    .replace('void main() {', `${FOG_VERTEX}\nvoid main() {`)
    .replace(placed, `vGameFog = gameFog((modelMatrix * local).xyz, cameraPosition);\n  ${placed}`);
  material.fragmentShader = material.fragmentShader
    .replace('void main() {', 'varying vec4 vGameFog;\nuniform float gameFogExposure;\nvoid main() {')
    .replace(colored, `gl_FragColor.rgb = gl_FragColor.rgb * vGameFog.a + vGameFog.rgb * gameFogExposure;\n  ${colored}`);
  material.needsUpdate = true;
  return true;
}

/** The uniforms the fog reads: the sky's tables and tints (its material's), the fog's settings, the camera's exposure (times GAME_FOG_LIGHT). */
export function gameFogUniforms(THREE: Three, sky: Record<string, { value: unknown }>, fog: GameFogSettings, floorMeters: number, exposure: number) {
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
    gameFogExposure: { value: exposure * GAME_FOG_LIGHT },
  };
}

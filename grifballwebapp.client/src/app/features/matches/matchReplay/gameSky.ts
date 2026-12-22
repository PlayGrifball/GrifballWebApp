/**
 * Halo Infinite's own sky, as its Dynamic World State draws it: a port of the game's sky_atmospheric_scattering_rendering
 * pixel shader (a Bruneton & Neyret atmosphere) over the two lookup tables its sky_atmospheric_scattering_precompute
 * compute shaders build at load time (transmittance, and the in-scattering through its multiple orders, with the ground's
 * irradiance they need), built here the same way on the GPU from the level's own atmosphere density, ozone and wavelength
 * variance. The court's file carries what it draws with (scene.extras.environment): the level's dws (its sun, sky and
 * atmosphere, read from its dwsg tag) and the map's mapLighting (its Light & Atmosphere settings).
 *
 * Exact, read from the game's shaders and executable: the formulas below and their constants (the tables' sizes and
 * coordinates, the phases, the sun's disc and glare, the observer's radius, the precompute's passes and physical
 * constants). What the game's native code decides instead (the sun's direction from the map's yaw and pitch, the number
 * of scattering orders, the exposure) is not in its files: those values are marked INFERRED or FITTED (matched to the
 * game's own pictures of a court) where they are set, until that code is traced.
 */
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
 * ground, top and limit radii, the Mie scale height, the Mie scattering and extinction coefficients (per km) and the
 * ground's reflectance (AVERAGE_GROUND_REFLECTANCE). The tables hold beta times a distance, unitless, so the sky shader
 * (which works in meters) reads them as they are.
 */
export const ATMOSPHERE = { rg: 6360, rt: 6420, rl: 6421, hm: 1.2, betaMSca: 0.004, betaMEx: 0.00444, groundReflectance: 0.1 } as const;
/** Exact: the Rayleigh scale height is the level's atmosphere density plus 8 km (the ozone's follows it, see TRANSMITTANCE). */
export const HR_BASE = 8;
/** Exact (per km): Rayleigh's beta, and the ozone's before the level's contribution scales it. */
export const BETA_R_PER_KM = [0.0058, 0.0135, 0.0331] as const;
export const BETA_O_PER_KM = [0.0020556, 0.0049788, 0.0002136] as const;
/**
 * INFERRED: how many higher orders the multiple-scattering loop runs. The game steps a state machine (0..10, skipping 3
 * and 8) and repeats the multiple-scattering steps while a counter is below 2: read as a loop of counter = 0 and 1,
 * on the Bruneton & Neyret 2008 structure (their own code runs orders 2 to 4): orders 2 and 3 on top of the first, three
 * orders in all. The exe's facts do not pin the count.
 */
export const MULTIPLE_SCATTERING_ORDERS = 2;
/** FITTED to the game's pictures: the Mie strength (a host value in the sky shader) and the exposure of the sky. */
export const MIE_STRENGTH = 3;
export const SKY_EXPOSURE = 3.6;
/** INFERRED: the sun stands opposite the map's Sun Direction yaw (it matches the sun in the game's picture of a court). */
export const SUN_AZIMUTH_OFFSET = 180;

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
  rayleighStrength: number;
  rayleigh: { mul: [number, number, number], mulStrength: number, add: [number, number, number], addStrength: number };
  mie: { mul: [number, number, number], mulStrength: number, add: [number, number, number], addStrength: number };
}

const num = (v: unknown, otherwise: number): number => (typeof v === 'number' && Number.isFinite(v) ? v : otherwise);
const rgb = (v: unknown, otherwise: [number, number, number]): [number, number, number] =>
  (Array.isArray(v) && v.length >= 3 && v.slice(0, 3).every(c => typeof c === 'number' && Number.isFinite(c)) ? [v[0], v[1], v[2]] : otherwise);
const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});

/** The game sky's settings from a court's environment (scene.extras.environment), or null without its dws. */
export function readGameSky(raw: unknown): GameSkySettings | null {
  const environment = record(raw);
  if (!environment['dws'] || typeof environment['dws'] !== 'object') return null;
  const atmosphere = record(record(environment['dws'])['atmosphere']);
  const lighting = record(environment['mapLighting']);
  const direction = record(lighting['sunDirection']);
  const yaw = (num(direction['yaw'], 0) + SUN_AZIMUTH_OFFSET) * Math.PI / 180;
  const pitch = num(direction['pitch'], 45) * Math.PI / 180;
  return {
    sun: [Math.cos(yaw) * Math.cos(pitch), Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch)],
    sunDiskSize: num(atmosphere['sunDiskSize'], 1.5),
    aerosolDensity: num(atmosphere['aerosolDensity'], 10000),
    atmosphereDensity: num(atmosphere['atmosphereDensity'], 5),
    ozoneContribution: num(atmosphere['ozoneContribution'], 0.6),
    wavelengthVariance: rgb(atmosphere['wavelengthVariance'], [0, 0, 0]),
    cameraHeight: num(atmosphere['cameraHeight'], 0),
    sunColor: rgb(atmosphere['sunLightColor'], [1, 1, 1]),
    // The map's Sky Intensity (Rayleigh), else the level's Rayleigh scale
    rayleighStrength: num(record(lighting['skyRendering'])['rayleighIntensity'], num(atmosphere['rayleighScale'], 22)),
    rayleigh: {
      mul: rgb(atmosphere['rayleighMultipliedTint'], [1, 1, 1]), mulStrength: num(atmosphere['rayleighMultipliedTintStrength'], 1),
      add: rgb(atmosphere['rayleighAdditiveTint'], [1, 1, 1]), addStrength: num(atmosphere['rayleighAdditiveTintStrength'], 0),
    },
    mie: {
      mul: rgb(atmosphere['mieMultipliedTint'], [1, 1, 1]), mulStrength: num(atmosphere['mieMultipliedTintStrength'], 0),
      add: rgb(atmosphere['mieAdditiveTint'], [1, 1, 1]), addStrength: num(atmosphere['mieAdditiveTintStrength'], 0),
    },
  };
}

/** Toward the sun in the scene's axes (y up), from the game's (z up): what the scene's own sun light is set to. */
export const sunInScene = (THREE: Three, sun: readonly number[]): Vector3 => new THREE.Vector3(sun[0], sun[2], -sun[1]).normalize();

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

/** What every precompute shader shares: the level's scale height and betas (uniforms), the fixed ones, the phases. */
const PRECOMPUTE = /* glsl */ `${COMMON}
const float HM = ${ATMOSPHERE.hm.toFixed(1)};  // km
const vec3 BETA_M_SCA = vec3(${ATMOSPHERE.betaMSca}), BETA_M_EX = vec3(${ATMOSPHERE.betaMEx});  // per km
const float GROUND_REFLECTANCE = ${ATMOSPHERE.groundReflectance.toFixed(1)};
uniform float hr;
uniform vec3 betaR, betaO;
float phaseR(float nu) { return (nu * nu + 1.0) * 0.0596831031; }
float phaseM(float nu) { return (nu * nu + 1.0) * 0.0162772071 * pow(max(0.0, 1.6400001 - nu * 1.60000002), -1.5); }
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
// A texel of a scattering table at (r, mu, mu_s, nu), nu as (nu + 1) / 2: the game reads these by TextureLoad (the nearest
// texel in r, mu and mu_s, a lerp between two texels in nu)
vec3 fetch4D(sampler3D table, float r, float mu, float muS, float nuT) {
  float H = sqrt(RT * RT - RG * RG), rho = sqrt(r * r - RG * RG), rmu = r * mu;
  float delta = RG * RG + (rmu * rmu - r * r);
  bool ground = rmu < 0.0 && delta > 0.0;
  float sgn = ground ? 1.0 : -1.0, cy = ground ? 0.0 : H * H, cz = ground ? 0.0 : H;
  float uMu = (ground ? -0.5 / ${SIZE.mu} : 0.5 / ${SIZE.mu}) + 0.5 + (0.5 - 1.0 / ${SIZE.mu}) * ((sgn * rmu + sqrt(delta + cy)) / (rho + cz));
  float uR = (1.0 - 1.0 / ${SIZE.r}) * (rho / H) + 0.5 / ${SIZE.r};
  float uMuS = (1.0 - 1.0 / ${SIZE.muS}) * (atan(max(muS, -0.197500005) * 5.34962368) * 0.454545438 + 0.370000005) + 0.5 / ${SIZE.muS};
  float lerpNu = nuT * ${(SCATTERING.nu - 1).toFixed(1)}, k = floor(lerpNu), fr = lerpNu - k;
  float width = ${f1(SCATTERING.muS * SCATTERING.nu)};
  int y = int(clamp(uMu, 0.0, 1.0) * (${SIZE.mu} - 1.0) + 0.5), z = int(clamp(uR, 0.0, 1.0) * (${SIZE.r} - 1.0) + 0.5);
  int x0 = int(clamp((uMuS + k) / ${SIZE.nu}, 0.0, 1.0) * (width - 1.0) + 0.5);
  int x1 = int(clamp((k + 1.0 + uMuS) / ${SIZE.nu}, 0.0, 1.0) * (width - 1.0) + 0.5);
  return texelFetch(table, ivec3(x0, y, z), 0).rgb * (1.0 - fr) + texelFetch(table, ivec3(x1, y, z), 0).rgb * fr;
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

/** The ground's irradiance from the sun (cs -1910890649): the sun's transmittance times its cosine, a row a ring of r. */
const IRRADIANCE1 = /* glsl */ `${LOOKUPS}
void main() {
  float x = floor(gl_FragCoord.x) / 63.0, y = floor(gl_FragCoord.y) / 15.0;
  float muS = x * 1.20000005 - 0.200000003;
  vec3 t = bilinearClamp(vec2(atan(x * 14.7145271 - 0.613105237) * 0.666666687, sqrt(y)));
  gl_FragColor = vec4(t * max(muS, 0.0), 0.0);
}`;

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

/**
 * The ground's irradiance deltaE as the game's in-scattering shader reads it: its sampler is TrilinearWrap, so at row 0
 * (the ground's own r) the bilinear lerp blends the first and the last rows (the wrapped one), done here by hand.
 */
const DELTA_E_AT_GROUND = /* glsl */ `
vec3 deltaEAtGround(sampler2D deltaE, float muS) {
  vec2 size = vec2(textureSize(deltaE, 0));
  vec2 p = vec2((muS + 0.200000003) * 0.833333313, 0.0) * size - 0.5;
  vec2 base = floor(p), fr = p - base;
  vec2 a = mod(base, size), b = mod(base + 1.0, size);
  return (texelFetch(deltaE, ivec2(a), 0).rgb * (1.0 - fr.x) + texelFetch(deltaE, ivec2(b.x, a.y), 0).rgb * fr.x) * (1.0 - fr.y)
    + (texelFetch(deltaE, ivec2(a.x, b.y), 0).rgb * (1.0 - fr.x) + texelFetch(deltaE, ivec2(b), 0).rgb * fr.x) * fr.y;
}
`;

/**
 * One r layer of the source term deltaJ (cs 481245425): at each point, the light scattered in every direction w (16
 * rings by 32 around the sphere) from the previous order and from the ground's reflection, scattered on toward the view.
 */
const INSCATTER_S = /* glsl */ `${LOOKUPS}${DELTA_E_AT_GROUND}
uniform sampler2D deltaE;
uniform sampler3D deltaSR, deltaSM;
uniform float layer;
uniform int first;
void main() {
  float r0, mu0, muS0, nu0, nuT;
  decode(layer, r0, mu0, muS0, nu0, nuT);
  float r = clamp(r0, RG, RT), mu = clamp(mu0, -1.0, 1.0), muS = clamp(muS0, -1.0, 1.0);
  float sinMu = sqrt(1.0 - mu * mu), sinMuS = sqrt(1.0 - muS * muS);
  float nu = clamp(nu0, muS * mu - sinMu * sinMuS, muS * mu + sinMu * sinMuS);
  float sx = sinMu == 0.0 ? 0.0 : (nu - muS * mu) / sinMu;
  vec3 v = vec3(sinMu, 0.0, mu), s = vec3(sx, sqrt(max(0.0, 1.0 - muS * muS - sx * sx)), muS);
  float cthetaMin = -sqrt(1.0 - (RG / r) * (RG / r));
  float h = r - RG;
  vec3 sum = vec3(0.0);
  for (int it = 0; it < 16; it++) {
    float theta = (float(it) + 0.5) * 0.196349546, ct = cos(theta), st = sin(theta);
    float reflectance = 0.0, dground = 0.0;
    vec3 gtransp = vec3(0.0);
    if (ct < cthetaMin) {
      reflectance = GROUND_REFLECTANCE * 0.318309873;
      dground = -r * ct - sqrt(r * r * (ct * ct - 1.0) + RG * RG);
      float muG = -(r * ct + dground) / RG;
      float rEnd = sqrt(dground * dground + (2.0 * dground * muG + RG) * RG);
      gtransp = transmittanceAlong(RG, muG, rEnd, (RG * muG + dground) / rEnd);
    }
    for (int ip = 0; ip < 32; ip++) {
      float phi = (float(ip) + 0.5) * 0.196349546;
      vec3 w = vec3(st * cos(phi), st * sin(phi), ct);
      float dw = st * 0.0385531448;
      float nu1 = dot(s, w), nu2 = dot(v, w);
      vec3 normal = vec3(w.x * dground, w.y * dground, dground * ct + r) / RG;
      vec3 reflected = reflectance * gtransp * deltaEAtGround(deltaE, dot(normal, s));
      float nu1T = (nu1 + 1.0) * 0.5;
      vec3 incoming = fetch4D(deltaSR, r, ct, muS, nu1T);
      if (first != 0) { incoming = incoming * phaseR(nu1) + fetch4D(deltaSM, r, ct, muS, nu1T) * phaseM(nu1); }
      incoming += reflected;
      vec3 scatter = betaR * phaseR(nu2) * exp(-h / hr) + BETA_M_SCA * phaseM(nu2) * exp(-h / HM);
      sum += incoming * dw * scatter;
    }
  }
  gl_FragColor = vec4(sum, 0.0);
}`;

/** The ground's irradiance of the next order (cs -1039766349): the previous order's light over the sky's hemisphere (64 by 16). */
const IRRADIANCE_N = /* glsl */ `${LOOKUPS}
uniform sampler3D deltaSR, deltaSM;
uniform int first;
void main() {
  float x = floor(gl_FragCoord.x), y = floor(gl_FragCoord.y);
  float r = RG + (RT - RG) * (y / 15.0), muS = x / 63.0 * 1.20000005 - 0.200000003;
  vec3 s = vec3(sqrt(max(1.0 - muS * muS, 0.0)), 0.0, muS), sum = vec3(0.0);
  for (int ip = 0; ip < 64; ip++) {
    float phi = (float(ip) + 0.5) * 0.0981747732;
    for (int it = 0; it < 16; it++) {
      float theta = (float(it) + 0.5) * 0.0981747732, st = sin(theta), ct = cos(theta);
      vec3 w = vec3(st * cos(phi), st * sin(phi), ct);
      float nu = dot(s, w), nuT = (nu + 1.0) * 0.5;
      vec3 light = fetch4D(deltaSR, r, ct, muS, nuT);
      if (first != 0) { light = light * phaseR(nu) + fetch4D(deltaSM, r, ct, muS, nuT) * phaseM(nu); }
      sum += light * (ct * st * 0.0096382862);
    }
  }
  gl_FragColor = vec4(sum, 1.0);
}`;

/** One r layer of the next order of in-scattering deltaSR (cs 810402045): deltaJ along the ray, attenuated, 50 steps. */
const INSCATTER_N = /* glsl */ `${LOOKUPS}
uniform sampler3D deltaJ;
uniform float layer;
void main() {
  float r, mu, muS, nu, nuT;
  decode(layer, r, mu, muS, nu, nuT);
  float d = limit(r, mu), dx = d * 0.0199999996, halfDx = d * 0.00999999978;
  vec3 prev = transmittanceAlong(r, mu, r, mu) * fetch4D(deltaJ, r, mu, muS, nuT), sum = vec3(0.0);
  for (int i = 1; i <= 50; i++) {
    float t = float(i) * dx;
    float ri = sqrt((2.0 * r * mu + t) * t + r * r);
    float mui = (t + r * mu) / ri, muSi = (t * nu + muS * r) / ri;
    vec3 current = transmittanceAlong(r, mu, ri, mui) * fetch4D(deltaJ, ri, mui, muSi, nuT);
    sum += halfDx * (current + prev);
    prev = current;
  }
  gl_FragColor = vec4(sum, 0.0);
}`;

/**
 * INFERRED: adding a higher order into the in-scattering table, as Bruneton & Neyret's copyInscatterN does (deltaSR over
 * the Rayleigh phase, blended on top, alpha untouched, because the sky shader applies that phase to the table's rgb). The
 * game's copyInscatterN (cs -1514990823) is a plain copy of one table into another (4 channels, same texel); no listing
 * shows the add or the division, so this is the standard algorithm that copy would sit in.
 */
const ADD_INSCATTER = /* glsl */ `${PRECOMPUTE}
uniform sampler3D deltaSR;
uniform float layer;
void main() {
  float x = floor(gl_FragCoord.x);
  float nu = floor(x / ${SIZE.muS}) / ${(SCATTERING.nu - 1).toFixed(1)} * 2.0 - 1.0;
  vec3 ray = texelFetch(deltaSR, ivec3(int(x), int(floor(gl_FragCoord.y)), int(layer)), 0).rgb;
  gl_FragColor = vec4(ray / phaseR(nu), 0.0);
}`;

/** The sky (the game's sky_atmospheric_scattering_rendering pixel shader, shbc 30578652), behind everything. */
const SKY_VERTEX = /* glsl */ `
varying vec3 vDirection;
uniform mat4 inverseProjection, cameraWorld;
void main() {
  vec4 v = inverseProjection * vec4(position.xy, 1.0, 1.0);
  vDirection = (cameraWorld * vec4(v.xyz / v.w, 0.0)).xyz;
  gl_Position = vec4(position.xy, 1.0, 1.0);
}`;

const SKY = /* glsl */ `${COMMON}
varying vec3 vDirection;
uniform sampler2D transmittance;
uniform sampler3D scattering;
uniform vec3 sun, sunColor, rayleighMul, rayleighAdd, mieMul, mieAdd;
uniform float cameraZ, sunDiskSize, aerosol, cameraHeight, rayleighStrength, mieStrength;
uniform float rayleighMulStrength, rayleighAddStrength, mieMulStrength, mieAddStrength, exposure;
void main() {
  vec3 g = normalize(vDirection);
  vec3 d = vec3(g.x, -g.z, g.y);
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

/** A fullscreen pass of `fragmentShader`, drawn into a target (one layer of a 3D one); `add` blends it onto what is there. */
function fullscreenPass(THREE: Three, renderer: SkyRenderer, fragmentShader: string, uniforms: Uniforms, add = false) {
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader, uniforms, depthTest: false, depthWrite: false,
    ...(add ? { blending: THREE.CustomBlending, blendEquation: THREE.AddEquation, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor, blendSrcAlpha: THREE.OneFactor, blendDstAlpha: THREE.OneFactor } : {}),
  });
  const scene = new THREE.Scene();
  const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  scene.add(quad);
  const camera = new THREE.Camera();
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
 * The two tables the sky draws with, built on the GPU in the order the game's precompute builds them (one pass per r
 * layer for the 3D tables): the transmittance; the ground's irradiance deltaE and the first order of in-scattering
 * (deltaSR, deltaSM) into the table; then, per higher order, deltaJ (cs 481245425), the next deltaE (cs -1039766349) and
 * deltaSR (cs 810402045), added into the table. Run order, INFERRED from the Bruneton & Neyret 2008 structure and the
 * exe's state machine (steps 0..10, skipping 3 and 8, which are taken to be the two copyIrradiance steps, cs 621242070:
 * that accumulated irradiance table is not read by the sky shader, nor by any other pass, so it is not built).
 * Every intermediate target is released on return.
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
  // The intermediates are full floats read by texel (no filtering), and gone when the tables are built
  const deltaE = named(new THREE.WebGLRenderTarget(64, 16, { type: THREE.FloatType, depthBuffer: false, ...nearest }), 'deltaE');
  const deltaSR = table(THREE.FloatType, 'deltaSR', nearest), deltaSM = table(THREE.FloatType, 'deltaSM', nearest), deltaJ = table(THREE.FloatType, 'deltaJ', nearest);
  const passes: { dispose: () => void }[] = [];
  const make = (shader: string, uniforms: Uniforms, add = false) => {
    const made = fullscreenPass(THREE, renderer, shader, { ...physics, ...uniforms }, add);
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
    make(IRRADIANCE1, { transmittance: t }).run(deltaE);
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
    const order = { value: 1 };
    const source = make(INSCATTER_S, { transmittance: t, deltaE: { value: deltaE.texture }, deltaSR: { value: deltaSR.texture }, deltaSM: { value: deltaSM.texture }, layer: { value: 0 }, first: order });
    const irradiance = make(IRRADIANCE_N, { transmittance: t, deltaSR: { value: deltaSR.texture }, deltaSM: { value: deltaSM.texture }, first: order });
    const next = make(INSCATTER_N, { transmittance: t, deltaJ: { value: deltaJ.texture }, layer: { value: 0 } });
    const add = make(ADD_INSCATTER, { deltaSR: { value: deltaSR.texture }, layer: { value: 0 } }, true);
    for (let counter = 0; counter < MULTIPLE_SCATTERING_ORDERS; counter++) {
      // isFirstIteration: the first pass reads the first order (deltaSR, deltaSM) without their phases
      order.value = counter === 0 ? 1 : 0;
      layers(source, deltaJ);
      irradiance.run(deltaE);
      layers(next, deltaSR);
      layers(add, scattering);
    }
  } catch (error) {
    transmittance.dispose();
    scattering.dispose();
    throw error;
  } finally {
    for (const made of passes) made.dispose();
    for (const target of [exact, deltaE, deltaSR, deltaSM, deltaJ]) target.dispose();
  }
  return { transmittance, scattering, dispose: () => { transmittance.dispose(); scattering.dispose(); } };
}

/**
 * The game's sky as a mesh drawn behind everything (put it in the scene): its tables built on `renderer`. `floor` is the
 * height (scene units, meters) the court's file is lowered by, so the camera's height is the file's. Release with dispose.
 */
export function gameSkyMesh(THREE: Three, renderer: SkyRenderer, settings: GameSkySettings, floor = 0) {
  const tables = buildSkyTables(THREE, renderer, settings);
  const v3 = (c: readonly number[]) => new THREE.Vector3(c[0], c[1], c[2]);
  const material = new THREE.ShaderMaterial({
    vertexShader: SKY_VERTEX, fragmentShader: SKY, depthTest: false, depthWrite: false,
    uniforms: {
      transmittance: { value: tables.transmittance.texture as Texture }, scattering: { value: tables.scattering.texture as Texture },
      inverseProjection: { value: new THREE.Matrix4() }, cameraWorld: { value: new THREE.Matrix4() }, cameraZ: { value: 0 },
      sun: { value: v3(settings.sun) }, sunColor: { value: v3(settings.sunColor) }, sunDiskSize: { value: settings.sunDiskSize },
      aerosol: { value: settings.aerosolDensity }, cameraHeight: { value: settings.cameraHeight },
      rayleighStrength: { value: settings.rayleighStrength }, mieStrength: { value: MIE_STRENGTH }, exposure: { value: SKY_EXPOSURE },
      rayleighMul: { value: v3(settings.rayleigh.mul) }, rayleighMulStrength: { value: settings.rayleigh.mulStrength },
      rayleighAdd: { value: v3(settings.rayleigh.add) }, rayleighAddStrength: { value: settings.rayleigh.addStrength },
      mieMul: { value: v3(settings.mie.mul) }, mieMulStrength: { value: settings.mie.mulStrength },
      mieAdd: { value: v3(settings.mie.add) }, mieAddStrength: { value: settings.mie.addStrength },
    },
  });
  const mesh = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  mesh.name = 'game-sky';
  mesh.frustumCulled = false;
  mesh.renderOrder = -1000;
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

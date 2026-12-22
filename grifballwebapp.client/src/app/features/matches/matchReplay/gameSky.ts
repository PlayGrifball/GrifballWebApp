/**
 * Halo Infinite's own sky, as its Dynamic World State draws it: a port of the game's sky_atmospheric_scattering_rendering
 * pixel shader (a Bruneton & Neyret atmosphere) over the two lookup tables its sky_atmospheric_scattering_precompute
 * compute shaders build at load time (transmittance, and the first order of in-scattering), built here the same way on the
 * GPU. The court's file carries what it draws with (scene.extras.environment): the level's dws (its sun, sky and
 * atmosphere, read from its dwsg tag) and the map's mapLighting (its Light & Atmosphere settings).
 *
 * Exact, read from the game's shaders: the formulas below and their constants (the tables' sizes and coordinates, the
 * phases, the sun's disc and glare, the observer's radius). What the game's native code decides instead (the sun's
 * direction from the map's yaw and pitch, the tables' physical parameters, the exposure) is not in its files: those values
 * are marked INFERRED or FITTED (matched to the game's own pictures of a court) where they are set, until that code is
 * traced.
 */
type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Vector3 = InstanceType<Three['Vector3']>;

/** What building the tables needs of the renderer: WebGL's own. */
export interface SkyRenderer {
  setRenderTarget(target: unknown, activeCubeFace?: number, activeMipmapLevel?: number): void;
  getRenderTarget(): unknown;
  render(scene: InstanceType<Three['Object3D']>, camera: InstanceType<Three['Camera']>): void;
}

/** The tables' sizes: the game's (its sky shader's coordinate constants are made for these). */
export const TRANSMITTANCE_SIZE = [256, 64] as const;
export const SCATTERING = { r: 32, mu: 128, muS: 32, nu: 8 } as const;

/** INFERRED (the host code sets these; Bruneton & Neyret's Earth): ground, top and limit radii, scale heights, betas. */
export const ATMOSPHERE = { rg: 6360000, rt: 6420000, rl: 6421000, hr: 8000, hm: 1200, betaR: [5.8e-6, 1.35e-5, 3.31e-5] as const } as const;
/** FITTED to the game's pictures: the Mie scattering coefficient, the Mie strength and the exposure of the sky. */
export const MIE_BETA = 4e-7;
export const MIE_STRENGTH = 30;
export const SKY_EXPOSURE = 3.6;
/** INFERRED: the sun stands opposite the map's Sun Direction yaw (it matches the sun in the game's picture of a court). */
export const SUN_AZIMUTH_OFFSET = 180;

/** The game sky's settings, from the court's environment; null when the file carries no dws. */
export interface GameSkySettings {
  /** Toward the sun, in the game's axes (x forward, y left, z up). */
  sun: [number, number, number];
  sunDiskSize: number;
  aerosolDensity: number;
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
const float RG = ${ATMOSPHERE.rg.toFixed(1)}, RT = ${ATMOSPHERE.rt.toFixed(1)}, RL = ${ATMOSPHERE.rl.toFixed(1)};
const float HR = ${ATMOSPHERE.hr.toFixed(1)}, HM = ${ATMOSPHERE.hm.toFixed(1)};
const vec3 BETA_R = vec3(${ATMOSPHERE.betaR.map(v => v.toExponential()).join(', ')});
const float BETA_M = ${MIE_BETA.toExponential()};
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

/** The transmittance table (the precompute's transmittance shader): the optical depths of Rayleigh and Mie to the top. */
const TRANSMITTANCE = /* glsl */ `${COMMON}
uniform vec2 size;
float opticalDepth(float H, float r, float mu) {
  float d = limit(r, mu), dx = d / 500.0, prev = exp(-(r - RG) / H), s = 0.0;
  for (int i = 1; i <= 500; i++) {
    float xi = float(i) * dx;
    float ri = sqrt(xi * xi + 2.0 * r * mu * xi + r * r);
    float yi = exp(-(ri - RG) / H);
    s += (yi + prev) * (d * 0.001);
    prev = yi;
  }
  return mu < -sqrt(1.0 - (RG / r) * (RG / r)) ? 1e9 : s;
}
void main() {
  vec2 cell = floor(gl_FragCoord.xy) / size;
  float r = RG + cell.y * cell.y * (RT - RG);
  float mu = tan(cell.x * 1.5) * 0.081552 - 0.15;
  vec3 depth = BETA_R * opticalDepth(HR, r, mu) + vec3(BETA_M / 0.9) * opticalDepth(HM, r, mu);
  gl_FragColor = vec4(exp(-depth), 1.0);
}`;

/** One r layer of the in-scattering table (the precompute's inscatter1 and copyInscatter1 shaders, single scattering). */
const SCATTERING_LAYER = /* glsl */ `${COMMON}
uniform sampler2D transmittance;
uniform float layer;
vec3 T(float r, float mu, bool negative) {
  float u = atan(((negative ? 0.15 - mu : mu + 0.15)) * 12.262105) * 0.666667;
  float v = sqrt((r - RG) / (RT - RG));
  return texture2D(transmittance, vec2(u, v)).rgb;
}
vec3 transmittanceAlong(float r, float mu, float r1, float mu1) {
  vec3 t = mu > 0.0 ? T(r, mu, false) / T(r1, mu1, false) : T(r1, mu1, true) / T(r, mu, true);
  return min(t, vec3(1.0));
}
void main() {
  float x = floor(gl_FragCoord.x), y = floor(gl_FragCoord.y);
  float dr = layer / ${(SCATTERING.r - 1).toFixed(1)};
  float r = sqrt(RG * RG + dr * dr * (RT * RT - RG * RG)) + (layer == 0.0 ? 0.01 : (layer == ${(SCATTERING.r - 1).toFixed(1)} ? -0.001 : 0.0));
  float rho = sqrt(r * r - RG * RG), H = sqrt(RT * RT - RG * RG), halfMu = ${(SCATTERING.mu * 0.5).toFixed(1)};
  float mu;
  if (y < halfMu) {
    float d = min(max(r - RG, (1.0 - y / (halfMu - 1.0)) * rho), rho * 0.999);
    mu = min((-r * r - d * d + RG * RG) / (2.0 * r * d), -sqrt(1.0 - (RG / r) * (RG / r)) - 0.001);
  } else {
    float dmax = H + rho;
    float d = min(max(RT - r, (y - halfMu) / (halfMu - 1.0) * dmax), dmax * 0.999);
    mu = (-r * r - d * d + RT * RT) / (2.0 * r * d);
  }
  float nuIndex = floor(x / ${SCATTERING.muS.toFixed(1)}), muSIndex = x - ${SCATTERING.muS.toFixed(1)} * nuIndex;
  float muS = tan((muSIndex / ${(SCATTERING.muS - 1).toFixed(1)}) * 2.2 - 0.814) * 0.186929;
  float nu = nuIndex / ${(SCATTERING.nu - 1).toFixed(1)} * 2.0 - 1.0;
  float d = limit(r, mu), dx = d / 50.0, halfDx = d * 0.01;
  vec3 rayPrev = vec3(0.0), miePrev = vec3(0.0), ray = vec3(0.0), mie = vec3(0.0);
  for (int i = 0; i <= 50; i++) {
    float t = float(i) * dx;
    float riRaw = sqrt(r * r + t * t + 2.0 * r * mu * t);
    float muSi = (nu * t + muS * r) / riRaw;
    float ri = max(RG, riRaw);
    vec3 rayI = vec3(0.0), mieI = vec3(0.0);
    if (muSi >= -sqrt(1.0 - (RG / ri) * (RG / ri))) {
      vec3 ti = transmittanceAlong(r, mu, riRaw, (r * mu + t) / riRaw) * T(ri, muSi, false);
      rayI = exp(-(ri - RG) / HR) * ti;
      mieI = exp(-(ri - RG) / HM) * ti;
    }
    if (i > 0) { ray += (rayPrev + rayI) * halfDx; mie += (miePrev + mieI) * halfDx; }
    rayPrev = rayI; miePrev = mieI;
  }
  gl_FragColor = vec4(ray * BETA_R, mie.r * BETA_M);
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

/** Draws a fullscreen pass of `material` into `target` (one layer of a 3D target). */
function pass(THREE: Three, renderer: SkyRenderer, material: InstanceType<Three['ShaderMaterial']>, target: unknown, layer = 0) {
  const scene = new THREE.Scene();
  const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  scene.add(quad);
  const before = renderer.getRenderTarget();
  renderer.setRenderTarget(target, layer);
  renderer.render(scene, new THREE.Camera());
  renderer.setRenderTarget(before);
  quad.geometry.dispose();
}

/** The two tables, built on the GPU as the game builds them at load time. */
export function buildSkyTables(THREE: Three, renderer: SkyRenderer) {
  const [tw, th] = TRANSMITTANCE_SIZE;
  const transmittance = new THREE.WebGLRenderTarget(tw, th, { type: THREE.HalfFloatType, depthBuffer: false });
  transmittance.texture.minFilter = transmittance.texture.magFilter = THREE.LinearFilter;
  const tMaterial = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: TRANSMITTANCE, uniforms: { size: { value: new THREE.Vector2(tw, th) } } });
  pass(THREE, renderer, tMaterial, transmittance);
  tMaterial.dispose();
  const scattering = new THREE.WebGL3DRenderTarget(SCATTERING.muS * SCATTERING.nu, SCATTERING.mu, SCATTERING.r, { type: THREE.HalfFloatType, depthBuffer: false });
  scattering.texture.minFilter = scattering.texture.magFilter = THREE.LinearFilter;
  scattering.texture.wrapS = scattering.texture.wrapT = scattering.texture.wrapR = THREE.RepeatWrapping;
  const sMaterial = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: SCATTERING_LAYER, uniforms: { transmittance: { value: transmittance.texture }, layer: { value: 0 } } });
  for (let layer = 0; layer < SCATTERING.r; layer++) {
    sMaterial.uniforms['layer'].value = layer;
    pass(THREE, renderer, sMaterial, scattering, layer);
  }
  sMaterial.dispose();
  return { transmittance, scattering, dispose: () => { transmittance.dispose(); scattering.dispose(); } };
}

/**
 * The game's sky as a mesh drawn behind everything (put it in the scene): its tables built on `renderer`. `floor` is the
 * height (scene units, meters) the court's file is lowered by, so the camera's height is the file's. Release with dispose.
 */
export function gameSkyMesh(THREE: Three, renderer: SkyRenderer, settings: GameSkySettings, floor = 0) {
  const tables = buildSkyTables(THREE, renderer);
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

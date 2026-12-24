/**
 * The energy sword blade. Its game shader is not a glTF material, so the render service carries the blade's textures and
 * values in the PLAYGRIFBALL_energy_sword material extension, and this draws it with the same formula as the renders:
 * two flowmapped energy layers and the blade's edges looked up in its palette, glowing, alpha blended, flowing in time.
 * glTF holds the blade's UVs in the game's own orientation, so the shader uses them as they are.
 */
import type { AppLog } from '@core/telemetry/appLog';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;

export const ENERGY_SWORD_EXTENSION = 'PLAYGRIFBALL_energy_sword';
/** The game scales the blade's glow by its camera exposure, which no material holds: chosen against in-game screenshots. */
export const BLADE_EXPOSURE = 0.1;
/**
 * The game scales the blade's alpha (and glow) by a day and night factor, from noonExposureMult (1) in bright scenes to
 * midnightExposureMult (0.4) in dark ones, set live from the scene's exposure: chosen against in-game screenshots.
 */
export const BLADE_DAY_NIGHT = 0.6;
/** What a blade is drawn into: the seconds it has flowed for, and the camera's exposure (2 to its stops) of a frame in the game's own light, null for any other. */
export interface BladeView { seconds: number, exposure: number | null }
/**
 * EXACT (the blade's pixel shader, bytecode -1195940758): how much of its glow and its alpha a blade keeps at an exposure,
 * from noonExposureMult at noonExposure to midnightExposureMult at midnightExposure, by saturate((exposure - 0.5) * 2 / 3)
 * * 2.25 - 1. A blade without the two (the hilt's core) keeps all.
 */
export function bladeDayNight(values: Record<string, unknown>, exposure: number): number {
  const noon = num(values, 'noon_exposure'), midnight = num(values, 'midnight_exposure'), bright = num(values, 'noon_exposure_mult', 1);
  if (noon === midnight) return bright;
  const measured = Math.min(Math.max((exposure - 0.5) * 2 / 3, 0), 1) * 2.25 - 1;
  const share = Math.min(Math.max((measured - noon) / (midnight - noon), 0), 1);
  return bright + (num(values, 'midnight_exposure_mult', 1) - bright) * share;
}

/** Sword_Fade_Control of a lit sword (the game drives it from 1, out, to 0 as the sword turns on). */
const LIT = 0;

const SLOTS = ['AlphaMap', 'EnergyLayer1', 'EnergyLayer2', 'Flowmap', 'FlowmapOffset', 'Palette', 'RevealGradient', 'UvDistort'] as const;
type Slot = (typeof SLOTS)[number];

/** The extension as the render service writes it: texture indices by slot, and Ekur's decoded shader values. */
export interface EnergySwordExtension {
  textures: Partial<Record<Slot, number>>;
  values: Record<string, number | boolean | number[]>;
}

const num = (v: Record<string, unknown>, key: string, fallback = 0): number => (typeof v[key] === 'number' ? (v[key] as number) : fallback);
const extensionOf = (material: InstanceType<Three['Material']>) => (material.userData?.['gltfExtensions'] as Record<string, EnergySwordExtension> | undefined)?.[ENERGY_SWORD_EXTENSION];
const valuesOf = (material: InstanceType<Three['Material']>): Record<string, unknown> => extensionOf(material)?.values ?? {};
const vec4 = (v: Record<string, unknown>, key: string): [number, number, number, number] => {
  const x = v[key];
  return Array.isArray(x) && x.length === 4 ? [x[0], x[1], x[2], x[3]] : [1, 1, 0, 0];
};
const vec3 = (v: Record<string, unknown>, key: string, fallback: [number, number, number]): [number, number, number] => {
  const x = v[key];
  return Array.isArray(x) && x.length === 3 ? [x[0], x[1], x[2]] : fallback;
};

export const bladeVertexShader = /* glsl */ `
varying vec2 vUv;
void main() {
  vUv = uv;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`;

export const bladeFragmentShader = /* glsl */ `
uniform sampler2D uvDistortMap, energyMap1, energyMap2, flowMap, flowOffsetMap, alphaMap, revealMap, paletteMap;
uniform vec4 uvDistortTransform, energyTransform1, energyTransform2, flowTransform, flowOffsetTransform, alphaTransform, revealTransform, paletteTransform;
uniform float time, uvDistortSpeed, energyDist1, energySpeed1, energyPower1, energyDist2, energySpeed2, energyPower2;
uniform float flowSpeed, flowStrength, offsetStrength, alphaDistStrength, edgeIntensity, baseIntensity, masterEdgesIntensity;
uniform float revealIntensity, fade, emissive, alphaMultiplier, paletteV;
uniform bool flipFlowV, flipAlphaV;
uniform vec3 paletteHue, revealColor;
varying vec2 vUv;

vec4 tex(sampler2D map, vec2 uv, vec4 transform) { return texture2D(map, uv * transform.xy + transform.zw); }

float energy(sampler2D map, vec2 uv, vec2 flow, float p0, float p1, float blend, vec4 transform, float power) {
  float a = tex(map, uv + flow * p0, transform).x;
  float b = tex(map, uv + flow * p1, transform).x;
  return pow(max(mix(a, b, blend), 0.0), power);
}

void main() {
  vec2 uv = vUv;
  vec2 d = tex(uvDistortMap, uv + uvDistortSpeed * time, uvDistortTransform).xy * 2.0;
  vec2 dist = uv - 1.0 + d;

  float cycle = flowSpeed * time;
  float p0 = fract(cycle), p1 = fract(cycle + 0.5), blend = abs(2.0 * p0 - 1.0);
  vec2 f = tex(flowMap, vec2(uv.x, flipFlowV ? 1.0 - uv.y : uv.y), flowTransform).xy;
  float o = offsetStrength * tex(flowOffsetMap, uv, flowOffsetTransform).x;
  vec2 flow = vec2(1.0 - f.x + o, f.y + o) * flowStrength;

  vec2 alphaUv = vec2(uv.x, flipAlphaV ? 1.0 - uv.y : uv.y);
  vec4 a = tex(alphaMap, alphaUv + alphaDistStrength * dist, alphaTransform);
  float rimUndistorted = tex(alphaMap, alphaUv, alphaTransform).x;

  float rev = clamp(a.w - fade, 0.0, 1.0);
  float at = uv.x + 0.5 + rev - clamp((fade + 1.0) * 0.5, 0.0, 1.0);
  vec4 g = tex(revealMap, vec2(at), revealTransform);

  vec2 uv1 = uv + energyDist1 * dist + energySpeed1 * time;
  vec2 uv2 = uv + energyDist2 * dist + energySpeed2 * time;
  float e1 = energy(energyMap1, uv1, flow, p0, p1, blend, energyTransform1, energyPower1);
  float e2 = energy(energyMap2, uv2, flow, p0, p1, blend, energyTransform2, energyPower2);
  float edge = edgeIntensity * a.x;
  float body = baseIntensity * a.z;
  float level = masterEdgesIntensity * rimUndistorted + edge * e1 + body * e2;

  float r4 = pow(g.x + g.z, 4.0) * a.y;
  float revEdge = r4 * rev * revealIntensity;
  vec3 color = tex(paletteMap, vec2(clamp(level * 0.5, 0.0, 1.0), paletteV), paletteTransform).rgb * paletteHue + revEdge * revealColor;
  float alpha = clamp((r4 + rev) * g.y * (body + edge + revEdge), 0.0, 1.0) * alphaMultiplier;

  gl_FragColor = vec4(color * emissive, clamp(alpha, 0.0, 1.0));
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}`;

/** The blade's uniforms from its extension and its loaded textures (by slot). */
export const bladeUniforms = (THREE: Three, ext: EnergySwordExtension, maps: Record<Slot, Texture>) => {
  const v = ext.values as Record<string, unknown>;
  const u = <T>(value: T) => ({ value });
  const exposure = BLADE_EXPOSURE;
  return {
    time: u(0),
    uvDistortMap: u(maps.UvDistort), energyMap1: u(maps.EnergyLayer1), energyMap2: u(maps.EnergyLayer2), flowMap: u(maps.Flowmap),
    flowOffsetMap: u(maps.FlowmapOffset), alphaMap: u(maps.AlphaMap), revealMap: u(maps.RevealGradient), paletteMap: u(maps.Palette),
    uvDistortTransform: u(new THREE.Vector4(...vec4(v, 'uv_distort_transform'))),
    energyTransform1: u(new THREE.Vector4(...vec4(v, 'tex_01_transform'))),
    energyTransform2: u(new THREE.Vector4(...vec4(v, 'tex_02_transform'))),
    flowTransform: u(new THREE.Vector4(...vec4(v, 'flowmap_transform'))),
    flowOffsetTransform: u(new THREE.Vector4(...vec4(v, 'flowmap_offset_transform'))),
    alphaTransform: u(new THREE.Vector4(...vec4(v, 'tex_alpha_transform'))),
    revealTransform: u(new THREE.Vector4(...vec4(v, 'reveal_edge_gradient_transform'))),
    paletteTransform: u(new THREE.Vector4(...vec4(v, 'palette_transform'))),
    uvDistortSpeed: u(num(v, 'uv_distort_speed')),
    energyDist1: u(num(v, 'tex_01_uv_dist')), energySpeed1: u(num(v, 'tex_01_uv_speed')), energyPower1: u(num(v, 'tex_01_power', 1)),
    energyDist2: u(num(v, 'tex_02_uv_dist')), energySpeed2: u(num(v, 'tex_02_uv_speed')), energyPower2: u(num(v, 'tex_02_power', 1)),
    flowSpeed: u(num(v, 'flowmap_speed')), flowStrength: u(num(v, 'flowmap_strength')), offsetStrength: u(num(v, 'offsetmap_strength')),
    alphaDistStrength: u(num(v, 'alpha_dist_strength')),
    edgeIntensity: u(num(v, 'edge_intensity')), baseIntensity: u(num(v, 'base_intensity')),
    masterEdgesIntensity: u(num(v, 'master_edges_intensity')), revealIntensity: u(num(v, 'reveal_edge_intensity')),
    fade: u(num(v, 'sword_idle_override') + LIT),
    emissive: u(num(v, 'emissive_strength') * exposure),
    alphaMultiplier: u(num(v, 'alpha_multiplier', 1) * BLADE_DAY_NIGHT),
    paletteV: u(num(v, 'palette_v_coord')),
    paletteHue: u(new THREE.Vector3(...vec3(v, 'palette_hue', [1, 1, 1]))),
    revealColor: u(new THREE.Vector3(...vec3(v, 'reveal_edge_grad_color', [0, 0, 0]))),
    flipFlowV: u(v['flip_flow_v'] === true),
    flipAlphaV: u(v['flip_alpha_v'] === true),
  };
};

/** The blade's material: see-through, double-sided, drawn after the opaque armor without writing depth. */
export const bladeMaterial = (THREE: Three, ext: EnergySwordExtension, maps: Record<Slot, Texture>) =>
  new THREE.ShaderMaterial({
    name: 'energy sword blade',
    uniforms: bladeUniforms(THREE, ext, maps),
    vertexShader: bladeVertexShader,
    fragmentShader: bladeFragmentShader,
    transparent: true,
    depthWrite: false,
    side: THREE.DoubleSide,
    toneMapped: true,
  });

/**
 * What lights each blade of a mesh by `view`, each time it is drawn. Out here, not where the blades are made: a function
 * made there keeps all that was at hand there for as long as the mesh lives, the model's whole file with it.
 */
const lightEach = (blades: { uniforms: Record<string, { value: unknown }>, values: Record<string, unknown> }[], view: () => BladeView) => () => {
  const { seconds, exposure } = view();
  for (const { uniforms, values } of blades) {
    const kept = exposure === null ? BLADE_DAY_NIGHT : bladeDayNight(values, exposure);
    uniforms['time'].value = seconds;
    uniforms['emissive'].value = num(values, 'emissive_strength') * (exposure === null ? BLADE_EXPOSURE : kept);
    uniforms['alphaMultiplier'].value = num(values, 'alpha_multiplier', 1) * kept;
  }
};

/**
 * Draws every blade in the model with its shader: each material carrying the extension (and all its textures) is
 * replaced. Returns the blade materials, whose time the caller advances each frame, unless it gives a `view`: asked each
 * time a blade is drawn, it tells what into. In a frame of the game's own light the blade is as strong as its material
 * says (the game multiplies it by the camera's exposure, which that frame takes whole, later); else at BLADE_EXPOSURE.
 * A blade missing a texture, or whose textures fail to load, keeps its plain fallback glow.
 */
export const applyEnergySwords = async (
  THREE: Three,
  root: InstanceType<Three['Object3D']>,
  loadTexture: (index: number) => Promise<Texture>,
  log: Pick<AppLog, 'warn'>,
  view?: () => BladeView,
): Promise<InstanceType<Three['ShaderMaterial']>[]> => {
  const meshes: InstanceType<Three['Mesh']>[] = [];
  root.traverse(o => { if (o instanceof THREE.Mesh) meshes.push(o); });
  const made = new Map<unknown, InstanceType<Three['ShaderMaterial']> | null>();
  for (const mesh of meshes) {
    const materials = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
    const replaced = await Promise.all(materials.map(async m => {
      const ext = extensionOf(m);
      if (!ext) return m;
      if (!made.has(m)) made.set(m, await build(ext));
      return made.get(m) ?? m;
    }));
    mesh.material = Array.isArray(mesh.material) ? replaced : replaced[0];
    const drawn = replaced.flatMap((m, i) => (m === materials[i] ? [] : [{ uniforms: (m as InstanceType<Three['ShaderMaterial']>).uniforms, values: valuesOf(materials[i]) }]));
    if (view && drawn.length > 0) mesh.onBeforeRender = lightEach(drawn, view);
  }
  return [...made.values()].filter((m): m is InstanceType<Three['ShaderMaterial']> => m !== null);

  async function build(ext: EnergySwordExtension) {
    if (SLOTS.some(slot => ext.textures[slot] === undefined)) return null;
    let loaded: Texture[];
    try {
      loaded = await Promise.all(SLOTS.map(slot => loadTexture(ext.textures[slot]!)));
    } catch (error) {
      // The rest of the model still shows: this blade keeps its fallback glow
      log.warn('The energy sword blade\'s textures did not load', error);
      return null;
    }
    const maps = Object.fromEntries(SLOTS.map((slot, i) => [slot, loaded[i]])) as Record<Slot, Texture>;
    // The palette is color; the rest are masks and flow data
    for (const slot of SLOTS) maps[slot].colorSpace = slot === 'Palette' ? THREE.SRGBColorSpace : THREE.NoColorSpace;
    return bladeMaterial(THREE, ext, maps);
  }
};

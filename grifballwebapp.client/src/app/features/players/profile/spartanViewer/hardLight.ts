/**
 * A Forerunner light bridge's hard light, drawn as the game draws it. The render service carries each panel's in the
 * PLAYGRIFBALL_hard_light material extension (its shader's fields, its six pictures, its two UV sets and the object's
 * scales per face); without it a panel is one flat see-through color. A port of the forward pass of the game's hard light
 * shader (1814234000), read from its bytecode: a pill-shaped frame from the panel's second UV set, a glyph pattern and
 * circuits tiled over its first, two scrolling energy layers warped by a distortion picture, a pulse that runs along the
 * panel and the reveal a bridge turns on with; the circuits and the energy sit behind the surface by parallax. The values
 * the shader computes are named after the bytecode's (%n) where the port could be mistaken.
 */
import type { AppLog } from '@core/telemetry/appLog';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;

export const HARD_LIGHT_EXTENSION = 'PLAYGRIFBALL_hard_light';
export const HARD_LIGHT_SLOTS = ['pattern', 'circuits', 'energy', 'uvd', 'edgeNoise', 'border'] as const;
export const LIGHT_BEAM_SLOTS = ['diffuse1', 'diffuse2', 'mask', 'alpha', 'uvd'] as const;
type Slot = typeof HARD_LIGHT_SLOTS[number] | typeof LIGHT_BEAM_SLOTS[number];
/**
 * Exact: the pictures the game samples through the sRGB curve (their bitmap tags' curve is sRGB, 5; the file holds
 * their bytes as the tags do), so the shader works on their linear values: the panel's glyph pattern (890554770 on a court's bridge),
 * circuits (332873256), energy and border (both 1114614664) and edge noise (-759506727); the beam's first picture and
 * mask (both 993940822) and its alpha picture (2085518271). The two distortion pictures (1720352415, 1249284225) and
 * the beam's second picture (961922425) are linear (curve 3): read as they are.
 */
export const HARD_LIGHT_SRGB_SLOTS: ReadonlySet<string> = new Set(['pattern', 'circuits', 'energy', 'edgeNoise', 'border', 'diffuse1', 'mask', 'alpha']);
/**
 * The side, in pixels, of the game's stand-in for a picture a material has none of (993940822): one gray, but for its
 * last pixel, which is black in the game's own file. A court's beam has it for its first picture and its mask, and drew
 * that pixel as a dark streak two or three meters long that ran along every wall, once in five seconds. INFERRED, not
 * read: that it is only a gray to the game. By the shader the streak would show there too, but none of the twelve blue
 * walls in the game's pictures of Sigma Stadium has it, nor do players know it. So the gray alone is read of it.
 */
export const STAND_IN_SIDE = 16;
/** A field's size: a number, or a vector of 2, 3 or 4. */
type FieldSize = 1 | 2 | 3 | 4;

/** The extension as the render service writes it (blender/hardlight.py add_hard_lights): a panel's hard light, or the
 *  light beam the game adds over it. */
export interface HardLightExtension {
  shader?: 'hardLight' | 'lightBeam';
  texCoord: number;
  texCoord1: number;
  scaleTexCoord: number;
  values: Record<string, number[]>;
  textures: Partial<Record<Slot, number>>;
}

/** The shader's fields, each as a uniform of its size. */
export const HARD_LIGHT_FIELDS: Record<string, FieldSize> = {
  Edge_Lerp_Mult: 1, Density_Mult: 1, Reveal_Pattern_Lead: 1, Pattern_Tex_Mult: 1, Pattern_transform: 4,
  Color_Emissive: 3, Emissive_Mult: 1, Circuits_Tex_Mult: 1, Circuits_Tile: 2, Circuits_transform: 4,
  Density_Add: 1, Energy_1_Scroll: 2, Energy_1_Tile: 2, Energy_transform: 4, UVD_Tile: 2, Energy_2_Scroll: 2,
  Energy_2_Tile: 2, UVD_transform: 4, Energy_UVD_Mult: 1, Energy_Mult: 1, UVD_Scroll: 2, Pulse_UVD_Mult: 1,
  Reveal_TValue: 1, Pulse_Time_Mult: 1, Reveal_Softness: 1, Pulse_Tile_Mult: 1, Pulse_Pow: 1, Pulse_Mult: 1,
  LongEdge_Steepness: 1, LongEdge_Offset: 1, ShortEdge_Steepness: 1, ShortEdge_Offset: 1, Color_Pulse: 3,
  Reveal_Edge_Pow: 1, Reveal_Edge_Mult: 1, Reveal_UVD_Mult: 1, Circuit_Parallax: 1, Pattern_Tile: 2,
  Energy_Parallax: 1, EdgeNoise_transform: 4, EdgeNoise_Scroll: 2, EdgeNoise_Tile: 2, EdgeNoise_Pow: 1,
  EdgeNoise_Mult: 1, LongEdge_Offset_02: 1, Border_transform: 4, Border_Tex_Pow: 1, Border_Tex_Mult: 1, Global_Opacity: 1,
};

/** The light beam's fields; its flags (whole numbers in the game) are floats here, 0 or 1. */
export const LIGHT_BEAM_FIELDS: Record<string, FieldSize> = {
  diffuse_texture1_transform: 4, diffuse_texture1_tint: 3, diffuse_texture1_intensity: 1,
  diffuse_texture2_transform: 4, diffuse_texture2_tint: 3, diffuse_texture2_intensity: 1,
  mask_texture_transform: 4, mask_texture_bias: 1, alpha_map_transform: 4, use_alpha_map_red: 1,
  keep_diffuse_textures_alphas: 1, alpha_multiplier: 1, fresnel_intensity: 1, fresnel_power: 1, fresnel_inv: 1,
  map_slide_u: 1, map_slide_v: 1, map_scale_u: 1, map_scale_v: 1, map_random_offset: 1, map_random_seed: 1,
  uv_distortion_map_transform: 4, uv_distortion_map_slide_u: 1, uv_distortion_map_slide_v: 1,
  basemap_uv_distortion_strength: 1, alpha_map_uv_distortion_strength: 1, mask_texture_uv_distortion_strength: 1, time_multiplier: 1,
};

const GLSL_TYPE = { 1: 'float', 2: 'vec2', 3: 'vec3', 4: 'vec4' } as const;
/**
 * The game's shaders give their color before the camera's exposure, which the game multiplies it by (cbPerViewConstants
 * row 37): HDR light, the beam's tints up to 100. The theater has no such exposure, so the light bridges take this one,
 * matched to the game's pictures of a court (the frame's pale cyan, the panel's blue).
 */
export const HARD_LIGHT_EXPOSURE = 0.5;
/** A UV set's attribute, as three.js names them. */
const ATTRIBUTE = ['uv', 'uv1', 'uv2', 'uv3'];

export const hardLightVertex = /* glsl */ `
#include <common>
#include <logdepthbuf_pars_vertex>
varying vec2 vUv0, vUv1, vScale;
varying vec3 vViewPosition, vNormal;
void main() {
  vUv0 = HL_UV0; vUv1 = HL_UV1; vScale = HL_SCALE;
  vec4 local = vec4(position, 1.0);
  vec3 n = normal;
#ifdef USE_INSTANCING
  local = instanceMatrix * local;
  n = mat3(instanceMatrix) * n;
#endif
  vec4 mv = modelViewMatrix * local;
  vViewPosition = -mv.xyz;
  vNormal = normalize(normalMatrix * n);
  gl_Position = projectionMatrix * mv;
  #include <logdepthbuf_vertex>
}
`;

export const hardLightFragment = (): string => /* glsl */ `
#include <common>
#include <logdepthbuf_pars_fragment>
uniform float hlTime, hlExposure;
uniform sampler2D hlPattern, hlCircuits, hlEnergy, hlUvd, hlEdgeNoise, hlBorder;
${Object.entries(HARD_LIGHT_FIELDS).map(([name, size]) => `uniform ${GLSL_TYPE[size]} ${name};`).join('\n')}
varying vec2 vUv0, vUv1, vScale;
varying vec3 vViewPosition, vNormal;

vec2 hlAt(vec2 uv, vec4 transform) { return uv * transform.xy + transform.zw; }

// The view direction against the surface's own frame along UV0: (V.T / V.N, V.B / V.N), which the shader moves the
// circuits and the energy by (%511, %512). The frame is the screen-space one three.js builds a normal map's from
void hlParallax(out vec2 ratios) {
  vec3 q0 = dFdx(-vViewPosition), q1 = dFdy(-vViewPosition);
  vec2 st0 = dFdx(vUv0), st1 = dFdy(vUv0);
  vec3 N = normalize(vNormal) * (gl_FrontFacing ? 1.0 : -1.0);
  vec3 q1perp = cross(q1, N), q0perp = cross(N, q0);
  vec3 T = q1perp * st0.x + q0perp * st1.x, B = q1perp * st0.y + q0perp * st1.y;
  float det = max(dot(T, T), dot(B, B));
  float s = det == 0.0 ? 0.0 : inversesqrt(det);
  vec3 V = normalize(vViewPosition);
  float vn = dot(V, N);
  ratios = abs(vn) < 1e-4 ? vec2(0.0) : vec2(dot(V, T * s), dot(V, B * s)) / vn;
}

void main() {
  #include <logdepthbuf_fragment>
  float t = hlTime;
  vec2 uv0 = vUv0, uv1 = vUv1, sc = vScale;
  vec2 par; hlParallax(par);

  // The glyph pattern, tiled as large as the object is (%388-%399)
  vec3 pattern = texture2D(hlPattern, hlAt(sc * (Pattern_Tile * uv0 - 0.5) + 0.5, Pattern_transform)).rgb;
  // The distortion, -1..1 (%406-%509)
  vec2 uvd = texture2D(hlUvd, hlAt(UVD_Scroll * t + UVD_Tile * uv0, UVD_transform)).rg * 2.0 - 1.0;
  float reveal = clamp(Reveal_TValue, 0.0, 1.0);
  float pulseT = Pulse_Time_Mult * t, pulseTile = Pulse_Tile_Mult * PI;
  // The long edges' offset, moved by the edge noise (%456-%485)
  float noise = clamp(EdgeNoise_Mult * pow(texture2D(hlEdgeNoise, hlAt(EdgeNoise_Scroll * t + EdgeNoise_Tile * uv1, EdgeNoise_transform)).r, EdgeNoise_Pow), 0.0, 1.0);
  float longOffset = mix(LongEdge_Offset, LongEdge_Offset_02, noise);
  float border = clamp(Border_Tex_Mult * pow(texture2D(hlBorder, hlAt(uv1, Border_transform)).r, Border_Tex_Pow), 0.0, 1.0);
  float u1 = 1.0 - uv1.x, v1 = 1.0 - uv1.y;
  vec2 centered = sc * (uv0 - 0.5);
  // The energy's coordinates: distorted, behind the surface (%657, %660)
  vec2 energyUv = Energy_UVD_Mult * uvd + 0.5 + centered - Energy_Parallax * par;
  float pulseUvd = Pulse_UVD_Mult * uvd.x;
  // The pill-shaped frame: each pair of edges a falloff, squared (%664-%689)
  float le = LongEdge_Steepness * u1;
  float longFall = 1.0 - clamp(((1.0 - le) + longOffset) * ((1.0 - LongEdge_Steepness) + le + longOffset), 0.0, 1.0);
  float se = ShortEdge_Steepness * v1;
  float shortFall = 1.0 - clamp(((ShortEdge_Offset + 1.0) - se) * ((1.0 - ShortEdge_Steepness) + ShortEdge_Offset + se), 0.0, 1.0);
  float revealEdge = clamp(20.0 - reveal * 20.0, 0.0, 1.0);
  float frame = clamp(clamp(longFall * longFall, 0.0, 1.0) + clamp(shortFall * shortFall, 0.0, 1.0), 0.0, 1.0);
  // The circuits, behind the surface (%821-%847)
  vec2 circuitsUv = centered + 0.5 - Circuit_Parallax * par;
  vec3 circuits = Circuits_Tex_Mult * texture2D(hlCircuits, Circuits_Tile * Circuits_transform.xy * circuitsUv + Circuits_transform.zw).rgb;
  // The pattern at its multiplier, brought up to all of it where the border picture is (%853-%867)
  vec3 dim = Pattern_Tex_Mult * pattern;
  vec3 shapes = max((pattern - dim) * clamp(Edge_Lerp_Mult * border, 0.0, 1.0) + dim, circuits);
  // The two energy layers (%873-%925)
  vec3 energy = (texture2D(hlEnergy, hlAt(Energy_1_Scroll * t + Energy_1_Tile * energyUv, Energy_transform)).rgb
               + texture2D(hlEnergy, hlAt(Energy_2_Scroll * t + Energy_2_Tile * energyUv, Energy_transform)).rgb) * Energy_Mult;
  vec3 lit = energy + shapes;
  // The reveal: a wipe along the panel; a bridge that is on shows all of it (%929-%963)
  float soft = clamp(reveal * 20.0, 0.0, 1.0) * revealEdge * Reveal_Softness;
  float lead = (1.0 - clamp(shapes.r, 0.0, 1.0)) * revealEdge * Reveal_Pattern_Lead;
  float wipe = clamp(1.0 - clamp(abs((Reveal_UVD_Mult * uvd.x + uv1.y) * 2.0 - 1.0), 0.0, 1.0) + lead, 0.0, 1.0) - reveal;
  float shown = clamp(1.0 - clamp(soft > 0.0 ? wipe / soft : (wipe > 0.0 ? 1.0 : 0.0), 0.0, 1.0), 0.0, 1.0);
  float revealGlow = clamp(Reveal_Edge_Mult * pow(1.0 - shown, Reveal_Edge_Pow), 0.0, 1.0);
  // The pulse: two waves along the panel (%964-%989)
  float p1 = pow(clamp(sin((v1 + pulseT + pulseUvd) * pulseTile), 0.0, 1.0), Pulse_Pow);
  float p2 = pow(clamp(sin((pulseT + uv1.y + pulseUvd) * pulseTile), 0.0, 1.0), Pulse_Pow);
  vec3 pulse = ((p1 + p2) * lit + revealGlow) * Pulse_Mult;
  // The color: the emissive one, toward the pulse's where the pulse and the frame are (%995-%1022)
  vec3 color = mix(Color_Emissive, Color_Pulse, pow(clamp(pulse + frame, 0.0, 1.0), vec3(5.0)));
  // How dense the light is, its opacity, and how much brighter that makes it (%1027-%1045)
  float density = (revealGlow + lit.r + pulse.r + Density_Add + Density_Mult * frame) * shown;
  gl_FragColor = vec4(color * (1.0 + Emissive_Mult * density) * hlExposure, Global_Opacity * clamp(density, 0.0, 1.0));
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}
`;

/**
 * The light beam the game adds over a panel (shader 1924643363's forward pass): two tinted pictures blended by a mask,
 * through an alpha picture, all scrolled and warped by a distortion picture, as strong as a fresnel makes it. Exact: it
 * multiplies its color by the camera's exposure and its opacity too, and is added as color x opacity, so the camera's
 * exposure counts twice (at the court's half, the beam is a quarter of its own light, not a half). Left out: its fade
 * within DepthFadeRange (0.1 units, 0.3 m) of the solid things behind it, which needs the scene's depth.
 */
export const lightBeamFragment = (): string => /* glsl */ `
#include <common>
#include <logdepthbuf_pars_fragment>
uniform float hlTime, hlExposure, hlCamera;
uniform sampler2D hlDiffuse1, hlDiffuse2, hlMask, hlAlpha, hlUvd;
${Object.entries(LIGHT_BEAM_FIELDS).map(([name, size]) => `uniform ${GLSL_TYPE[size]} ${name};`).join('\n')}
varying vec2 vUv0, vUv1, vScale;
varying vec3 vViewPosition, vNormal;

void main() {
  #include <logdepthbuf_fragment>
  float t = time_multiplier * hlTime;
  vec2 uv = vUv0;
  // The pictures' coordinates: scaled, offset and scrolled (%192-%211), warped by the distortion. Exact: that picture
  // (1249284225) has signed values, -1..1, and the shader takes 0.5 off them (%217-%265); the file holds them as 0..1
  vec2 base = uv / vec2(map_scale_u, map_scale_v) + (map_random_offset != 0.0 ? map_random_seed : 0.0) - vec2(map_slide_u, map_slide_v) * t;
  vec2 warp = texture2D(hlUvd, (uv - vec2(uv_distortion_map_slide_u, uv_distortion_map_slide_v) * t) * uv_distortion_map_transform.xy + uv_distortion_map_transform.zw).rg * 2.0 - 1.5;
  vec4 s1 = texture2D(hlDiffuse1, HL_IN_DIFFUSE1(base * diffuse_texture1_transform.xy + diffuse_texture1_transform.zw + basemap_uv_distortion_strength * warp));
  vec4 s2 = texture2D(hlDiffuse2, base * diffuse_texture2_transform.xy + diffuse_texture2_transform.zw + basemap_uv_distortion_strength * warp);
  // The two, tinted, blended by the mask (%343-%501)
  float m = clamp(mask_texture_bias + texture2D(hlMask, HL_IN_MASK(uv * mask_texture_transform.xy + mask_texture_transform.zw + mask_texture_uv_distortion_strength * warp)).r, 0.0, 1.0);
  vec3 color = mix(diffuse_texture1_tint * s1.rgb * diffuse_texture1_intensity, diffuse_texture2_tint * s2.rgb * diffuse_texture2_intensity, m);
  float a = mix(diffuse_texture1_intensity * s1.a, diffuse_texture2_intensity * s2.a, m);
  // Through the alpha picture (%507-%568)
  vec4 am = texture2D(hlAlpha, uv * alpha_map_transform.xy + alpha_map_transform.zw + alpha_map_uv_distortion_strength * warp);
  float shown = use_alpha_map_red != 0.0 ? am.r : am.a;
  float alpha = keep_diffuse_textures_alphas == 0.0 ? shown : shown * a;
  // The fresnel (%573-%585): saturate(dot(-V, N)), V being the vertex shader's TEXCOORD4 (the surface less the camera's
  // position, normalized) and N its normal as the mesh has it: toward the camera, face on, it is 1 (with fresnel_inv 1,
  // no beam); edge on or from behind, 0 (all of it)
  float f = clamp(dot(normalize(vViewPosition), normalize(vNormal)), 0.0, 1.0);
  float fresnel = min(pow(max(f + fresnel_inv - 2.0 * fresnel_inv * f, 0.0), fresnel_power), 1.0);
  // The camera's exposure is in the color and, once more, in the opacity (%549-%552)
  gl_FragColor = vec4(color * hlExposure, clamp(fresnel_intensity * alpha * fresnel * alpha_multiplier, 0.0, 1.0) * hlCamera);
  #include <tonemapping_fragment>
  #include <colorspace_fragment>
}
`;

/**
 * How much farther than it is a light bridge's hard light is taken to be when see-through things are put in order, in
 * meters. Exact: the "sort offset" of its material's tag (781714776, float at 0x64) is 15 units of 3.048 m, where the
 * light beam's (1675974704) and the glass pane's (-418854719) are 0, and all three have the same sort layer ("normal").
 * So the hard light is drawn before the pane that stands inside its panel, whichever is nearer, and is seen through the
 * pane; the beam and the pane go by their own distance. MEASURED, that the offset puts it farther and not nearer: in
 * the game's picture of a wall from inside (shot 10) its frame shows (0.105, 0.201, 0.241), what a pane 0.656 solid
 * leaves of the frame's own (0.258, 0.493, 0.513) with the pane's (0.018, 0.033, 0.054) added.
 */
export const HARD_LIGHT_SORT_OFFSET = 15 * 3.048;

interface Placed { matrixWorld: { elements: ArrayLike<number> } }
/** A see-through thing in three.js's draw list. */
export interface SortedDraw { groupOrder: number, renderOrder: number, id: number, object: Placed & { userData: Record<string, unknown> }, material: { userData: Record<string, unknown> } }

/**
 * The game's order for see-through things as `camera` sees them: farthest first by the depth of their middles, each as
 * much farther as its material's sort offset says (HARD_LIGHT_SORT_OFFSET).
 * Exact, exe 6.10026.19225.0: a see-through piece's key is its offset plus the depth of its place along the view, by the
 * sort layer first and the larger key first (0x1405b4630, 0x1406623f8), its place being the object's with the piece's
 * own in its model (0x14057a038). A mesh's middle stands for it here: a beam's is 1 mm from it, a pane's is it. The
 * beams and the panes of a court's walls lie 4 to 36 mm apart. MEASURED: in 34 of the 35 views of a wall that show the
 * order in the game's 20 pictures of Sigma Stadium, it is this one.
 */
export const hardLightSort = (camera: Placed) => {
  const far = ({ object, material }: SortedDraw) => {
    const at = object.matrixWorld.elements, eye = camera.matrixWorld.elements, own = object.userData;
    const [x, y, z] = (own['sortPlace'] as number[] | undefined) ?? [0, 0, 0];
    // The camera looks down its own z axis
    const depth = [0, 1, 2].reduce((sum, i) => sum - (at[12 + i] + x * at[i] + y * at[4 + i] + z * at[8 + i] - eye[12 + i]) * eye[8 + i], 0);
    return depth + (Number(material.userData['sortOffset']) || 0);
  };
  return (a: SortedDraw, b: SortedDraw): number =>
    a.groupOrder - b.groupOrder || a.renderOrder - b.renderOrder || far(b) - far(a) || a.id - b.id;
};

const extOf = (m: Material) => (m.userData?.['gltfExtensions'] as Record<string, HardLightExtension> | undefined)?.[HARD_LIGHT_EXTENSION];
const materialsOf = (mesh: Mesh): Material[] => (Array.isArray(mesh.material) ? mesh.material : [mesh.material]);

/** The pictures a layer's shader reads. */
const slotsOf = (ext: HardLightExtension): readonly Slot[] => (ext.shader === 'lightBeam' ? LIGHT_BEAM_SLOTS : HARD_LIGHT_SLOTS);

/** The uniform of a field: a number, or a vector of its size (missing values 0). */
const fieldUniform = (THREE: Three, values: number[] | undefined, size: FieldSize) => {
  const v = Array.from({ length: size }, (_, i) => values?.[i] ?? 0);
  if (size === 1) return { value: v[0] };
  if (size === 2) return { value: new THREE.Vector2(v[0], v[1]) };
  if (size === 3) return { value: new THREE.Vector3(v[0], v[1], v[2]) };
  return { value: new THREE.Vector4(v[0], v[1], v[2], v[3]) };
};

/** Where a beam's first picture and mask are read, as the shader's text: at their place, `at`, and the stand-in always in its gray. */
const placesIn = ({ diffuse1, mask }: Partial<Record<Slot, Texture>>): Record<string, string> =>
  Object.fromEntries(Object.entries({ diffuse1, mask }).flatMap(([slot, picture]) => {
    if (!picture) return [];
    const { width, height } = (picture.image ?? {}) as { width?: number, height?: number };
    return [[`HL_IN_${slot.toUpperCase()}(at)`, width === STAND_IN_SIDE && height === STAND_IN_SIDE ? 'vec2( 0.25 )' : '( at )']];
  }));

/** The hard light material in place of `old`: its name, drawn see-through over what is behind it. */
export const hardLightMaterial = (THREE: Three, old: Material, ext: HardLightExtension, textures: Partial<Record<Slot, Texture>>, time: { value: number }, exposure = HARD_LIGHT_EXPOSURE, camera = HARD_LIGHT_EXPOSURE) => {
  const beam = ext.shader === 'lightBeam';
  const uniforms: Record<string, { value: unknown }> = { hlTime: time, hlExposure: { value: exposure }, ...(beam && { hlCamera: { value: camera } }) };
  for (const [name, size] of Object.entries(beam ? LIGHT_BEAM_FIELDS : HARD_LIGHT_FIELDS)) uniforms[name] = fieldUniform(THREE, ext.values[name], size);
  const sampler = (slot: Slot) => `hl${slot[0].toUpperCase()}${slot.slice(1)}`;
  for (const slot of slotsOf(ext)) {
    const t = textures[slot]!;
    const colorSpace = HARD_LIGHT_SRGB_SLOTS.has(slot) ? THREE.SRGBColorSpace : THREE.NoColorSpace;
    // A picture already sent to the graphics card is sent again in its curve
    if (t.colorSpace !== colorSpace) { t.colorSpace = colorSpace; t.needsUpdate = true; }
    t.wrapS = t.wrapT = THREE.RepeatWrapping;
    uniforms[sampler(slot)] = { value: t };
  }
  const sets = [ext.texCoord, ext.texCoord1, ext.scaleTexCoord];
  const defines: Record<string, string> = { HL_UV0: ATTRIBUTE[sets[0]], HL_UV1: ATTRIBUTE[sets[1]], HL_SCALE: ATTRIBUTE[sets[2]], ...placesIn(textures) };
  // three.js declares a second, third or fourth UV set's attribute when asked for it
  for (const set of sets) if (set > 0) defines[`USE_UV${set}`] = '';
  const material = new THREE.ShaderMaterial({
    // Front faces only, as the game draws them: a panel is a thin closed box, and seen from inside the court its far
    // side faces away (the game shows nothing of a wall from behind it). The file says double-sided for every court
    // material (Blender's default), which is not the game's
    name: old.name, side: THREE.FrontSide, uniforms, defines, transparent: true, depthWrite: false,
    vertexShader: hardLightVertex, fragmentShader: beam ? lightBeamFragment() : hardLightFragment(),
  });
  // The beam is added to what is behind it, as much as its alpha says (the game's AddSrcTimesSrcAlpha)
  if (beam) Object.assign(material, { blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor, blendEquation: THREE.AddEquation });
  material.userData['hardLight'] = beam ? 'lightBeam' : 'hardLight';
  if (!beam) material.userData['sortOffset'] = HARD_LIGHT_SORT_OFFSET;
  return material;
};

/**
 * Has every light beam under `root` take the camera's exposure from `exposed` (2 to its stops) as it is, frame by frame.
 * Exact: the game's one exposure, which its meter moves, is in the beam's opacity as in its color. Held at the lowest,
 * a court's blue walls stood too dark wherever the camera had opened (Sigma Stadium's shots 6 and 7, half a stop up).
 */
export const exposeLightBeams = (root: InstanceType<Three['Object3D']>, exposed: { value: number }): void => root.traverse(o => {
  for (const m of (o as Mesh).isMesh ? materialsOf(o as Mesh) : []) {
    if (m.userData['hardLight'] === 'lightBeam') (m as InstanceType<Three['ShaderMaterial']>).uniforms['hlCamera'] = exposed;
  }
});

/**
 * Draws every light bridge panel of a model that carries the extension with its hard light, on a device with room for it
 * (the caller decides: a phone keeps the flat look). Its pictures are the file's; `time` is the shader's clock in seconds,
 * moved on as each panel is drawn. A model whose pictures fail to load keeps its flat panels. Returns how many materials
 * it replaced. `exposure` is what the shaders' color is multiplied by here, `camera` the camera's exposure, which the
 * beam's opacity takes whoever multiplies the color by it (a frame drawn through the game's display does so at its end).
 */
export const applyHardLights = async (
  THREE: Three,
  root: InstanceType<Three['Object3D']>,
  loadTexture: (index: number) => Promise<Texture>,
  log: Pick<AppLog, 'warn'>,
  clock: () => number = () => performance.now() / 1000,
  exposure = HARD_LIGHT_EXPOSURE,
  camera = HARD_LIGHT_EXPOSURE,
): Promise<number> => {
  const meshes: Mesh[] = [];
  root.traverse(o => { if (o instanceof THREE.Mesh) meshes.push(o); });
  const lit = [...new Set(meshes.flatMap(materialsOf).filter(m => extOf(m)))];
  if (lit.length === 0) return 0;
  const time = { value: clock() };
  const made = new Map<Material, Material>();
  try {
    for (const old of lit) {
      const ext = extOf(old)!;
      const entries = await Promise.all(slotsOf(ext).map(async slot => [slot, await loadTexture(ext.textures[slot]!)] as const));
      made.set(old, hardLightMaterial(THREE, old, ext, Object.fromEntries(entries) as Record<Slot, Texture>, time, exposure, camera));
    }
  } catch (error) {
    log.warn('The light bridges\' pictures did not load: their flat look stays', error);
    for (const m of made.values()) m.dispose();
    return 0;
  }
  for (const mesh of meshes) {
    const materials = materialsOf(mesh);
    if (!materials.some(m => made.has(m))) continue;
    const replaced = materials.map(m => made.get(m) ?? m);
    mesh.material = Array.isArray(mesh.material) ? replaced : replaced[0];
    mesh.onBeforeRender = () => { time.value = clock(); };
  }
  for (const old of made.keys()) old.dispose();
  return made.size;
};

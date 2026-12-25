/**
 * Halo Infinite's layered armor coating, drawn per pixel as the game does. The render service bakes each part's look
 * into one picture, which up close is a blur of the coating's patterns; it also carries the coating itself in the
 * PLAYGRIFBALL_infinite_coating material extension, and this draws it: up to 7 zones and grime, each a swatch tiled over
 * the part (a pattern picture whose red places it on the zone's color ramp and whose blue sets its roughness, and a
 * detail normal map), placed by the part's masks (Mask 0, Mask 1) and its ASG picture (ambient occlusion, scratches,
 * grime). A port of Ekur's Halo Infinite Shader node groups (the add-on's src/nodes: hims, color_mixer, infinite_color,
 * infinite_matts, infinite_masking_sorter*, emission, detail_normals, norm_normalize, normal_map_combine_orientation,
 * layer, better_uv_scaling, roughness_math), patched into a MeshStandardMaterial so three.js lights it as any other.
 *
 * A court's Forge block is drawn by another road (`forge` below): the game's own Forge layered shader, read from its
 * bytecode, not Ekur's graph. The armor's shader is another one, not read: a Spartan keeps the port of Ekur's.
 */
import type { AppLog } from '@core/telemetry/appLog';
import { closeOnUpload } from './spartanModel';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;

export const INFINITE_COATING_EXTENSION = 'PLAYGRIFBALL_infinite_coating';
/** Zones 1..7, then grime. */
export const ZONES = 8;
/**
 * The largest side a swatch picture is drawn at in the arrays the shader reads them from (the render service's largest:
 * 1024 for the panels engraved in a tower, which one picture spreads over all of it; 512 for the rest).
 */
export const SWATCH_SIDE = 1024;

/** The side of an array of these pictures: the largest of theirs (the render service makes a model's all one size), at most SWATCH_SIDE. */
export const arraySide = (pictures: ({ width: number, height: number } | null)[]): number =>
  Math.min(SWATCH_SIDE, Math.max(1, ...pictures.map(p => (p ? Math.max(p.width, p.height) : 1))));

export interface CoatingZone {
  on: boolean;
  gradient: number | null;
  normal: number | null;
  gradientScale: [number, number];
  normalScale: [number, number];
  top: number[]; mid: number[]; bot: number[];
  roughness: number; roughnessBlack: number; roughnessWhite: number; metallic: number;
  scratchColor: number[]; scratchMetallic: number; scratchRoughness: number;
  emissive: number;
  /** The game's own fields a Forge block's shader reads, where the file carries them (left out: the shader's defaults). */
  ior?: number; albedoTintSpec?: number; scratchIor?: number; scratchAlbedoTintSpec?: number;
  layerOpacity?: number; colorBlend?: boolean; normalBlend?: boolean;
}

/** The extension as the render service writes it (blender/coating.py add_coatings). */
export interface CoatingExtension {
  texCoord: number;
  /** The set the swatches are read through, where it is another (a court's Forge block: its UV0, its pictures' UV1). */
  swatchTexCoord?: number;
  /**
   * A Forge block's: the set its grime is read through where the map scales the block (its pictures' set, stretched as
   * the placed object stretches the face: the game's vertex shader), and so what says how much it does. A mesh without that set is not scaled: its pictures' own.
   */
  grimeTexCoord?: number;
  textures: Partial<Record<'asg' | 'mask0' | 'mask1' | 'normal', number>>;
  density: [number, number];
  offset: [number, number];
  grime: number;
  scratch: number;
  ao: number;
  detailNormals: boolean;
  zones: (CoatingZone | null)[];
  /** A Forge block's scratch_clip and grunge_clip (0..255: how sharp the ASG picture's scratches and grime cut in); left out: 255. */
  scratchClip?: number; grungeClip?: number;
}

/** What both roads of a coating's shader read. */
const coatingShared = /* glsl */ `
uniform sampler2D cAsg, cMask0, cMask1, cBaseNormal;
uniform highp sampler2DArray cGradients, cNormals;
uniform vec2 cDensity, cOffset;
uniform vec4 cGlobal; // grime amount, scratch amount, AO amount, detail normals on
uniform float cFrames; // 1: the swatches repeat over another UV set than the part's own pictures (a court's Forge block)
uniform vec2 cLayers[${ZONES}];
uniform vec4 cScale[${ZONES}];
uniform vec3 cTop[${ZONES}], cMid[${ZONES}], cBot[${ZONES}], cScratchColor[${ZONES}];
uniform vec4 cSpec[${ZONES}];  // roughness, roughness black, roughness white, metallic
uniform vec4 cExtra[${ZONES}]; // scratch metallic, scratch roughness, emissive amount, on
uniform float cForge;          // 1: a court's Forge block, drawn as the game's Forge layered shader does
uniform vec2 cClip;            // scratch_clip, grunge_clip, each / 255
uniform vec4 cForgeSlot[${ZONES}];    // forge_layer_opacity, ior, albedo tint spec, normal_blend
uniform vec3 cForgeScratch[${ZONES}]; // scratch ior, scratch albedo tint spec, color_blend
#ifdef GRIME_UV
  varying vec2 vGrimeUv;
#endif

// better_uv_scaling: the part's UV0 (Blender's orientation, v up) scaled by its texel density and the swatch's own
// scale, moved by the material offset
vec2 swatchUv(vec2 uv, vec2 detail) {
  vec2 s = cDensity * detail;
  float y = cOffset.y == 1.0 ? 1.0 : (cOffset.y == 0.5 ? 0.5 : 1.0 - cOffset.y);
  return uv * s + vec2(cOffset.x, y + 1.0 - fract(s.y));
}

// A swatch picture at a place in Blender's orientation: the arrays hold the pictures as glTF does, top row first
vec4 swatch(highp sampler2DArray pictures, vec2 uv, float layer) {
  return texture(pictures, vec3(uv.x, 1.0 - uv.y, layer));
}

// color_mixer: the ramp bottom - middle - top over the pattern's value
vec3 coatingRamp(float g, vec3 top, vec3 mid, vec3 bot) {
  vec3 c = mix(mid, top, clamp(2.0 * g - 1.0, 0.0, 1.0));
  return clamp(mix(c, bot, clamp(1.0 - 2.0 * g, 0.0, 1.0)), 0.0, 1.0);
}

// norm_normalize: a normal map's color as a unit normal, back as a color. Ekur flips the green (the game's are DirectX's)
// for Blender, whose v runs up; glTF's v and the frame made from it run down, as the game's, so it stays as it is here
vec3 coatingNormalized(vec3 c) {
  float x = c.r * 2.0 - 1.0;
  float y = c.g * 2.0 - 1.0;
  float z = sqrt(1.0 - clamp(x * x + y * y, 0.0, 1.0));
  return (normalize(vec3(x, y, z)) + 1.0) / 2.0;
}

// normal_map_combine_orientation: reoriented normal mapping of the detail onto the base
vec3 coatingCombined(vec3 base, vec3 detail) {
  vec3 t = base * vec3(2.0, 2.0, 2.0) + vec3(-1.0, -1.0, 0.0);
  vec3 u = detail * vec3(-2.0, -2.0, 2.0) + vec3(1.0, 1.0, -1.0);
  return normalize(t * dot(t, u) / t.z - u) * 0.5 + 0.5;
}

// normal: the part's and its swatches' as one, in one UV set's frame; base and detail: each apart, for a part whose
// swatches repeat over another set (each then turns in its own set's frame)
// glow: what it lights by itself; ao: the part's occlusion as the albedo takes it (a Spartan's), light: as the lights do (a
// Forge block's); xy: a Forge block's swatch normals summed, in the frame of the set they repeat over; f0, tint: its
// specular at a right angle before metal, and how much of the albedo tints it
struct Coating { vec3 color; float roughness; float metallic; vec3 glow; vec3 normal; float ao; vec3 base; vec3 detail; float light; vec2 xy; float f0; float tint; };

`;
/** The armor's: the port of Ekur's node groups. */
export const coatingArmor = /* glsl */ `// uv: the part's own set as glTF holds it (v down), which its own pictures are read with as they are; tiles: the set its
// swatches repeat over (the same, but for a Forge block: its UV0, beside its pictures' UV1)
Coating coating(vec2 uv, vec2 tiles) {
  vec2 blender = vec2(tiles.x, 1.0 - tiles.y);
  vec3 asg = texture2D(cAsg, uv).rgb;
  // mask_toggles: a zone that is off has no mask
  vec3 m0 = clamp(texture2D(cMask0, uv).rgb + vec3(cExtra[1].w, cExtra[2].w, cExtra[3].w) - 1.0, 0.0, 1.0);
  vec3 m1 = clamp(texture2D(cMask1, uv).rgb + vec3(cExtra[4].w, cExtra[5].w, cExtra[6].w) - 1.0, 0.0, 1.0);
  float w[7] = float[7](1.0, m0.r, m0.g, m0.b, m1.r, m1.g, m1.b);

  vec3 color[${ZONES}]; float rough[${ZONES}]; vec3 norm[${ZONES}];
  for (int k = 0; k < ${ZONES}; k++) {
    vec4 g = swatch(cGradients, swatchUv(blender, cScale[k].xy), cLayers[k].x);
    color[k] = coatingRamp(g.r, cTop[k], cMid[k], cBot[k]);
    // roughness_math: between its black and white by the pattern's blue, times the roughness / 4
    rough[k] = mix(cSpec[k].y, cSpec[k].z, g.b) * (cSpec[k].x / 4.0);
    norm[k] = swatch(cNormals, swatchUv(blender, cScale[k].zw), cLayers[k].y).rgb;
  }
  float scratch = clamp(asg.g + cGlobal.y - 1.0, 0.0, 1.0);
  float grime = clamp(asg.b + cGlobal.x - 1.0, 0.0, 1.0);

  // The zones, each over the last by its mask (infinite_color, infinite_matts, the masking sorters)
  vec3 c = color[0], scratchColor = cScratchColor[0], n = norm[0];
  float r = rough[0], m = cSpec[0].w, sm = cExtra[0].x, sr = cExtra[0].y, e = cExtra[0].z;
  for (int k = 1; k < 7; k++) {
    c = mix(c, color[k], w[k]);
    scratchColor = mix(scratchColor, cScratchColor[k], w[k]);
    n = mix(n, norm[k], w[k]);
    r = mix(r, rough[k], w[k]);
    m = mix(m, cSpec[k].w, w[k]);
    sm = mix(sm, cExtra[k].x, w[k]);
    sr = mix(sr, cExtra[k].y, w[k]);
    if (k < 6) e = mix(e, cExtra[k].z, w[k]);
  }
  // emission: grime goes on before zone 7
  e = mix(mix(e, cExtra[7].z, grime), cExtra[6].z, w[6]);
  c = mix(c, scratchColor, scratch);
  c = clamp(mix(c, color[7], grime), 0.0, 1.0);
  r = clamp(mix(mix(r, sr, scratch), rough[7], grime), 0.0, 1.0);
  m = clamp(mix(mix(m, sm, scratch), cSpec[7].w, grime), 0.0, 1.0);
  // detail_normals: scratches flatten the detail, grime has its own
  n = mix(n, vec3(0.5), scratch);
  n = clamp(mix(n, norm[7], grime), 0.0, 1.0);
  vec3 base = coatingNormalized(texture2D(cBaseNormal, uv).rgb);
  vec3 detail = coatingNormalized(n);
  vec3 normal = mix(base, coatingCombined(base, detail), cGlobal.w);
  return Coating(c, r, m, c * e, normal, pow(max(asg.r, 1e-4), cGlobal.z), base, mix(vec3(0.5, 0.5, 1.0), detail, cGlobal.w), 1.0, vec2(0.0), 0.04, 0.0);
}

`;
/** The Forge block's: the game's own shader. */
const coatingForge = /* glsl */ `// A normal map's color as the x and y the game's shader adds up, neither flipped: its y runs along v, which the frame
// here does too (getTangentFrame's B is where glTF's v grows, and glTF's v is the game's own)
vec2 forgeXy(vec3 c) {
  return c.rg * 2.0 - 1.0;
}

// Halo Infinite's Forge layered shader (shdv -611533125; its gbuffer pixel shader shbc 1172209746, and the one of its
// emissive template, shdv -803605551 shbc -610329488): four slots and grime. Slot 0 is the base; slots 1..3 lie where
// the block's mask picture's red, green and blue are. Every slot's share is its pattern's GREEN x its layer opacity
// (x its mask); a slot's color, roughness, metal and specular go over the last by that share, its normal's x and y are
// added by it (normal_blend on: the shader's default) and its scratches cut in by share x the ASG picture's scratch
// mask. Grime comes last, read through the block's OWN set (not the one the swatches repeat over), its normal added.
Coating forge(vec2 uv, vec2 tiles) {
  vec2 blender = vec2(tiles.x, 1.0 - tiles.y);
  vec3 asg = texture2D(cAsg, uv).rgb;
  vec3 mask = texture2D(cMask0, uv).rgb;
  float scratchMask = clamp((asg.g - 1.0 + cGlobal.y) / cClip.x, 0.0, 1.0);
  float grungeMask = clamp((asg.b - 1.0 + cGlobal.x) / cClip.y, 0.0, 1.0);
  vec3 c = vec3(0.0);
  vec2 n = vec2(0.0);
  float r = 0.0, m = 0.0, f = 0.0, t = 0.0, e = 0.0, scratched = 0.0;
  for (int k = 0; k < 4; k++) {
    vec4 g = swatch(cGradients, swatchUv(blender, cScale[k].xy), cLayers[k].x);
    vec2 d = forgeXy(swatch(cNormals, swatchUv(blender, cScale[k].zw), cLayers[k].y).rgb) * cGlobal.w;
    float share = g.g * cForgeSlot[k].x * cExtra[k].w * (k == 0 ? 1.0 : mask[max(k - 1, 0)]);
    vec3 ramp = coatingRamp(g.r, cTop[k], cMid[k], cBot[k]);
    // The shader's pattern blue x rm_white + rm_black: the game fills them with white - black and black
    float rough = mix(cSpec[k].y, cSpec[k].z, g.b) * (cSpec[k].x / 4.0);
    if (k == 0) {
      c = ramp * share * cForgeScratch[k].z;
      n = d * share;
      r = rough * share; m = cSpec[k].w * share; f = cForgeSlot[k].y * share; t = cForgeSlot[k].z * share;
    } else {
      c = mix(c, ramp, share * cForgeScratch[k].z);
      n = mix(mix(n, d, share), n + d * share, cForgeSlot[k].w);
      r = mix(r, rough, share); m = mix(m, cSpec[k].w, share); f = mix(f, cForgeSlot[k].y, share); t = mix(t, cForgeSlot[k].z, share);
    }
    e += cExtra[k].z * share;
    float s = clamp(share * scratchMask, 0.0, 1.0);
    scratched = max(scratched, s);
    r = mix(r, cExtra[k].y, s); m = mix(m, cExtra[k].x, s); f = mix(f, cForgeScratch[k].x, s); t = mix(t, cForgeScratch[k].y, s);
    c = mix(c, cScratchColor[k], s);
  }
  // A scratch's normal is the slope of the ASG picture's scratches on screen (the game's screen runs down, WebGL's up)
  n = mix(n, vec2(dFdx(asg.g), -dFdy(asg.g)), scratched);
  // Grime: through the block's own set, scaled about its middle by how much the placed object stretches the face along
  // the swatches' u and v (the game's vertex shader, shbc 1440994712), which the file carries as a set of its own
  #ifdef GRIME_UV
    vec2 own = vec2(vGrimeUv.x, 1.0 - vGrimeUv.y);
  #else
    vec2 own = vec2(uv.x, 1.0 - uv.y);
  #endif
  vec4 gg = swatch(cGradients, swatchUv(own, cScale[7].xy), cLayers[7].x);
  vec2 gd = forgeXy(swatch(cNormals, swatchUv(own, cScale[7].zw), cLayers[7].y).rgb) * cGlobal.w;
  float grime = gg.g * grungeMask * cExtra[7].w;
  r = mix(r, mix(cSpec[7].y, cSpec[7].z, gg.b), grime);
  m = mix(m, cSpec[7].w, grime); f = mix(f, cForgeSlot[7].y, grime); t = mix(t, cForgeSlot[7].z, grime);
  n += (gd + vec2(dFdx(asg.b), -dFdy(asg.b))) * grime;
  // The glow: the slots' amounts by their shares, off where scratched or under grime, in the color before the grime
  vec3 glow = c * e * (1.0 - scratchMask) * (1.0 - grime);
  c = mix(c, coatingRamp(gg.r, cTop[7], cMid[7], cBot[7]), grime);
  vec2 b = forgeXy(texture2D(cBaseNormal, uv).rgb);
  vec3 base = vec3(b, sqrt(clamp(1.0 - dot(b, b), 0.0, 1.0))) * 0.5 + 0.5;
  // The occlusion is the lights' (the game writes it to its own channel), never the albedo's
  return Coating(c, clamp(r, 0.0, 1.0), clamp(m, 0.0, 1.0), glow, base, 1.0, base, vec3(0.5, 0.5, 1.0), asg.r, n, f, t);
}
`;
export const coatingDeclarations = coatingShared + coatingArmor + coatingForge;
/** Which of the two a part is drawn by. */
export const COATING_ROAD = 'if (cForge > 0.5) co = forge(vNormalMapUv, vMapUv); else co = coating(vNormalMapUv, vMapUv);';

/**
 * The coating's normal in the view: the part's own normal map and its swatches' as one, turned by the frame of the UV set
 * both are read through. A court's Forge block reads them through two sets (its own pictures unwrap all of it once, its
 * swatches repeat about once a meter, and on most of a tower's faces the two run a quarter turn apart): there the
 * part's normal is turned by its own set's frame, and the swatches' by the frame of the set they repeat over, about it.
 */
export const coatingNormal = /* glsl */ `vec3 mapN = co.normal * 2.0 - 1.0;
  if ( cForge > 0.5 ) {
    // The game's: the block's own normal map, turned by its own set's frame, then read in the frame of the set the
    // swatches repeat over; the swatches' x and y added to it; z from what is left
    vec3 own = normalize( tbn * ( co.base * 2.0 - 1.0 ) );
    mat3 tiles = getTangentFrame( - vViewPosition, normal, vMapUv );
    #if defined( DOUBLE_SIDED ) && ! defined( FLAT_SHADED )
      tiles[0] *= faceDirection;
      tiles[1] *= faceDirection;
    #endif
    #ifdef GRIME_UV
      // The game takes this frame from the set BEFORE the block's scale stretches it, its two axes by the longer one's
      // length: along the axis that is stretched the most the normals' tilt all but goes. How much each is stretched is
      // what the grime's set has of the pictures' own
      vec4 stretched = vec4( dFdx( vGrimeUv ), dFdy( vGrimeUv ) ), whole = vec4( dFdx( vNormalMapUv ), dFdy( vNormalMapUv ) );
      tiles[0] *= length( whole.xz ) / max( length( stretched.xz ), 1e-9 );
      tiles[1] *= length( whole.yw ) / max( length( stretched.yw ), 1e-9 );
      float longer = inversesqrt( max( max( dot( tiles[0], tiles[0] ), dot( tiles[1], tiles[1] ) ), 1e-12 ) );
      tiles[0] *= longer;
      tiles[1] *= longer;
    #endif
    vec2 xy = co.xy + vec2( dot( own, tiles[0] ), dot( own, tiles[1] ) );
    normal = normalize( tiles[0] * xy.x + tiles[1] * xy.y + normal * sqrt( clamp( 1.0 - dot( xy, xy ), 0.0, 1.0 ) ) );
  } else if ( cFrames > 0.5 ) {
    vec3 own = normalize( tbn * ( co.base * 2.0 - 1.0 ) );
    mat3 tiles = getTangentFrame( - vViewPosition, own, vMapUv );
    #if defined( DOUBLE_SIDED ) && ! defined( FLAT_SHADED )
      tiles[0] *= faceDirection;
      tiles[1] *= faceDirection;
    #endif
    normal = normalize( tiles * ( co.detail * 2.0 - 1.0 ) );
  } else {
    normal = normalize( tbn * mapN );
  }`;

/** A sun's share of a surface's occlusion (the level's SSAO "Sun AO", dwsg -760765905: gameAo.ts). */
export const FORGE_SUN_AO = '0.3';

/** Patches a MeshStandardMaterial's shader to draw the coating: its color, roughness, metalness, normal and glow. */
export const patchCoatingShader = (fragmentShader: string): string => fragmentShader
  .replace('#include <common>', `#include <common>\n${coatingDeclarations}`)
  .replace('#include <map_fragment>', `Coating co;\n  ${COATING_ROAD}\n  diffuseColor.rgb = co.color * co.ao;\n  #ifdef GAME_AO\n    gameAoSeen = min(gameAoSeen, co.light);\n  #endif`)
  .replace('#include <roughnessmap_fragment>', 'float roughnessFactor = co.roughness;')
  .replace('#include <metalnessmap_fragment>', 'float metalnessFactor = co.metallic;')
  .replace('#include <normal_fragment_maps>', coatingNormal)
  // Beside the material's own glow (the theater's team tint), never in place of it
  .replace('#include <emissivemap_fragment>', 'totalEmissiveRadiance += co.glow;')
  // A Forge block's own occlusion, as the game's lights take it: the sky's light whole, a sun's by 0.3 (pvAoParams). With
  // the court's contact shading it is in that one's already: the game takes the smaller of the two
  .replace('#include <aomap_fragment>', `#include <aomap_fragment>
  #ifndef GAME_AO
  reflectedLight.indirectDiffuse *= co.light;
  reflectedLight.directDiffuse *= 1.0 + ${FORGE_SUN_AO} * ( co.light - 1.0 );
  #endif`);


/** Patches the standard vertex shader to hand on the set a scaled Forge block's grime is read through (GRIME_UV names it). */
export const patchGrimeVertex = (vertexShader: string): string => vertexShader
  .replace('#include <common>', '#include <common>\n#ifdef GRIME_UV\n  attribute vec2 GRIME_UV;\n  varying vec2 vGrimeUv;\n#endif')
  .replace('#include <uv_vertex>', '#include <uv_vertex>\n#ifdef GRIME_UV\n  vGrimeUv = GRIME_UV;\n#endif');

/** Whether a coating is a court's Forge block: the only one whose swatches repeat over another set than its own pictures'. */
export const forgeBlock = (ext: Pick<CoatingExtension, 'texCoord' | 'swatchTexCoord'>): boolean =>
  ext.swatchTexCoord !== undefined && ext.swatchTexCoord !== ext.texCoord;

type Vec = number[] | undefined;
const triple = (c: Vec): [number, number, number] => [c?.[0] ?? 0, c?.[1] ?? 0, c?.[2] ?? 0];

/** The shader's uniforms for one part: its pictures, the arrays' layers of its zones' swatches, and its numbers. */
export const coatingUniforms = (
  THREE: Three,
  ext: CoatingExtension,
  part: { asg: Texture, mask0: Texture, mask1: Texture, normal: Texture },
  arrays: { gradients: Texture, normals: Texture },
  layers: { gradients: ReadonlyMap<number, number>, normals: ReadonlyMap<number, number> },
) => {
  const zone = (k: number) => ext.zones[k] ?? null;
  const each = <T>(make: (z: CoatingZone | null, k: number) => T) => Array.from({ length: ZONES }, (_, k) => make(zone(k), k));
  return {
    cAsg: { value: part.asg }, cMask0: { value: part.mask0 }, cMask1: { value: part.mask1 }, cBaseNormal: { value: part.normal },
    cGradients: { value: arrays.gradients }, cNormals: { value: arrays.normals },
    cDensity: { value: new THREE.Vector2(...ext.density) },
    cOffset: { value: new THREE.Vector2(...ext.offset) },
    cGlobal: { value: new THREE.Vector4(ext.grime, ext.scratch, ext.ao, ext.detailNormals ? 1 : 0) },
    cFrames: { value: forgeBlock(ext) ? 1 : 0 },
    cForge: { value: forgeBlock(ext) ? 1 : 0 },
    cClip: { value: new THREE.Vector2((ext.scratchClip ?? 255) / 255, (ext.grungeClip ?? 255) / 255) },
    // The shader's defaults (shdv -611533125): layer opacity 1, ior 0.04, albedo tint spec 0, color and normal blend on
    cForgeSlot: { value: each(z => new THREE.Vector4(z?.layerOpacity ?? 1, z?.ior ?? 0.04, z?.albedoTintSpec ?? 0, (z?.normalBlend ?? true) ? 1 : 0)) },
    cForgeScratch: { value: each(z => new THREE.Vector3(z?.scratchIor ?? 0.04, z?.scratchAlbedoTintSpec ?? 0, (z?.colorBlend ?? true) ? 1 : 0)) },
    cLayers: { value: each(z => new THREE.Vector2(layers.gradients.get(z?.gradient ?? -1) ?? 0, layers.normals.get(z?.normal ?? -1) ?? 0)) },
    cScale: { value: each(z => new THREE.Vector4(...(z?.gradientScale ?? [1, 1]), ...(z?.normalScale ?? [1, 1]))) },
    cTop: { value: each(z => new THREE.Vector3(...triple(z?.top))) },
    cMid: { value: each(z => new THREE.Vector3(...triple(z?.mid))) },
    cBot: { value: each(z => new THREE.Vector3(...triple(z?.bot))) },
    cScratchColor: { value: each(z => new THREE.Vector3(...triple(z?.scratchColor))) },
    cSpec: { value: each(z => new THREE.Vector4(z?.roughness ?? 0, z?.roughnessBlack ?? 0, z?.roughnessWhite ?? 0, z?.metallic ?? 0)) },
    // Zone 1 and grime are always drawn; another zone only when it is on and has a swatch
    cExtra: { value: each((z, k) => new THREE.Vector4(z?.scratchMetallic ?? 0, z?.scratchRoughness ?? 0, z?.emissive ?? 0, z && (z.on || k === 0) ? 1 : 0)) },
  };
};

/**
 * The uniforms as three.js sends them soonest: a list of vectors as its numbers in one row. It would put them in a row
 * itself each time a part's material is drawn, a dozen lists for each of a Spartan's 30 or so parts, every frame.
 */
export const inRows = (uniforms: Record<string, { value: unknown }>): Record<string, { value: unknown }> =>
  Object.fromEntries(Object.entries(uniforms).map(([name, uniform]) => {
    const list = uniform.value as { toArray(): number[] }[];
    return [name, Array.isArray(list) && typeof list[0]?.toArray === 'function' ? { value: new Float32Array(list.flatMap(vector => vector.toArray())) } : uniform];
  }));

/** One picture of each color, for a part missing one: no mask, no grime or scratches and full light, a flat normal. */
const single = (THREE: Three, rgba: [number, number, number, number]) => {
  const t = new THREE.DataTexture(new Uint8Array(rgba), 1, 1);
  t.needsUpdate = true;
  return t;
};

/**
 * Pictures of one size stacked as the layers of one array texture, top row first (as glTF holds them): the shader picks
 * a zone's swatch by layer, as many as a model has, with only two of the GPU's texture units.
 */
export const pictureArray = (THREE: Three, pictures: (CanvasImageSource | null)[], side = SWATCH_SIDE) => {
  const { data, put } = layersFor(pictures.length, side);
  pictures.forEach((picture, layer) => { put(picture, layer); });
  return arrayFrom(THREE, data, side);
};

/** The same with a pause every few milliseconds, so the page goes on: a Spartan's take a tenth of a second and more. */
const pictureArrayInTurns = async (THREE: Three, pictures: (CanvasImageSource | null)[], side: number) => {
  const { data, put } = layersFor(pictures.length, side);
  let from = performance.now();
  for (const [layer, picture] of pictures.entries()) {
    put(picture, layer);
    if (performance.now() - from < READ_MS) continue;
    await pause();
    from = performance.now();
  }
  return arrayFrom(THREE, data, side);
};
/** How long pictures are read before the page has its turn, in milliseconds. */
const READ_MS = 8;
const pause = () => new Promise<void>(resolve => { setTimeout(resolve); });

/** Room for the pixels of so many pictures (one at least), and what puts one of them, drawn at that side, in its layer. */
const layersFor = (count: number, side: number) => {
  const data = new Uint8Array(side * side * 4 * Math.max(1, count));
  const draw = new OffscreenCanvas(side, side).getContext('2d', { willReadFrequently: true })!;
  const put = (picture: CanvasImageSource | null, layer: number) => {
    if (!picture) return;
    draw.clearRect(0, 0, side, side);
    draw.drawImage(picture, 0, 0, side, side);
    data.set(draw.getImageData(0, 0, side, side).data, layer * side * side * 4);
  };
  return { data, put };
};
/** An array of pictures from the pixels of all its layers. */
const arrayFrom = (THREE: Three, data: Uint8Array<ArrayBuffer>, side: number) => {
  const array = new THREE.DataArrayTexture(data, side, side, data.length / (side * side * 4));
  array.wrapS = array.wrapT = THREE.RepeatWrapping;
  array.minFilter = THREE.LinearMipmapLinearFilter;
  array.magFilter = THREE.LinearFilter;
  array.generateMipmaps = true;
  array.needsUpdate = true;
  dropOnUpload(array);
  return array;
};

/** Lets go of an array's pixels once they are on the graphics card: a Spartan's are tens of megabytes. */
export const dropOnUpload = (array: InstanceType<Three['DataArrayTexture']>): void => {
  array.onUpdate = () => { (array.image as { data: unknown }).data = null; };
};

/**
 * Draws every part of a model that carries the extension with its coating, on a device with room for it (the caller
 * decides: a phone keeps the baked pictures). Each such material is replaced by a coated MeshStandardMaterial keeping its
 * name and sides; its meshes lose their tangents, which the bake unwrap's normal map was exported with, so the shader's
 * normals are turned by the coating's own UVs. A model whose coating pictures fail to load keeps its baked look.
 * Returns how many materials it coated.
 *
 * With `later` the materials are there at once, their pictures still to come: `later` is given the promise of them. Their
 * shaders can be made meanwhile (they do not depend on what is in a picture), but nothing is to be drawn before it settles.
 */
export const applyInfiniteCoatings = async (
  THREE: Three,
  root: InstanceType<Three['Object3D']>,
  loadTexture: (index: number) => Promise<Texture>,
  log: Pick<AppLog, 'warn'>,
  anisotropy = 1,
  later?: (pictures: Promise<void>) => void,
): Promise<number> => {
  const meshes: Mesh[] = [];
  root.traverse(o => { if (o instanceof THREE.Mesh) meshes.push(o); });
  // A see-through or cut-out part keeps its baked look: the coating draws neither
  const coated = new Set(meshes.flatMap(materialsOf).filter(m => extOf(m) && !m.transparent && m.alphaTest <= 0));
  if (coated.size === 0) return 0;
  const textures = new Map<number, Texture>();
  const fallbacks = { none: single(THREE, [0, 0, 0, 255]), lit: single(THREE, [255, 0, 0, 255]), flat: single(THREE, [128, 128, 255, 255]) };
  const load = () => loadPictures(THREE, coated, textures, loadTexture);
  if (later) {
    later(coatedLater(THREE, root, { coated, textures, load, fallbacks, anisotropy }, log));
    return coated.size;
  }
  let arrays: Map<Material, Arrays>;
  try {
    arrays = await load();
  } catch (error) {
    log.warn('The armor coating\'s pictures did not load: the baked look stays', error);
    return 0;
  }
  for (const { gradients, normals } of arrays.values()) gradients.anisotropy = normals.anisotropy = anisotropy;
  const made = new Map([...coated].map(old => [old, coatedMaterial(THREE, old, { textures, arrays: arrays.get(old)!, fallbacks, anisotropy }).material] as const));
  for (const mesh of meshes) replaceIn(mesh, made);
  releaseBaked(THREE, meshes, made, textures);
  return made.size;
};

/** What the coatings of a model are made from. */
interface Coated { coated: Set<Material>, textures: Map<number, Texture>, load: () => Promise<Map<Material, Arrays>>, fallbacks: Record<'none' | 'lit' | 'flat', Texture>, anisotropy: number }

/** The model under `root` in its coatings at once, the promise of their pictures. One whose pictures do not come gets its baked look back. */
const coatedLater = async (THREE: Three, root: InstanceType<Three['Object3D']>, { coated, textures, load, fallbacks, anisotropy }: Coated, log: Pick<AppLog, 'warn'>): Promise<void> => {
  const meshes = () => {
    const found: Mesh[] = [];
    root.traverse(o => { if (o instanceof THREE.Mesh) found.push(o); });
    return found;
  };
  const nothing = pictureArray(THREE, [], 1), none = { gradients: nothing, normals: nothing, layers: { gradients: new Map(), normals: new Map() } };
  const looks = new Map([...coated].map(old => [old, coatedMaterial(THREE, old, { textures, arrays: none, fallbacks, anisotropy, toCome: true })] as const));
  const made = new Map([...looks].map(([old, { material }]) => [old, material] as const));
  for (const mesh of meshes()) replaceIn(mesh, made);
  try {
    const arrays = await load();
    for (const [old, { fill }] of looks) fill(arrays.get(old)!);
    releaseBaked(THREE, meshes(), made, textures);
  } catch (error) {
    log.warn('The armor coating\'s pictures did not load: the baked look stays', error);
    // By name: a far piece wears a copy of its material (the matchReplay's gameFar.ts)
    const baked = new Map([...coated].map(old => [old.name, old]));
    const back = (m: Material) => (m.userData['coated'] === true ? baked.get(m.name) ?? m : m);
    for (const mesh of meshes()) {
      const worn = ownLookOf(mesh);
      mesh.material = Array.isArray(worn) ? worn.map(back) : back(worn);
    }
  }
};

type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;
type Swatches = { gradients: Map<number, number>, normals: Map<number, number> };
/** The two arrays a material reads its swatches from, and which layer of them each swatch picture is. */
type Arrays = { gradients: Texture, normals: Texture, layers: Swatches };

/** The material a mesh was given, by the mesh, where it wears one it shares with others (the matchReplay's gameSharedLooks.ts). */
const ownLooks = new WeakMap<object, Material>();
const ownLookOf = (mesh: Mesh): Material | Material[] => ownLooks.get(mesh) ?? mesh.material;
/** Says that a mesh wears a shared material in its own one's place: should that one's pictures not come, the mesh gets its baked look back all the same. */
export const wearsShared = (mesh: Mesh, own: Material): void => { ownLooks.set(mesh, own); };

const materialsOf = (mesh: Mesh): Material[] => (Array.isArray(mesh.material) ? mesh.material : [mesh.material]);
const extOf = (m: Material) => (m.userData?.['gltfExtensions'] as Record<string, CoatingExtension> | undefined)?.[INFINITE_COATING_EXTENSION];

/** Each swatch picture of one kind the coatings use, once, numbered as its layer. */
const swatchLayers = (coated: Iterable<Material>, kind: 'gradient' | 'normal'): Map<number, number> => {
  const layers = new Map<number, number>();
  for (const m of coated) for (const z of extOf(m)!.zones) {
    const index = z?.[kind];
    if (index != null && !layers.has(index)) layers.set(index, layers.size);
  }
  return layers;
};

/**
 * Every picture the coatings use, loaded once (into `textures`), the swatches stacked into arrays: the patterns in one,
 * the normal maps in one for each side the materials' largest has (an array's layers are all one size: a tower's one
 * large picture would have every other swatch take four times its memory). By material.
 */
const loadPictures = async (THREE: Three, coated: Set<Material>, textures: Map<number, Texture>, loadTexture: (index: number) => Promise<Texture>): Promise<Map<Material, Arrays>> => {
  const asked = new Map<number, Promise<Texture>>();
  const texture = (index: number): Promise<Texture> => {
    const load = async () => {
      const loaded = await loadTexture(index);
      textures.set(index, loaded);
      return loaded;
    };
    if (!asked.has(index)) asked.set(index, load());
    return asked.get(index)!;
  };
  const picture = async (index: number) => (await texture(index)).image as ImageBitmap;
  const pictures = (layers: Map<number, number>) => Promise.all([...layers.keys()].map(picture));
  const patterns = swatchLayers(coated, 'gradient'), bumps = swatchLayers(coated, 'normal');
  // All at once: beside a picture that is drawn all the time, each that is waited for alone waits for a frame
  const [drawn] = await Promise.all([pictures(patterns), pictures(bumps), ...[...coated].flatMap(m => Object.values(extOf(m)!.textures)).map(texture)]);
  const sides = new Map<number, Material[]>();
  for (const m of coated) {
    const side = arraySide(await pictures(swatchLayers([m], 'normal')));
    sides.set(side, [...sides.get(side) ?? [], m]);
  }
  const gradients = await pictureArrayInTurns(THREE, drawn, arraySide(drawn));
  const arrays = new Map<Material, Arrays>();
  for (const [side, materials] of sides) {
    const layers = swatchLayers(materials, 'normal');
    const normals = await pictureArrayInTurns(THREE, await pictures(layers), side);
    for (const m of materials) arrays.set(m, { gradients, normals, layers: { gradients: patterns, normals: layers } });
  }
  // The swatches are in the arrays now: their own pictures go
  for (const index of [...patterns.keys(), ...bumps.keys()]) {
    const t = textures.get(index)!;
    (t.image as { close?: () => void } | null)?.close?.();
    t.dispose();
  }
  // What comes next (a Spartan's parts are joined) begins with a turn of its own
  await pause();
  return arrays;
};

/**
 * The coated MeshStandardMaterial in place of `old`: its name and sides, its part's pictures read through the coating's UV
 * set. With `toCome` the pictures are not there yet: `fill` puts them in once they are, given the swatches' arrays.
 */
const coatedMaterial = (
  THREE: Three,
  old: Material,
  { textures, arrays, fallbacks, anisotropy, toCome = false }: { textures: Map<number, Texture>, arrays: Arrays, fallbacks: Record<'none' | 'lit' | 'flat', Texture>, anisotropy: number, toCome?: boolean },
) => {
  const ext = extOf(old)!;
  const part = (key: keyof CoatingExtension['textures'], fallback: Texture) => {
    const index = ext.textures[key];
    const t = index === undefined ? undefined : textures.get(index);
    if (!t) return fallback;
    t.colorSpace = THREE.NoColorSpace;
    t.channel = ext.texCoord;
    t.anisotropy = anisotropy;
    closeOnUpload(t);
    return t;
  };
  // The flat normal's own copy, read through the coating's UV set: the shader reads every picture through the normal map's
  const flat = fallbacks.flat.clone(), own = toCome && ext.textures.normal !== undefined ? new THREE.Texture() : null;
  flat.channel = ext.texCoord;
  if (own) own.channel = ext.texCoord;
  const picturesOf = () => ({ asg: part('asg', fallbacks.lit), mask0: part('mask0', fallbacks.none), mask1: part('mask1', fallbacks.none), normal: part('normal', own ?? flat) });
  const pictures = picturesOf();
  // The map is never drawn (the coating's color stands in its place): it gives the shader the swatches' UV set
  const tiles = fallbacks.none.clone();
  tiles.channel = ext.swatchTexCoord ?? ext.texCoord;
  // The normal map is what turns on three.js's per-pixel tangent frame, read through the coating's UV set
  const material = new THREE.MeshStandardMaterial({ name: old.name, side: old.side, normalMap: pictures.normal, map: tiles });
  const uniforms = coatingUniforms(THREE, ext, pictures, arrays, arrays.layers);
  if (ext.grimeTexCoord !== undefined) material.defines = { ...material.defines, GRIME_UV: attributeOf(ext.grimeTexCoord) };
  const rows = inRows(uniforms);
  material.onBeforeCompile = shader => {
    Object.assign(shader.uniforms, rows);
    shader.vertexShader = patchGrimeVertex(shader.vertexShader);
    shader.fragmentShader = patchCoatingShader(shader.fragmentShader);
  };
  material.customProgramCacheKey = () => INFINITE_COATING_EXTENSION;
  // Released with the model (releaseModel): the textures here are the material's, as a shader material's are
  (material as unknown as { uniforms: typeof uniforms }).uniforms = uniforms;
  material.userData['coated'] = true;
  /** Into the very uniforms the shader has, a copy of the material's too, and the very normal map. */
  const fill = (come: Arrays) => {
    come.gradients.anisotropy = come.normals.anisotropy = anisotropy;
    const now = picturesOf();
    if (own) {
      own.copy(now.normal);
      closeOnUpload(own);
      own.needsUpdate = true;
    }
    const made = coatingUniforms(THREE, ext, own ? { ...now, normal: own } : now, come, come.layers) as Record<string, { value: unknown }>;
    for (const [name, { value }] of Object.entries(made)) (uniforms as Record<string, { value: unknown }>)[name].value = value;
    for (const [name, { value }] of Object.entries(inRows(made))) rows[name].value = value;
  };
  return { material, fill };
};

/** What three.js names the attribute of a TEXCOORD set. */
const attributeOf = (set: number): string => (set === 0 ? 'uv' : `uv${set}`);

/**
 * A mesh wearing a coated material wears its replacement, and loses the bake unwrap's tangents. One the map does not
 * scale has no set for its grime: its pictures' own stands in (the same buffer, not a copy).
 */
const replaceIn = (mesh: Mesh, made: Map<Material, Material>) => {
  const materials = materialsOf(mesh);
  if (!materials.some(m => made.has(m))) return;
  mesh.geometry.deleteAttribute('tangent');
  for (const ext of materials.filter(m => made.has(m)).map(m => extOf(m)!)) {
    const own = mesh.geometry.getAttribute(attributeOf(ext.texCoord));
    if (ext.grimeTexCoord !== undefined && own && !mesh.geometry.hasAttribute(attributeOf(ext.grimeTexCoord)))
      mesh.geometry.setAttribute(attributeOf(ext.grimeTexCoord), own);
  }
  const replaced = materials.map(m => made.get(m) ?? m);
  mesh.material = Array.isArray(mesh.material) ? replaced : replaced[0];
};

/** The baked pictures only the replaced materials showed are let go of, their decoded copies too: the coating stands in. */
const releaseBaked = (THREE: Three, meshes: Mesh[], made: Map<Material, Material>, textures: Map<number, Texture>) => {
  // By picture, not by texture: the loader gives a texture read through another UV set its own copy of one picture
  const kept = new Set<unknown>([...textures.values()].map(t => t.source));
  for (const m of meshes.flatMap(materialsOf)) for (const v of Object.values(m)) if (v instanceof THREE.Texture) kept.add(v.source);
  for (const old of made.keys()) {
    for (const value of Object.values(old)) {
      if (!(value instanceof THREE.Texture) || kept.has(value.source)) continue;
      (value.image as { close?: () => void } | null)?.close?.();
      value.dispose();
    }
    old.dispose();
  }
};

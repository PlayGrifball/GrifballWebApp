/**
 * Halo Infinite's water on the real court: a Forge water plane drawn per pixel as the game's water shader draws it,
 * so what lies under it shows through: the rocks and the sand of the shallows, the lake's bed and the court's shadow
 * on it, tinted and hidden by the water's depth.
 *
 * EXACT (the water's pixel shader, shbc -1053425405 of shdv -1926097993, read whole; the material's own values are
 * in the court file's environment, `water`, under the shader's names; D is the water's depth at the pixel along the
 * view, in the game's units of 3.048 m):
 * - it is an opaque surface: it writes its own light, and its normal and roughness for the game's lighting passes,
 *   which give it the sun's highlight and the reflection of its surroundings as they give them to every solid piece
 *   (the shader itself mirrors nothing). Here it stays this scene's lit standard material for those (the game's
 *   highlight, its Fresnel term, the reflection volume and the global cubemap, as every other piece of the court);
 * - D = max(0, the depth of what is behind the pixel - the water's) x the mask's opacity; within 8 units of the camera
 *   the distance from the water to what is behind it instead, blended back by how far the two differ;
 * - what is under it: the scene's color behind the pixel x (1 + caustics) x (1 - surface_porosity); the refraction
 *   moves the pixel by at most 1 / (1280 x the distance in units) of the picture (pvWindowBounds is the window in
 *   the picture's own 0..1, read in the game's code: the shift is kept within it before the division), less than a
 *   pixel beyond a unit from the camera;
 * - caustics: two samples of the caustics picture over the bed's own place (x caustics_texture_transform, the second
 *   mirrored about a half), scrolled by 0.1 x caustics_speed and by the noise x caustics_noise_offset_multiplier;
 *   their sum x caustics_color x the light x caustics_opacity x saturate(caustics_depth_falloff x D) / (1 + fog_opacity x D);
 * - its fog color: 0.5 x lerp(fog_color_top, fog_color_btm, saturate(fog_blend_scale x D + fog_blend_bias));
 * - cloudy = lerp(under, fog color x light, k), k = saturate(saturate(fog_opacity x D)^fog_opacity_blend +
 *   fog_top_down_modifier x n.v); clear = under x lerp(1, fog color, saturate(fog_opacity x saturate(fog_opacity_blend x D)));
 *   the water = lerp(clear, cloudy, fog_cloudiness) x (1 - surface_energy_loss);
 * - far from the camera (vista_fade_distance, 60 to 150 units) it fades to its "vista": D to (1 - the global water
 *   depth picture) x vistaWaterDepth, what is under it to vista_fallback_color x light, and there the Fresnel term
 *   (0.04 + 0.96 (1 - n.v)^5) x the edge fade is taken off it;
 * - the lights' highlights x (the edge fade)^waterEdgeFadeSpec, the edge fade 1 + (saturate(D /
 *   water_fade_edge_reflection) - 1) x reflection_edge_fade_strength;
 * - waves: two normal pictures read at the world's x and y (+ the noise's green x 0.02 x normalWarpIntensity - 1) x
 *   their transforms, scrolled by waterLayer1_scrolling and waterLayer2_scrolling x water_normal_scrolling_speed,
 *   cross-faded by |2 frac(time x 0.05 x flow_blend_period) - 1|; x = 2 r - 1, y = 1 - 2 g; as strong as
 *   water_normalIntensity x lerp(normalIntensityNear, normalIntensityFar, by the distance from normalIntensityStart to
 *   normalIntensityEnd) x saturate(D / waterEdgeFadeNormal); the normal is that tilt about the plane's own;
 * - the pictures' curves (their bitmap tags' curve byte): the two normal pictures and the caustics linear, the noise
 *   sRGB (the sampler turns it linear);
 * - the caustics' smaller copies fade to one gray (read in the picture's own, bitm -1246354524): from a dozen meters off
 *   the lake shows no pattern of them, only their light, and their green.
 *
 * The fog: the game lays its fog over the finished frame, by each pixel's depth, and the water writes its depth: the
 * water is fogged once, at its own distance, and what shows through it is not fogged by its own. Here each material
 * fogs itself, so the bed's picture comes fogged at the bed's distance: that fog is taken off it again (the same
 * function, at the bed's place), and the water's own fog is worked out per pixel (the plane is four corners, whose
 * fog a straight line between them does not give).
 *
 * INFERRED:
 * - the shader's clock (pvTime's third number) is in seconds;
 * - the scene's color the shader reads is the solid pieces' alone, before the fog pass (see-through pieces are drawn
 *   after the water).
 *
 * - the light on it (waterLight): the sun's x (n.l + 0.25) / 1.25 x (1 - F), and the sky's as its own pass sums it.
 *
 * OURS, not the game's: a map light on the water is wrapped as the sun is, by the sun's angle; the test for a refracted pixel
 * that lands in front of the water reads one depth where the game gathers four; the water takes no contact shading.
 *
 * Its pictures: WebGL gives a fragment shader 16 textures on Windows (Direct3D 11) and on Macs, and the court's look
 * takes most of them, so the water's four pictures are packed in two (packWaves, packSpread), and the normal picture of
 * the material it stands on, which its own waves replace, is taken off it.
 *
 * The sun's shadow on it is that of what lies under it. EXACT: the shader does not test the water's own place but reads
 * the screen's shadow mask (floatingShadowTex2dIndex) at the pixel, which is made before the water is drawn; all of its
 * sun is multiplied by it. So the court's shadow on the bed darkens the water's own light too, and there is one shadow,
 * where the water's own would lie beside it. INFERRED, from the game's pictures (shots 3 and 20): the sun's highlight
 * takes it too, and the one place where the shader does test the water's own (the inside of one cached cascade,
 * whose reach was not read) is not seen there.
 *
 * How it is drawn: the frame is drawn in two steps into the display pass's target. First the sky and every solid piece but
 * the water (what is see-through, and the water, left out); the renderer resolves the target's picture at the end of
 * that. Then the water and the see-through pieces over it, without clearing: the water reads the first step's picture
 * and the contact shading's depth (gameAo.ts, drawn without the water). No piece is drawn twice.
 */
import { DEPTH_GLSL } from './gameDepth';
import { AMBIENT_FRAGMENT } from './gameAmbient';
import { FOG_COLOR, FOG_GLSL } from './gameFog';
import { GAME_AXES } from './gameSky';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Texture = InstanceType<Three['Texture']>;
type Lit = InstanceType<Three['MeshStandardMaterial']>;
type Camera = InstanceType<Three['PerspectiveCamera']>;
type Shader = { uniforms: Record<string, { value: unknown }>, vertexShader: string, fragmentShader: string };

/** The water's name in its material's program cache key (joinShader), followed by which of the file's waters it is. */
export const WATER_PATCH = 'game-water';
/** Exact: the game's unit, in meters. */
export const WATER_UNIT = 3.048;
/** The water's pictures, as the court's file names them. */
export const WATER_PICTURES = ['normal1', 'normal2', 'noise', 'caustics'] as const;
type PictureName = typeof WATER_PICTURES[number];

/** The fields of the shader's buffer the port reads, and how many numbers each holds. */
export const WATER_FIELDS = {
  flow_blend_period: 1, waterLayer1_scrolling: 2, waterLayer2_scrolling: 2, waterLayer1_normal_texture_transform: 4,
  waterLayer2_normal_texture_transform: 4, water_normalIntensity: 1, water_normal_scrolling_speed: 1,
  specular_normal_intensity_multiplier: 1, normalWarpIntensity: 1, normalIntensityNear: 1, normalIntensityFar: 1,
  normalIntensityStart: 1, normalIntensityEnd: 1, packed_noise_texture_transform: 4, packed_noise_speed: 2,
  water_roughness: 1, surface_energy_loss: 1, vista_fade_distance: 2, vista_fallback_color: 3, vistaWaterDepth: 1,
  water_fade_edge_reflection: 1, reflection_edge_fade_strength: 1, waterEdgeFadeNormal: 1, waterEdgeFadeSpec: 1,
  water_refraction_scale: 1, offscreen_refraction_correction_scale: 1, refraction_screen_edge_falloff: 1,
  refraction_center_falloff: 1, refraction_disocclude_distance: 1, surface_porosity: 1, caustics_texture_transform: 4,
  caustics_color: 3, caustics_opacity: 1, caustics_speed: 2, caustics_noise_offset_multiplier: 1, caustics_depth_falloff: 1,
  fog_color_top: 3, fog_color_btm: 3, fog_blend_scale: 1, fog_blend_bias: 1, fog_cloudiness: 1, fog_opacity: 1,
  fog_opacity_blend: 1, fog_top_down_modifier: 1, occlusion_opacity_mask: 2, globalWaterDepth: 1,
} as const;
export type WaterField = keyof typeof WATER_FIELDS;
export type WaterValues = Record<WaterField, readonly number[]>;

/** One water of a court's file: the material that shows it, the shader's fields and its pictures (data URIs). */
export interface GameWaterSurface {
  material: string;
  values: WaterValues;
  pictures: Record<PictureName, string>;
}
/** A court's waters, and which of their pictures the sampler turns linear ('srgb'). */
export interface GameWaterSettings {
  surfaces: GameWaterSurface[];
  curves: Record<PictureName, 'srgb' | 'linear'>;
}

const numbers = (raw: unknown, count: number): raw is number[] => Array.isArray(raw) && raw.length >= count && raw.slice(0, count).every(n => typeof n === 'number' && Number.isFinite(n));

/**
 * A court's waters from its file's environment (`water`: the render service's water.py), or null when it has none
 * that can be drawn: a water lacking a field, a picture or its material's name is left out; the unit must be the game's.
 */
export function readGameWater(environment: unknown): GameWaterSettings | null {
  const raw = (environment as { water?: { unitMeters?: unknown, curves?: Record<string, unknown>, surfaces?: unknown } } | null | undefined)?.water;
  if (!raw || !Array.isArray(raw.surfaces) || typeof raw.unitMeters !== 'number' || Math.abs(raw.unitMeters - WATER_UNIT) > 1e-6) return null;
  const surfaces: GameWaterSurface[] = [];
  for (const found of raw.surfaces as { material?: unknown, values?: Record<string, unknown>, pictures?: Record<string, unknown> }[]) {
    const { material, values, pictures } = found ?? {};
    if (typeof material !== 'string' || !material || !values || !pictures) continue;
    if (!Object.entries(WATER_FIELDS).every(([field, count]) => numbers(values[field], count))) continue;
    if (!WATER_PICTURES.every(name => typeof pictures[name] === 'string' && (pictures[name] as string).startsWith('data:image/'))) continue;
    surfaces.push({ material, values: values as unknown as WaterValues, pictures: pictures as Record<PictureName, string> });
  }
  if (!surfaces.length) return null;
  const curve = (name: PictureName) => (raw.curves?.[name] === 'srgb' ? 'srgb' : 'linear');
  return { surfaces, curves: { normal1: curve('normal1'), normal2: curve('normal2'), noise: curve('noise'), caustics: curve('caustics') } };
}

const clamp01 = (x: number) => Math.min(1, Math.max(0, x));
const mix = (a: number, b: number, t: number) => a + (b - a) * t;
type Rgb = [number, number, number];

/** How much of a far pixel is the water's "vista": 0 nearer than vista_fade_distance's first number, 1 beyond its second (units). */
export const waterVista = (values: WaterValues, distance: number): number =>
  clamp01((distance - values.vista_fade_distance[0]) / (values.vista_fade_distance[1] - values.vista_fade_distance[0]));

/** The edge fade of the water's highlights and of its vista's Fresnel term, by its depth (units). */
export const waterEdge = (values: WaterValues, depth: number): number => {
  const reach = values.water_fade_edge_reflection[0];
  return reach > 1e-5 ? 1 + (clamp01(depth / reach) - 1) * values.reflection_edge_fade_strength[0] : 1;
};

/**
 * The water's own light at a pixel, as the shader works it out (the GLSL below is this, by pixel): `under` what is
 * behind it (the scene's color), `light` the light on it (sun, lights and sky, no surface color), `depth` D and
 * `distance` from the camera in units, `facing` n.v, `caustics` the two caustics samples' sum.
 */
export function waterColor(values: WaterValues, under: Rgb, light: Rgb, depth: number, distance: number, facing: number, caustics = 0): Rgb {
  const v = (field: WaterField, i = 0) => values[field][i];
  const vista = waterVista(values, distance), opacityMask = v('occlusion_opacity_mask', 1);
  const first = Math.max(0, depth) * opacityMask;
  const D = Math.max(0, mix(first, (1 - v('globalWaterDepth')) * v('vistaWaterDepth'), vista)) * opacityMask;
  const k = clamp01(clamp01(v('fog_opacity') * D) ** v('fog_opacity_blend') + v('fog_top_down_modifier') * facing);
  const blend = clamp01(v('fog_blend_scale') * D + v('fog_blend_bias')) * opacityMask;
  const tint = clamp01(v('fog_opacity') * clamp01(v('fog_opacity_blend') * D));
  const fresnel = 0.04 + 0.96 * (1 - clamp01(facing)) ** 5;
  const taken = 1 - waterEdge(values, first) * vista * fresnel;
  return [0, 1, 2].map(c => {
    let refracted = 0;
    if (v('fog_cloudiness') * k < 1) {
      const lit = v('caustics_color', c) * light[c] * (caustics * v('occlusion_opacity_mask', 0) / (v('fog_opacity') * D + 1))
        * (v('caustics_opacity') * clamp01(v('caustics_depth_falloff') * D));
      const near = vista < 1 ? under[c] * (1 + lit) : 0;
      refracted = mix(near, v('vista_fallback_color', c) * light[c], vista) * (1 - v('surface_porosity'));
    }
    const fog = 0.5 * mix(v('fog_color_top', c), v('fog_color_btm', c), blend);
    const cloudy = mix(refracted, fog * light[c], k), clear = refracted * mix(1, fog, tint);
    return mix(clear, cloudy, v('fog_cloudiness')) * clamp01(1 - v('surface_energy_loss')) * taken;
  }) as Rgb;
}

/** How strong the waves' normals are at a distance and a depth (units). */
export const waveStrength = (values: WaterValues, distance: number, depth: number): number => {
  const far = clamp01((distance - values.normalIntensityStart[0]) / (values.normalIntensityEnd[0] - values.normalIntensityStart[0]));
  return values.water_normalIntensity[0] * mix(values.normalIntensityNear[0], values.normalIntensityFar[0], far) * clamp01(depth / values.waterEdgeFadeNormal[0]);
};

/** How much of the first wave layer shows at a time (seconds): the triangle wave the two layers are cross-faded by. */
export const waveBlend = (values: WaterValues, seconds: number): number => {
  const turns = seconds * 0.05 * values.flow_blend_period[0];
  return Math.abs((turns - Math.floor(turns)) * 2 - 1);
};

/** A number as GLSL writes it, to nine figures (a sum of the file's numbers is not written with its rounding's tail). */
const glsl = (x: number) => {
  const rounded = Number(x.toPrecision(9));
  return Number.isInteger(rounded) ? rounded.toFixed(1) : String(rounded);
};
const vec = (numbers: readonly number[], count: number) => (count === 1 ? glsl(numbers[0]) : `vec${count}(${numbers.slice(0, count).map(glsl).join(', ')})`);

/** Where the water's shader joins three.js's standard one. */
export const WATER_AT = {
  main: 'void main() {',
  color: '#include <color_fragment>',
  normal: '#include <normal_fragment_maps>',
  diffuse: 'vec3 totalDiffuse = reflectedLight.directDiffuse + reflectedLight.indirectDiffuse;',
  specular: 'vec3 totalSpecular = reflectedLight.directSpecular + reflectedLight.indirectSpecular;',
} as const;
/** The step that lights a standard material, and what in it says where the sun's shadow is looked up: the place in each cascade's map, and how far off it is. */
const LIGHTS = '#include <lights_fragment_begin>', SHADOW_AT = 'vDirectionalShadowCoord[ i ]', SHADOW_DEPTH = 'float linearDepth = (vViewPosition.z)';

/** What the water's fragment shader declares, and the shader's functions with a water's own values in them. */
export function waterGlsl(values: WaterValues, fogged: boolean): string {
  const v = (field: WaterField, count: number = WATER_FIELDS[field]) => vec(values[field], count);
  const one = (field: WaterField, i: number) => glsl(values[field][i]);
  return /* glsl */ `
${DEPTH_GLSL}
uniform sampler2D gameWaterScene, gameWaterDepth, gameWaterWaves, gameWaterSpread;
uniform mat4 gameWaterInverseProjection, gameWaterCameraWorld;
uniform vec2 gameWaterTexel;
uniform float gameWaterShown, gameWaterSeen, gameWaterTime;
#ifndef GAME_AXES
#define GAME_AXES
${GAME_AXES}
#endif
${fogged ? FOG_GLSL : ''}
vec3 gameWaterAt, gameWaterPlace;
// What the sun's shadow is looked up for: the bed's place in each cascade's map, and its depth
float gameWaterShadowDepth;
#if defined( USE_SHADOWMAP ) && NUM_DIR_LIGHT_SHADOWS > 0
uniform mat4 directionalShadowMatrix[ NUM_DIR_LIGHT_SHADOWS ];
vec4 gameWaterShadowAt[ NUM_DIR_LIGHT_SHADOWS ];
#endif
void gameWaterShadowed(vec3 viewPosition) {
	gameWaterShadowDepth = -viewPosition.z;
	#if defined( USE_SHADOWMAP ) && NUM_DIR_LIGHT_SHADOWS > 0
	vec4 world = vec4(cameraPosition + (vec4(viewPosition, 0.0) * viewMatrix).xyz, 1.0);
	for (int i = 0; i < NUM_DIR_LIGHT_SHADOWS; i++) gameWaterShadowAt[i] = directionalShadowMatrix[i] * world;
	#endif
}
vec4 gameWaterNoiseAt;
float gameWaterFar, gameWaterFirst, gameWaterVista, gameWaterEdge;
vec3 gameWaterView(vec2 uv, float depth) {
	vec4 v = gameWaterInverseProjection * vec4(uv * 2.0 - 1.0, DEPTH_IN_CLIP(depth), 1.0);
	return v.xyz / v.w;
}
// The pixel on the water: its place (the scene's meters, the game's axes and units), its distance, its first depth
void gameWaterSurface(vec3 viewPosition) {
	gameWaterAt = cameraPosition + (vec4(viewPosition, 0.0) * viewMatrix).xyz;
	gameWaterPlace = gameAxes(gameWaterAt) / ${glsl(WATER_UNIT)};
	gameWaterFar = length(viewPosition) / ${glsl(WATER_UNIT)};
	gameWaterFirst = 1000.0;
	if (gameWaterSeen > 0.5) {
		vec2 uv = gl_FragCoord.xy * gameWaterTexel;
		vec3 under = gameWaterView(uv, texture2D(gameWaterDepth, uv).r);
		float behind = -under.z;
		gameWaterShadowed(under);
		gameWaterFirst = max(0.0, behind + viewPosition.z) / ${glsl(WATER_UNIT)} * ${one('occlusion_opacity_mask', 1)};
	}
	gameWaterNoiseAt = texture2D(gameWaterSpread, gameWaterPlace.xy * ${v('packed_noise_texture_transform', 2)} + gameWaterTime * ${v('packed_noise_speed')});
	gameWaterVista = clamp((gameWaterFar - ${one('vista_fade_distance', 0)}) / ${glsl(values.vista_fade_distance[1] - values.vista_fade_distance[0])}, 0.0, 1.0);
	gameWaterEdge = ${values.water_fade_edge_reflection[0] > 1e-5
    ? `1.0 + (clamp(gameWaterFirst / ${v('water_fade_edge_reflection')}, 0.0, 1.0) - 1.0) * ${v('reflection_edge_fade_strength')}` : '1.0'};
}
// The waves' normal about the plane's own (both in the game's axes)
vec3 gameWaterNormal(vec3 plane) {
	vec2 at = gameWaterPlace.xy + (gameWaterNoiseAt.g * 0.02 * ${v('normalWarpIntensity')} - 1.0);
	vec4 t1 = ${v('waterLayer1_normal_texture_transform')}, t2 = ${v('waterLayer2_normal_texture_transform')};
	float speed = ${v('water_normal_scrolling_speed')};
	vec2 first = texture2D(gameWaterWaves, (at + speed * gameWaterTime * ${v('waterLayer1_scrolling')}) * t1.xy + t1.zw).rg;
	vec2 second = texture2D(gameWaterWaves, (at + speed * gameWaterTime * ${v('waterLayer2_scrolling')}) * t2.xy + t2.zw).ba;
	vec2 n = mix(second, first, abs(fract(gameWaterTime * 0.05 * ${v('flow_blend_period')}) * 2.0 - 1.0));
	n = vec2(n.x * 2.0 - 1.0, 1.0 - n.y * 2.0);
	n *= ${v('water_normalIntensity')} * mix(${v('normalIntensityNear')}, ${v('normalIntensityFar')}, clamp((gameWaterFar - ${v('normalIntensityStart')}) / ${glsl(values.normalIntensityEnd[0] - values.normalIntensityStart[0])}, 0.0, 1.0))
		* clamp(gameWaterFirst / ${v('waterEdgeFadeNormal')}, 0.0, 1.0);
	float z = sqrt(clamp(1.0 - dot(n, n), 0.0, 1.0));
	vec2 s = n * ${v('specular_normal_intensity_multiplier')};
	vec3 N = plane.z < 0.0 ? -plane : plane;
	vec3 up = vec3(N.xy, N.z + 1.0);
	vec3 r = up * dot(up, vec3(-s, z)) / up.z;
	return normalize(vec3(r.xy + s, r.z - z));
}
// The water's own light: what is under it through its depth, and its lit fog (see the top)
vec3 gameWaterColor(vec3 light, vec3 viewNormal, vec3 viewDirection) {
	float facing = clamp(dot(viewNormal, viewDirection), 0.0, 1.0);
	float D = gameWaterFirst;
	vec3 under = vec3(0.0), bed = gameWaterPlace;
	if (gameWaterSeen > 0.5) {
		vec2 uv = gl_FragCoord.xy * gameWaterTexel;
		vec3 N = gameAxes((vec4(viewNormal, 0.0) * viewMatrix).xyz);
		// The refraction's shift (the game's picture has its v down)
		vec2 shift = ${v('water_refraction_scale')} * clamp(gameWaterFirst * 10.0, 0.0, 1.0) * N.yx
			* clamp(1.0 - pow(abs(vec2(uv.x, 1.0 - uv.y) * 2.0 - 1.0), vec2(${v('refraction_screen_edge_falloff')})), 0.0, 1.0)
			* (1.0 - pow(facing, ${v('refraction_center_falloff')}));
		shift = clamp(shift, 0.0, 1.0) / ((gameWaterFirst + gameWaterFar) * vec2(1280.0, 720.0));
		shift.y = -shift.y;
		vec2 moved = uv + shift;
		float depth = texture2D(gameWaterDepth, moved).r;
		if (gameWaterFar < ${v('refraction_disocclude_distance')} && DEPTH_NEARER(depth, gl_FragCoord.z)) {
			moved -= (${v('offscreen_refraction_correction_scale')} + 1.0) * shift;
			depth = texture2D(gameWaterDepth, moved).r;
		}
		vec3 world = (gameWaterCameraWorld * vec4(gameWaterView(moved, depth), 1.0)).xyz;
		bed = gameAxes(world) / ${glsl(WATER_UNIT)};
		if (gameWaterFar * 0.5 < 4.0) {
			float reach = length(bed - gameWaterPlace);
			D = reach + clamp(gameWaterFar * 0.5 - min(abs(reach - gameWaterFirst) * 3.0, 3.0), 0.0, 1.0) * (gameWaterFirst - reach);
		}
		under = texture2D(gameWaterScene, moved).rgb;
		${fogged ? `{
			// The bed's own fog off its picture again: the game fogs the finished pixel once, at the water
			vec3 gameWaterBedThrough;
			vec3 gameWaterBedFog = gameFog(world, cameraPosition, gameWaterBedThrough);
			under = max(under - gameWaterBedFog * gameFogExposure, 0.0) / max(gameWaterBedThrough, vec3(0.02));
		}` : ''}
	}
	D = max(0.0, mix(D, ${glsl((1 - values.globalWaterDepth[0]) * values.vistaWaterDepth[0])}, gameWaterVista)) * ${one('occlusion_opacity_mask', 1)};
	float k = clamp(pow(clamp(${v('fog_opacity')} * D, 0.0, 1.0), ${v('fog_opacity_blend')}) + ${v('fog_top_down_modifier')} * facing, 0.0, 1.0);
	vec3 refracted = vec3(0.0);
	if (${v('fog_cloudiness')} * k < 1.0) {
		if (gameWaterVista < 1.0) {
			vec2 at = bed.xy * ${v('caustics_texture_transform', 2)};
			vec2 scroll = gameWaterTime * 0.1 * ${v('caustics_speed')} + ${v('caustics_noise_offset_multiplier')} * gameWaterNoiseAt.gb;
			vec2 across = dFdx(at), down = dFdy(at);
			float sum = textureGrad(gameWaterSpread, fract(scroll + at), across, down).r + textureGrad(gameWaterSpread, fract(0.5 - at + scroll), across, down).r;
			vec3 caustics = ${v('caustics_color')} * light * (sum * ${one('occlusion_opacity_mask', 0)} / (${v('fog_opacity')} * D + 1.0))
				* (${v('caustics_opacity')} * clamp(${v('caustics_depth_falloff')} * D, 0.0, 1.0));
			refracted = under * (1.0 + caustics);
		}
		refracted = mix(refracted, ${v('vista_fallback_color')} * light, gameWaterVista) * ${glsl(1 - values.surface_porosity[0])};
	}
	vec3 fog = 0.5 * mix(${v('fog_color_top')}, ${v('fog_color_btm')}, clamp(${v('fog_blend_scale')} * D + ${v('fog_blend_bias')}, 0.0, 1.0) * ${one('occlusion_opacity_mask', 1)});
	vec3 cloudy = mix(refracted, fog * light, k);
	vec3 clear = refracted * mix(vec3(1.0), fog, clamp(${v('fog_opacity')} * clamp(${v('fog_opacity_blend')} * D, 0.0, 1.0), 0.0, 1.0));
	vec3 water = mix(clear, cloudy, ${v('fog_cloudiness')}) * ${glsl(clamp01(1 - values.surface_energy_loss[0]))};
	return water * (1.0 - gameWaterEdge * gameWaterVista * (0.04 + 0.96 * pow(1.0 - facing, 5.0)));
}
`;
}

/**
 * How much of the sky the water sees. MEASURED in the map's own baked light probes (Sigma Stadium's, sampled as the
 * shader samples them at twelve places on its lake: 0.47 to 0.57, their bounced light, a hundredth more, with it). A
 * court's file carries no probes: the shader's own stand-in without them is 0.6 + 0.4 n.z.
 */
export const WATER_SKY_SEEN = 0.55;
/**
 * How much of its mirrored surroundings the water shows: all. EXACT (the reflection pass, shbc 673807976): a solid piece's are
 * dimmed by the sky's visibility (gameBakedMirrors.ts) and the contact shading, and a pixel of the water's material type, 9,
 * takes neither. The game's pictures of the lake agree.
 */
export const WATER_MIRROR_SEEN = 1;
/**
 * The sky's light on the water, in the shader's own sum: the sky's tint x its colors by the way the water faces x how
 * much of the sky it sees. It is not the solid pieces' (gameAmbient.ts), which a later pass lights: EXACT, the water's
 * shader has no scalar by the distance to the camera, where that pass halves the sky's light within 150 units.
 */
export const waterLight = (values: WaterValues): string => /* glsl */ `// The shader's sun wraps round: (n.l + 0.25) / 1.25 where the solid pieces take n.l (1 - roughness / 3) (gameDiffuse.ts)
float gameWaterWrap(vec3 viewNormal) {
#if NUM_DIR_LIGHTS > 0
	float facing = clamp(dot(viewNormal, directionalLights[0].direction), 0.0, 1.0);
	return (facing + 0.25) / 1.25 / max(facing * ${glsl(1 - values.water_roughness[0] / 3)}, 0.05);
#else
	return 1.0;
#endif
}
vec3 gameWaterSky(vec3 viewNormal) {
	vec3 n = gameAxes((vec4(viewNormal, 0.0) * viewMatrix).xyz), s = n * n;
	return gameSkyPicture > 0.5 ? vec3(0.0) : ${WATER_SKY_SEEN} * (s.z * (n.z > 0.0 ? gameSkyUp : 0.5 * gameSkyUp)
		+ s.x * (n.x > 0.0 ? gameSkyXPositive : gameSkyXNegative) + s.y * (n.y > 0.0 ? gameSkyYPositive : gameSkyYNegative));
}
`;

/** The water's fog by pixel, in place of the lit materials' fog by vertex (gameFog.ts's FOG_COLOR). */
export const WATER_FOG = /* glsl */ `{
		vec3 gameWaterThrough = vGameFogThrough, gameWaterFog = vGameFog;
		if (gameWaterShown > 0.5) gameWaterFog = gameFog(gameWaterAt, cameraPosition, gameWaterThrough);
		gl_FragColor.rgb = gl_FragColor.rgb * gameWaterThrough + gameWaterFog * gameFogExposure;
	}`;

/**
 * A lit standard material's fragment shader as the water's: the light on it taken without a surface color, the
 * waves' normal in place of its own, the shader's own light in place of its diffuse light, its highlights by the edge
 * fade, and its fog by pixel when it is fogged. `gameWaterShown` 0 leaves the material as it was. Null when the
 * shader is not the one this was written against, or is the water's already. `lights` is the text of the step that lights it
 * (three.js's, or its cascades'), whose sun then looks for its shadow at what is under the water.
 */
export function waterFragment(fragment: string, values: WaterValues, lights = ''): string | null {
  if (Object.values(WATER_AT).some(line => !fragment.includes(line)) || fragment.includes('gameWaterShown')) return null;
  const fogged = fragment.includes(FOG_COLOR);
  // The sky's light as the water's shader takes it, where the material has the game's (gameAmbient.ts)
  const lit = fragment.includes(AMBIENT_FRAGMENT) ? 'reflectedLight.directDiffuse * gameWaterWrap( normal ) + gameWaterSky( normal )' : 'totalDiffuse';
  return fragment
    // The step may be written out already (gameAmbient.ts's)
    .replace(LIGHTS, () => lights || LIGHTS)
    .replaceAll(SHADOW_AT, 'gameWaterShadowAt[ i ]')
    .replaceAll(SHADOW_DEPTH, 'float linearDepth = (gameWaterShadowDepth)')
    .replace(WATER_AT.main, `${waterGlsl(values, fogged)}${fragment.includes(AMBIENT_FRAGMENT) ? waterLight(values) : ''}${WATER_AT.main}`)
    .replace(WATER_AT.color, `${WATER_AT.color}\n\tdiffuseColor.rgb = mix( diffuseColor.rgb, vec3( 1.0 ), gameWaterShown );`)
    .replace(WATER_AT.normal, `${WATER_AT.normal}
	gameWaterShadowed( - vViewPosition );
	if ( gameWaterShown > 0.5 ) {
		#ifdef GAME_BAKED_MIRRORS
			// How much of what the lake mirrors reaches it: the contact shading's pass, which has it for the solid pieces, leaves the lake out
			gameProbeLight = vec4( 0.0, 0.0, 0.0, ${WATER_MIRROR_SEEN.toFixed(1)} );
		#endif
		gameWaterSurface( - vViewPosition );
		vec3 gameWaterWave = gameWaterNormal( gameAxes( ( vec4( nonPerturbedNormal, 0.0 ) * viewMatrix ).xyz ) );
		// The game's axes back to the scene's (gameAxes the other way), then the view's
		normal = normalize( ( viewMatrix * vec4( - gameWaterWave.y, gameWaterWave.z, - gameWaterWave.x, 0.0 ) ).xyz );
	}`)
    .replace(WATER_AT.diffuse, `${WATER_AT.diffuse}
	if ( gameWaterShown > 0.5 ) totalDiffuse = gameWaterColor( ${lit}, normal, normalize( vViewPosition ) );`)
    .replace(WATER_AT.specular, `${WATER_AT.specular}
	if ( gameWaterShown > 0.5 ) totalSpecular = reflectedLight.directSpecular * pow( gameWaterEdge, ${glsl(values.waterEdgeFadeSpec[0])} ) + reflectedLight.indirectSpecular;`)
    .replace(FOG_COLOR, WATER_FOG);
}

/** A picture's pixels: red, green, blue and alpha, 8 bits each, from its top row. */
export interface Pixels { data: Uint8ClampedArray, width: number, height: number }

/** A stored 8-bit value as linear light, 8 bits again, for a picture the sampler would have turned linear. */
const toLinear = (stored: number): number => {
  const c = stored / 255;
  return Math.round(255 * (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4));
};
const byCurve = (curve: 'srgb' | 'linear') => (curve === 'srgb' ? toLinear : (stored: number) => stored);

/** Two waves' normal pictures of one size in one: the first's red and green, then the second's in blue and alpha. */
export function packWaves(first: Pixels, second: Pixels, curves: GameWaterSettings['curves']): Uint8Array {
  const one = byCurve(curves.normal1), two = byCurve(curves.normal2);
  return Uint8Array.from(first.data, (_, i) => (i % 4 < 2 ? one(first.data[i]) : two(second.data[i - 2])));
}

/** The caustics' picture (its red) and the noise's (its green and blue, where the shader reads them), of one size, in one. */
export function packSpread(caustics: Pixels, noise: Pixels, curves: GameWaterSettings['curves']): Uint8Array {
  const light = byCurve(curves.caustics), spread = byCurve(curves.noise);
  return Uint8Array.from(caustics.data, (_, i) => [light(caustics.data[i]), spread(noise.data[i]), spread(noise.data[i]), 255][i % 4]);
}

/** One size of a picture: its largest, or one of its smaller copies. */
export interface Copy { data: Uint8Array, width: number, height: number }

/**
 * EXACT, read in the caustics' own smaller copies (bitm -1246354524, 512 across): against plain averages of the largest
 * their contrast is 1, 0.8, 0.6, 0.4, 0.2 and then 0, about the same mean.
 */
export const CAUSTICS_FADE = 5;

/** Four numbers a pixel at half the size: each pixel the average of the four it covers (two, along a side of one pixel). */
function halved(whole: Float64Array, width: number, height: number): Float64Array {
  const across = Math.max(1, width >> 1), down = Math.max(1, height >> 1);
  const at = (x: number, y: number) => (Math.min(y, height - 1) * width + Math.min(x, width - 1)) * 4;
  return Float64Array.from({ length: across * down * 4 }, (_, i) => {
    const channel = i % 4, pixel = i >> 2, x = 2 * (pixel % across), y = 2 * Math.floor(pixel / across);
    return (whole[at(x, y) + channel] + whole[at(x + 1, y) + channel] + whole[at(x, y + 1) + channel] + whole[at(x + 1, y + 1) + channel]) / 4;
  });
}

/** The packed caustics and noise (packSpread) and its smaller copies, down to one pixel: each the average of the one before, the caustics' red fading to its mean. */
export function spreadCopies(data: Uint8Array, width: number, height: number): Copy[] {
  const copies: Copy[] = [{ data, width, height }], reds = data.filter((_, i) => i % 4 === 0);
  const mean = reds.reduce((sum, red) => sum + red, 0) / reds.length;
  let whole: Float64Array = Float64Array.from(data);
  while (width > 1 || height > 1) {
    whole = halved(whole, width, height);
    width = Math.max(1, width >> 1);
    height = Math.max(1, height >> 1);
    const kept = Math.max(0, 1 - copies.length / CAUSTICS_FADE);
    copies.push({ data: Uint8Array.from(whole, (value, i) => Math.round(i % 4 === 0 ? mean + (value - mean) * kept : value)), width, height });
  }
  return copies;
}

/** A picture's pixels from its data URI, at its own size or stretched to one. */
export async function readPixels(url: string, size?: { width: number, height: number }): Promise<Pixels> {
  const image = new Image();
  image.src = url;
  await image.decode();
  const width = size?.width ?? image.naturalWidth, height = size?.height ?? image.naturalHeight;
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext('2d', { willReadFrequently: true })!;
  context.drawImage(image, 0, 0, width, height);
  return { data: context.getImageData(0, 0, width, height).data, width, height };
}

/** What drawing the water asks of the renderer: WebGL's own. */
export interface WaterRenderer {
  render(scene: Object3D, camera: InstanceType<Three['Camera']>): void;
  autoClear: boolean;
  shadowMap?: { autoUpdate?: boolean };
}

/** What is behind the water: the solid pieces' picture and depth, and their size in pixels. */
export interface WaterSeen { color: unknown, depth: unknown, width: number, height: number }

type Drawn = Mesh & { isLine?: boolean, isPoints?: boolean, isSprite?: boolean };
const drawable = (part: Object3D): part is Drawn => {
  const drawn = part as Drawn;
  return !!(drawn.isMesh || drawn.isLine || drawn.isPoints || drawn.isSprite);
};
const materialsOf = (part: Drawn): Material[] => (Array.isArray(part.material) ? part.material : [part.material]).filter(Boolean);

/**
 * Whether a drawn thing is in the water's picture of what is behind it: it is not see-through. A cut-out is, and so are
 * the sky, its stars and its band, which test no depth: drawn in the second step they would cover the first one's court.
 */
export function underWater(part: Object3D): boolean {
  if (!drawable(part)) return false;
  const materials = materialsOf(part);
  return materials.length > 0 && materials.every(m => !m.transparent);
}

/**
 * The court's waters drawn as the game's shader draws them: every mesh under `model` whose material is one of
 * `settings`' takes the water's shader (after its own, and after the fog's: `joinShader`), with its pictures
 * (`read`: a data URI's pixels; still water until they are read). Null when the model shows none of them. `draw` draws a frame in the two steps (see
 * the top); `without` runs something with the waters out of the scene (the contact shading's depth).
 */
export function gameWater(THREE: Three, renderer: WaterRenderer, model: Object3D, settings: GameWaterSettings, read: typeof readPixels = readPixels, now: () => number = () => performance.now()) {
  const linear = new THREE.Matrix4();
  const uniforms = {
    gameWaterScene: { value: null as unknown }, gameWaterDepth: { value: null as unknown },
    gameWaterInverseProjection: { value: linear.clone() }, gameWaterCameraWorld: { value: linear.clone() },
    gameWaterTexel: { value: new THREE.Vector2(1, 1) },
    gameWaterShown: { value: 1 }, gameWaterSeen: { value: 0 }, gameWaterTime: { value: 0 },
  };
  const waters = new Set<Object3D>();
  const pictures = new Set<Texture>();
  let gone = false;
  /** A packed picture, repeated, its smaller copies for the distance: its own when it brings them. */
  const texture = (data: Uint8Array, width: number, height: number, copies: Copy[] = []): Texture => {
    const made = new THREE.DataTexture(data, width, height);
    made.wrapS = made.wrapT = THREE.RepeatWrapping;
    made.magFilter = THREE.LinearFilter;
    made.minFilter = THREE.LinearMipmapLinearFilter;
    made.mipmaps = copies as unknown as typeof made.mipmaps;
    made.generateMipmaps = copies.length === 0;
    made.needsUpdate = true;
    pictures.add(made);
    return made;
  };
  /** A water's two pictures: flat waves, no caustics and the noise's middle, until its file's are read. */
  const samplersOf = (surface: GameWaterSurface) => {
    const waves = { value: texture(new Uint8Array([128, 128, 128, 128]), 1, 1) }, spread = { value: texture(new Uint8Array([0, 55, 55, 255]), 1, 1) };
    const put = (sampler: { value: Texture }, data: Uint8Array, { width, height }: Pixels, copies?: Copy[]) => {
      if (gone) return;
      const was = sampler.value;
      sampler.value = texture(data, width, height, copies);
      pictures.delete(was);
      was.dispose();
    };
    const packed = async () => {
      const first = await read(surface.pictures.normal1), second = await read(surface.pictures.normal2, first);
      put(waves, packWaves(first, second, settings.curves), first);
      const caustics = await read(surface.pictures.caustics), noise = await read(surface.pictures.noise, caustics);
      const packedSpread = packSpread(caustics, noise, settings.curves);
      put(spread, packedSpread, caustics, spreadCopies(packedSpread, caustics.width, caustics.height));
    };
    return { gameWaterWaves: waves, gameWaterSpread: spread, ready: packed() };
  };
  const reading: Promise<void>[] = [];
  const normalPictures: { material: Lit, picture: Texture | null }[] = [];
  const done = new Set<Material>();
  const started = now();
  settings.surfaces.forEach((surface, index) => {
    let own: { gameWaterWaves: { value: Texture }, gameWaterSpread: { value: Texture } } | null = null;
    model.traverse(part => {
      if (!drawable(part)) return;
      const materials = materialsOf(part);
      if (!materials.some(m => m.name === surface.material)) return;
      waters.add(part);
      for (const material of materials) {
        if (material.name !== surface.material || done.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
        done.add(material);
        if (!own) {
          const { ready, ...made } = samplersOf(surface);
          own = made;
          reading.push(ready);
        }
        const samplers = own;
        // The waves are the shader's own: the material's normal picture would take a texture for nothing
        const lit = material as Lit;
        normalPictures.push({ material: lit, picture: lit.normalMap });
        lit.normalMap = null;
        // The light the camera's meter reads (the picture's alpha, gameMeter.ts) stays that of what lies under the water
        Object.assign(material, {
          blending: THREE.CustomBlending, blendEquation: THREE.AddEquation, blendSrc: THREE.OneFactor, blendDst: THREE.ZeroFactor,
          blendEquationAlpha: THREE.AddEquation, blendSrcAlpha: THREE.ZeroFactor, blendDstAlpha: THREE.OneFactor,
        });
        joinShader(material, `${WATER_PATCH}:${index}`, shader => {
          const lit = shader as unknown as Shader;
          const fragment = waterFragment(lit.fragmentShader, surface.values, THREE.ShaderChunk.lights_fragment_begin);
          if (!fragment) return;
          Object.assign(lit.uniforms, uniforms, samplers);
          lit.fragmentShader = fragment;
        });
      }
    });
  });
  if (!waters.size) return null;

  const held: { part: Object3D, mask: number }[] = [];
  const hide = (parts: Iterable<Object3D>) => {
    for (const part of parts) {
      held.push({ part, mask: part.layers.mask });
      part.layers.mask = 0;
    }
  };
  const show = () => {
    for (const { part, mask } of held) part.layers.mask = mask;
    held.length = 0;
  };

  return {
    uniforms,
    waters,
    /** Settles once every picture is read; fails with one that cannot be, which leaves the water without it. */
    ready: Promise.all(reading),
    /** Runs `drawing` with the waters out of the scene: what is drawn then has what lies under them. */
    without<T>(drawing: () => T): T {
      // Unseen, not only undrawn: what looks the scene over for its solid pieces (the contact shading) passes them by
      const seen = [...waters].filter(part => part.visible);
      for (const part of seen) part.visible = false;
      try {
        return drawing();
      } finally {
        for (const part of seen) part.visible = true;
      }
    },
    /**
     * Draws the frame into the renderer's target in the two steps: `seen` is the target's own picture once its solid
     * pieces are drawn, and their depth. Any other drawing of the scene (a reflection's) lights the water as deep water.
     */
    draw(scene: Object3D, camera: Camera, seen: WaterSeen) {
      uniforms.gameWaterTime.value = (now() - started) / 1000;
      const solid: Object3D[] = [], after: Object3D[] = [];
      scene.traverseVisible(part => {
        if (drawable(part)) (underWater(part) && !waters.has(part) ? solid : after).push(part);
      });
      hide(after);
      try {
        renderer.render(scene, camera);
      } finally {
        show();
      }
      const holder = scene as Object3D & { background?: unknown };
      const clearing = renderer.autoClear, shadows = renderer.shadowMap?.autoUpdate, background = holder.background;
      uniforms.gameWaterScene.value = seen.color;
      uniforms.gameWaterDepth.value = seen.depth;
      uniforms.gameWaterTexel.value.set(1 / Math.max(1, seen.width), 1 / Math.max(1, seen.height));
      uniforms.gameWaterInverseProjection.value.copy(camera.projectionMatrixInverse);
      uniforms.gameWaterCameraWorld.value.copy(camera.matrixWorld);
      uniforms.gameWaterSeen.value = 1;
      hide(solid);
      try {
        // Over the first step's picture and depth: nothing cleared, no background, the sun's shadow maps as they are
        renderer.autoClear = false;
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = false;
        if (background !== undefined) holder.background = null;
        renderer.render(scene, camera);
      } finally {
        show();
        renderer.autoClear = clearing;
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = shadows;
        if (background !== undefined) holder.background = background;
        uniforms.gameWaterSeen.value = 0;
        // Not held past the frame: another drawing of the scene (a reflection's) must not read this view's pictures
        uniforms.gameWaterScene.value = null;
        uniforms.gameWaterDepth.value = null;
      }
    },
    /** The water is its plain material again, its pictures freed. */
    dispose() {
      uniforms.gameWaterShown.value = 0;
      gone = true;
      for (const picture of pictures) picture.dispose();
      pictures.clear();
      for (const { material, picture } of normalPictures) {
        material.normalMap = picture;
        // Its model may have been let go of already, without it
        picture?.dispose();
        material.needsUpdate = true;
      }
    },
  };
}


import type { Box3, Mesh, Object3D } from 'three';

type Three = typeof import('three');
type Triple = [number, number, number];

/**
 * A light the map places, as the render service writes it (the court file's environment `lights`): its marker and the
 * way it shines in the file's meters and axes, its settings in the game's own units (distances in game units, cone
 * angles in degrees across the whole cone).
 */
export interface ForgeLight {
  /** 0 a point light, 1 a spot. */
  type: number;
  position: Triple;
  direction: Triple | null;
  /** Linear RGB, from the game's palette. */
  color: Triple;
  brightness: number;
  innerCone: number;
  outerCone: number;
  /** Where the far window starts: nearer than this the light is no brighter (game units). */
  nearAttenuation: number;
  /** Light Range: where the light ends (game units). */
  range: number;
  /** The begin fade's two ends (Near Begin, Far Begin; game units): 0 and 0, no fade, unless a map sets them. */
  nearBegin: number;
  farBegin: number;
  /** The least roughness a surface shows this light's highlight with (the game keeps it within 0.05..1). */
  minimumRoughness: number;
  /** Whether the game has it cast shadows (static or dynamic). Kept for the reader: no light here casts one (see forgeLights). */
  shadows: boolean;
}

const saturate = (v: number) => Math.min(1, Math.max(0, v));

/** EXACT: one game unit in the file's meters (10 feet). */
export const UNIT_METERS = 3.048;

/**
 * EXACT: the game shades a white surface facing a light of value S as S (no 1/pi in its diffuse term), three.js as
 * color x intensity / pi: so a game light value is this many times itself as a three.js color x intensity, at the
 * game's exposure 0. A scene that shows the game darker or brighter passes its own (forgeLights' `perGameValue`).
 */
export const THREE_PER_GAME_VALUE = Math.PI;

/**
 * EXACT: the map's sun as a game light value (its red, the largest): Forge sun intensity 5 x its palette color's red
 * 0.875138. What a scene's sun light is over this is what a game light value is in that scene's light.
 */
export const GAME_SUN_VALUE = 4.3757;

/**
 * The rows of the game's light buffer the shader reads (LightParameters), in game units: color x energy, the begin
 * (near) fade, the far window, a spot's cone.
 */
export interface LightRows {
  color: Triple;
  minRoughness: number;
  beginScale: number;
  beginOffset: number;
  farStart: number;
  farEnd: number;
  farScale: number;
  farOffset: number;
  /** A spot's cone over the cosine of the angle off its axis; null for a point light. */
  cosScale: number | null;
  cosOffset: number | null;
}

/**
 * EXACT (the game's row builder, exe 6.10026.19225.0 at 0x1405b24a4, fed a Forge light's settings): the rows of a light.
 * - color x energy = palette color x Brightness, raw (no pi, no exposure). The game also multiplies the light's
 *   animation function when it has one; that curve is not decoded, so a light is shown steady, at 1 (INFERRED).
 * - the minimum roughness is the light's, kept within 0.05..1;
 * - the begin fade runs 0..1 from Near Begin to Far Begin (both 0 unless the map sets them: then no fade, f = 1);
 * - the far window starts at S = min(Near Attenuation, Light Range): nearer than S the light is as bright as at S (the
 *   brightness cap, 1/S^2), and it ends at F = Light Range: A = 1/dc^2 - (dc - S)/(F^2 (F - S)) - 0.0001/F^2;
 * - a spot's cone runs 0..1 from half its outer angle to half its inner, over the cosine (whole degrees, inner <= outer).
 */
export function lightRows(light: ForgeLight): LightRows {
  const far = Math.max(light.range, 1e-4), start = Math.min(Math.max(light.nearAttenuation, 1e-4), far);
  const spot = light.type !== 0 && light.direction !== null;
  const [outer, inner] = coneCosines(light);
  const beginScale = 1 / Math.max(light.farBegin - light.nearBegin, 0.0001);
  const farScale = 1 / (far * far * Math.max(far - start, 1e-8));
  return {
    color: [light.color[0] * light.brightness, light.color[1] * light.brightness, light.color[2] * light.brightness],
    minRoughness: Math.min(1, Math.max(0.05, light.minimumRoughness)),
    beginScale, beginOffset: -light.nearBegin * beginScale,
    farStart: start, farEnd: far, farScale, farOffset: 0.0001 / (far * far) - start * farScale,
    cosScale: spot ? 1 / Math.max(inner - outer, 1e-8) : null, cosOffset: spot ? -outer / Math.max(inner - outer, 1e-8) : null,
  };
}

/**
 * The cosines of half a light's outer and inner cone angles (the game's: whole degrees across the cone, the inner no
 * wider than the outer). EXACT but for the outer's limit: three.js's spot ends at a right angle off its axis, the
 * Forge menu's widest is 170 across (85 off).
 */
function coneCosines(light: ForgeLight): [number, number] {
  const outer = Math.min(179, Math.max(1, light.outerCone)), inner = Math.min(Math.max(0, light.innerCone), outer);
  return [Math.cos(outer * Math.PI / 360), Math.cos(inner * Math.PI / 360)];
}

/**
 * EXACT (the game's deferred lighting shader, point and spot loop): how much of a light's color x energy reaches a
 * point `distance` game units away, `cosine` the cosine of the angle between the spot's axis and the way to the point:
 * f = saturate(d x beginScale + beginOffset), dc = clamp(d, farStart, farEnd), A = 1/dc^2 - (dc x farScale + farOffset),
 * a point light f^3 x A, a spot cone^2 x f^3 x A with cone = saturate(cosine x cosScale + cosOffset); nothing when
 * that is not above 0.
 */
export function gameAttenuation(rows: LightRows, distance: number, cosine = 1): number {
  const begin = saturate(distance * rows.beginScale + rows.beginOffset);
  const clamped = Math.min(Math.max(distance, rows.farStart), rows.farEnd);
  const window = 1 / (clamped * clamped) - (clamped * rows.farScale + rows.farOffset);
  const cone = rows.cosScale === null || rows.cosOffset === null ? 1 : saturate(cosine * rows.cosScale + rows.cosOffset);
  return Math.max(0, cone * cone * begin * begin * begin * window);
}

/**
 * How a light says it is one of the game's, and where its window starts: its decay is 2 (three.js's inverse square)
 * plus its window's start S in meters over this. So where the shader is three.js's own (see withGameAttenuation) the
 * light still falls off about as the square of the distance, out to its range, instead of not at all.
 */
export const START_IN_DECAY = 1000;
/** The smallest window start carried, in meters: what tells a light of the game's from one of three.js's (decay 2). */
export const SMALLEST_START = 0.001;

/**
 * A light's range and its minimum roughness in one number, three.js's `distance`: the range in whole centimeters, and
 * in the centimeter left over the roughness (ROUGHNESS_FROM meters for 0, ROUGHNESS_SPAN more for 1). three.js's own
 * shader reads it as the range, a centimeter out at most.
 */
export const ROUGHNESS_FROM = 0.0005;
export const ROUGHNESS_SPAN = 0.009;
export const rangeWithRoughness = (meters: number, roughness: number) => Math.max(Math.floor(meters * 100 + 1e-6), 1) / 100 + ROUGHNESS_FROM + saturate(roughness) * ROUGHNESS_SPAN;

/**
 * three.js's lights shaded as the game shades its own, for the game's lights only (a decay above 2: START_IN_DECAY):
 * - the falloff: the light's `distance` is its range F (rangeWithRoughness) and its decay carries its window's start S,
 *   both in meters (the window is then in 1/m^2; forgeLights puts the meters per unit, squared, in the intensity: the
 *   window's three terms all scale alike);
 * - a spot's cone: the game's, linear over the cosine and squared;
 * - the highlight: on a standard material the surface's roughness is no less than the light's minimum roughness, for
 *   that light alone (the game: max(surface roughness, minRoughness) in its GGX).
 * Every other light keeps three.js's own. Not in the shader: the begin fade (a point light has two numbers to carry):
 * a light whose map sets Near Begin / Far Begin is shown without it (no light of Sigma Stadium sets them; at the
 * defaults the fade is 1 from 0.0001 units on); the game's wrapped diffuse and its capsule lights.
 * Applied to the two shader chunks every lit material is built from; false when this three.js's chunks are not the
 * ones this was written against. three.js's cascaded shadows (CSM) put their own copies of the chunks back when they
 * are made: call this (or make the lights) after them.
 */
const DISTANCE_HEAD = 'float getDistanceAttenuation( const in float lightDistance, const in float cutoffDistance, const in float decayExponent ) {';
const GAME_MARK = `decay > ${(2 + SMALLEST_START / START_IN_DECAY / 2).toFixed(7)}`;
export const GAME_DISTANCE = `float gameLightRange( const in float cutoffDistance ) {
	return floor( cutoffDistance * 100.0 ) / 100.0;
}
float gameMinRoughness( const in float cutoffDistance ) {
	return saturate( ( cutoffDistance - gameLightRange( cutoffDistance ) - ${ROUGHNESS_FROM} ) / ${ROUGHNESS_SPAN} );
}
${DISTANCE_HEAD}
	if ( ${GAME_MARK.replace('decay', 'decayExponent')} ) {
		// gameLights.ts, the game's far window: 1/dc^2 - ( dc - S ) / ( F^2 ( F - S ) ) - 0.0001/F^2, dc the distance clamped to S..F
		float gameRange = gameLightRange( cutoffDistance );
		float gameStart = min( ( decayExponent - 2.0 ) * ${START_IN_DECAY.toFixed(1)}, gameRange );
		float gameClamped = clamp( lightDistance, gameStart, gameRange );
		float gameRange2 = gameRange * gameRange;
		return max( 1.0 / ( gameClamped * gameClamped ) - ( gameClamped - gameStart ) / ( gameRange2 * max( gameRange - gameStart, 0.00000001 ) ) - 0.0001 / gameRange2, 0.0 );
	}`;
const SPOT_CALL = 'float spotAttenuation = getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );';
export const GAME_SPOT = `float spotAttenuation = spotLight.${GAME_MARK}
		? pow2( saturate( ( angleCos - spotLight.coneCos ) / max( spotLight.penumbraCos - spotLight.coneCos, 0.00001 ) ) )
		: getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );`;
/** The surface's own roughness, kept before the lights' loops. */
export const GAME_ROUGHNESS_KEPT = '#ifdef STANDARD\n\tfloat gameSurfaceRoughness = material.roughness;\n#endif\n';
const INFO_CALLS = ['getPointLightInfo( pointLight, geometryPosition, directLight );', 'getSpotLightInfo( spotLight, geometryPosition, directLight );'];
const SHADE_CALL = 'RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );';
/** For one of the game's lights the surface is as rough as the light's minimum at least; the surface's own again after the light is shaded. */
export const gameRoughness = (light: 'pointLight' | 'spotLight') => `
		#ifdef STANDARD
		if ( ${light}.${GAME_MARK} ) material.roughness = max( gameSurfaceRoughness, gameMinRoughness( ${light}.distance ) );
		#endif`;
/**
 * A light's shading, for the pixels it reaches alone: three.js says a light is not `visible` where its color came to 0,
 * which the game's own window does from the light's range on (gameAttenuation) and its cone outside the outer angle. What
 * is left out there adds 0. Without it every pixel works out every light of the map.
 */
export const GAME_REACHED = `if ( directLight.visible ) {\n\t\t${SHADE_CALL}\n\t\t}`;
export const GAME_ROUGHNESS_BACK = '\n\t\t#ifdef STANDARD\n\t\tmaterial.roughness = gameSurfaceRoughness;\n\t\t#endif';

/** The lights' loop chunk with the game's minimum roughness round each point and spot light's shading; null when it is not the chunk this knows. */
function withMinimumRoughness(chunk: string): string | null {
  if (chunk.includes(GAME_ROUGHNESS_KEPT)) return chunk;
  let patched = chunk;
  for (const [index, call] of INFO_CALLS.entries()) {
    const at = patched.indexOf(call), shade = at < 0 ? -1 : patched.indexOf(SHADE_CALL, at);
    if (shade < 0 || patched.indexOf(call, at + 1) >= 0) return null;
    patched = patched.slice(0, at + call.length) + gameRoughness(index === 0 ? 'pointLight' : 'spotLight') + patched.slice(at + call.length, shade) + GAME_REACHED
      + GAME_ROUGHNESS_BACK + patched.slice(shade + SHADE_CALL.length);
  }
  return GAME_ROUGHNESS_KEPT + INFO_CALLS.reduce((loops, call) => rolled(loops, call), patched);
}

/**
 * The loop round `call` left as a loop. three.js writes every light's shading out one after the other, which only a
 * shadow map or a light's picture needs (a sampler cannot be picked by a loop's number), and no point or spot light here has
 * either: with a map's 23 lights that is most of each lit shader, and most of the time the browser takes to make it.
 */
function rolled(chunk: string, call: string): string {
  const START = '#pragma unroll_loop_start', END = '#pragma unroll_loop_end';
  const at = chunk.indexOf(call), from = chunk.lastIndexOf(START, at), to = chunk.indexOf(END, at);
  if (from < 0 || to < 0 || chunk.slice(from, at).includes(END)) return chunk;
  // What asks for a light's number while the shader is made asks whether it has a shadow or a picture: none has
  return chunk.slice(0, from) + chunk.slice(from + START.length, to).replaceAll('UNROLLED_LOOP_INDEX', '0') + chunk.slice(to + END.length);
}

export function withGameAttenuation(THREE: Three): boolean {
  const pars = THREE.ShaderChunk.lights_pars_begin;
  const known = pars.includes(GAME_DISTANCE) && pars.includes(GAME_SPOT);
  if (!known && (!pars.includes(DISTANCE_HEAD) || !pars.includes(SPOT_CALL))) return false;
  const loops = withMinimumRoughness(THREE.ShaderChunk.lights_fragment_begin);
  if (loops === null) return false;
  if (!known) THREE.ShaderChunk.lights_pars_begin = pars.replace(DISTANCE_HEAD, GAME_DISTANCE).replace(SPOT_CALL, GAME_SPOT);
  THREE.ShaderChunk.lights_fragment_begin = loops;
  return true;
}

const triple = (v: unknown): v is Triple => Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number' && Number.isFinite(n));
const number = (v: unknown, fallback: number) => (typeof v === 'number' && Number.isFinite(v) ? v : fallback);

/**
 * The court file's map lights (environment.lights) that can be placed: those with a place, a color and a brightness.
 * A setting the file leaves out is the game's default for a Forge light (EXACT: its struct's initial values).
 */
export function readForgeLights(raw: unknown): ForgeLight[] {
  const lights = (raw as { lights?: unknown } | null)?.lights;
  if (!Array.isArray(lights)) return [];
  return lights.flatMap((light: Record<string, unknown> | null) => {
    const fields = light?.['fields'] as Record<string, unknown> | undefined;
    if (!light || !triple(light['position']) || !triple(light['color']) || number(light['brightness'], 0) <= 0) return [];
    return [{
      type: number(light['type'], 1), position: light['position'], direction: triple(light['direction']) ? light['direction'] : null,
      color: light['color'], brightness: number(light['brightness'], 0), innerCone: number(light['innerCone'], 0),
      outerCone: number(light['outerCone'], 60), nearAttenuation: number(light['nearAttenuation'], 0.1), range: number(light['range'], 10),
      nearBegin: number(fields?.['39'], 0), farBegin: number(fields?.['40'], 0), minimumRoughness: number(light['minimumRoughness'], 0),
      shadows: light['staticShadows'] !== false || light['dynamicShadows'] === true,
    }];
  });
}

/**
 * The map's lights as three.js's, shaded by the game's attenuation (withGameAttenuation): a point light (type 0) or a
 * spot at the light's marker; its color x Brightness x `perGameValue` (a game light value in this scene's light:
 * THREE_PER_GAME_VALUE at the game's exposure 0) x the meters per unit squared (the window is in 1/m^2 here, 1/unit^2
 * in the game); the window's end (with the light's minimum roughness: rangeWithRoughness) and start in meters; a
 * spot's cone half its outer angle, full from half its inner. `reaches` (a light's place and range in meters) leaves out a light with nothing to light: each one is a
 * loop in every lit material's shader. No light casts a shadow: a shadow map a light, where the game's pictures show
 * no shadow of theirs on the court.
 */
export function forgeLights(THREE: Three, lights: ForgeLight[], perGameValue = THREE_PER_GAME_VALUE, reaches?: (position: Triple, range: number) => boolean) {
  withGameAttenuation(THREE);
  const group = new THREE.Group();
  group.name = 'forge-lights';
  for (const light of lights) {
    const rows = lightRows(light);
    const meters = rows.farEnd * UNIT_METERS;
    if (reaches && !reaches(light.position, meters)) continue;
    const distance = rangeWithRoughness(meters, rows.minRoughness);
    const strength = Math.max(...rows.color);
    if (strength <= 0) continue;
    const color = new THREE.Color().setRGB(rows.color[0] / strength, rows.color[1] / strength, rows.color[2] / strength, THREE.LinearSRGBColorSpace);
    const intensity = strength * perGameValue * UNIT_METERS * UNIT_METERS;
    const decay = 2 + Math.max(rows.farStart * UNIT_METERS, SMALLEST_START) / START_IN_DECAY;
    if (rows.cosScale === null || !light.direction) {
      const point = new THREE.PointLight(color, intensity, distance, decay);
      point.position.set(...light.position);
      group.add(point);
      continue;
    }
    const [outer, inner] = coneCosines(light);
    const angle = Math.acos(outer);
    const spot = new THREE.SpotLight(color, intensity, distance, angle, 1 - Math.acos(inner) / angle, decay);
    spot.position.set(...light.position);
    spot.target.position.set(light.position[0] + light.direction[0], light.position[1] + light.direction[1], light.position[2] + light.direction[2]);
    group.add(spot, spot.target);
  }
  return group;
}

/**
 * Whether any of a model's meshes stands within a light's reach (forgeLights' `reaches`): by the meshes' boxes, taken
 * once, the light's place in the model's own axes. A mesh whose box takes in the light's sphere counts, whatever its shape.
 */
export function meshesWithin(THREE: Three, model: Object3D): (position: Triple, range: number) => boolean {
  model.updateMatrixWorld(true);
  const boxes: Box3[] = [];
  model.traverse(child => { if ((child as Mesh).isMesh) boxes.push(new THREE.Box3().setFromObject(child)); });
  const scale = model.getWorldScale(new THREE.Vector3());
  return (position, range) => {
    const sphere = new THREE.Sphere(model.localToWorld(new THREE.Vector3(...position)), range * Math.max(scale.x, scale.y, scale.z));
    return boxes.some(box => box.intersectsSphere(sphere));
  };
}

/**
 * The court file's map lights for the scene (in the file's own axes: a child of the court's model), or null when the
 * file places none: `sunPerGameValue` is the scene's sun light over the game's sun value (GAME_SUN_VALUE), so the
 * lights stand to the sun as in the game. With the court's `model`, only the lights with a mesh of its in their reach.
 */
export function gameLights(THREE: Three, environment: unknown, sunPerGameValue: number, model?: Object3D) {
  const lights = readForgeLights(environment);
  if (!lights.length) return null;
  const group = forgeLights(THREE, lights, sunPerGameValue, model ? meshesWithin(THREE, model) : undefined);
  return group.children.length ? group : null;
}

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
  /** Whether the game has it cast shadows (static or dynamic). Kept for the reader: no light here casts one (see forgeLights). */
  shadows: boolean;
}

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

const saturate = (v: number) => Math.min(1, Math.max(0, v));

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
 * three.js's lights with the game's attenuation for the game's own: a light whose decay is negative is one of the
 * game's, its `distance` the light's range F and minus its decay the window's start S, both in meters (the window is
 * then in 1/m^2; forgeLights puts the meters per unit, squared, in the intensity: the window's three terms all scale
 * alike). Every other light keeps three.js's own falloff and cone. The begin fade is not in the shader (a point light
 * has two numbers to carry): a light whose map sets Near Begin / Far Begin is shown without that fade (no light of Sigma
 * Stadium sets them; at the defaults the fade is 1 from 0.0001 units on).
 * Applied once, to the shader chunk every lit material is built from; false when this three.js's chunk is not the
 * one this was written against (the lights then fall off as three.js's).
 */
const DISTANCE_HEAD = 'float getDistanceAttenuation( const in float lightDistance, const in float cutoffDistance, const in float decayExponent ) {';
export const GAME_DISTANCE = `${DISTANCE_HEAD}
	if ( decayExponent < 0.0 ) {
		// gameLights.ts, the game's far window: 1/dc^2 - ( dc - S ) / ( F^2 ( F - S ) ) - 0.0001/F^2, dc the distance clamped to S..F
		float gameStart = min( - decayExponent, cutoffDistance );
		float gameClamped = clamp( lightDistance, gameStart, cutoffDistance );
		float gameRange2 = cutoffDistance * cutoffDistance;
		return max( 1.0 / ( gameClamped * gameClamped ) - ( gameClamped - gameStart ) / ( gameRange2 * max( cutoffDistance - gameStart, 0.00000001 ) ) - 0.0001 / gameRange2, 0.0 );
	}`;
const SPOT_CALL = 'float spotAttenuation = getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );';
export const GAME_SPOT = `float spotAttenuation = spotLight.decay < 0.0
		? pow2( saturate( ( angleCos - spotLight.coneCos ) / max( spotLight.penumbraCos - spotLight.coneCos, 0.00001 ) ) )
		: getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );`;
export function withGameAttenuation(THREE: Three): boolean {
  const chunk = THREE.ShaderChunk.lights_pars_begin;
  if (chunk.includes(GAME_DISTANCE) && chunk.includes(GAME_SPOT)) return true;
  if (!chunk.includes(DISTANCE_HEAD) || !chunk.includes(SPOT_CALL)) return false;
  THREE.ShaderChunk.lights_pars_begin = chunk.replace(DISTANCE_HEAD, GAME_DISTANCE).replace(SPOT_CALL, GAME_SPOT);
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
    if (!light || !triple(light['position']) || !triple(light['color']) || !(number(light['brightness'], 0) > 0)) return [];
    return [{
      type: number(light['type'], 1), position: light['position'], direction: triple(light['direction']) ? light['direction'] : null,
      color: light['color'], brightness: number(light['brightness'], 0), innerCone: number(light['innerCone'], 0),
      outerCone: number(light['outerCone'], 60), nearAttenuation: number(light['nearAttenuation'], 0.1), range: number(light['range'], 10),
      nearBegin: number(fields?.['39'], 0), farBegin: number(fields?.['40'], 0),
      shadows: light['staticShadows'] !== false || light['dynamicShadows'] === true,
    }];
  });
}

/**
 * The map's lights as three.js's, shaded by the game's attenuation (withGameAttenuation): a point light (type 0) or a
 * spot at the light's marker; its color x Brightness x `perGameValue` (a game light value in this scene's light:
 * THREE_PER_GAME_VALUE at the game's exposure 0) x the meters per unit squared (the window is in 1/m^2 here, 1/unit^2
 * in the game); the window's end and start in meters; a spot's cone half its outer angle, full from half its
 * inner. `reaches` (a light's place and range in meters) leaves out a light with nothing to light: each one is a
 * loop in every lit material's shader. No light casts a shadow: a shadow map a light, where the game's pictures show
 * no shadow of theirs on the court.
 */
export function forgeLights(THREE: Three, lights: ForgeLight[], perGameValue = THREE_PER_GAME_VALUE, reaches?: (position: Triple, range: number) => boolean) {
  const patched = withGameAttenuation(THREE);
  const group = new THREE.Group();
  group.name = 'forge-lights';
  for (const light of lights) {
    const rows = lightRows(light);
    const distance = rows.farEnd * UNIT_METERS;
    if (reaches && !reaches(light.position, distance)) continue;
    const strength = Math.max(...rows.color);
    if (!(strength > 0)) continue;
    const color = new THREE.Color().setRGB(rows.color[0] / strength, rows.color[1] / strength, rows.color[2] / strength, THREE.LinearSRGBColorSpace);
    const intensity = strength * perGameValue * UNIT_METERS * UNIT_METERS;
    // Without the game's attenuation in the shader: three.js's own inverse square out to the range
    const decay = patched ? -rows.farStart * UNIT_METERS : 2;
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

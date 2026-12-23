/**
 * Halo Infinite's panning cloud shadows: a cloud picture laid over the world that dims the sun's direct light, and
 * nothing else (not the sky's light, not the reflections). The court's file carries them
 * (scene.extras.environment.cloudShadows, written by the render service's clouds.py).
 *
 * EXACT (the game's code and its fullscreen pixel shader, which multiplies the sun's one screen mask): for a pixel at
 * world position p (the game's axes and units), d its horizontal distance from the camera,
 *   cascade: the first whose [rangeStart, rangeEnd] holds d; where the next one's holds d too the two are blended
 *            over the overlap (the first by (itsEnd - d) / (itsEnd - nextStart), the next by the rest); none: 1
 *   uv = (p . right, p . up) / scale + offset + time x wind       right = normalize(s x (0, 1, 0)), up = right x s
 *   c = picture(uv)                                               (sRGB picture, read linear; it wraps)
 *   c = c < minimum ? (gradient == 0 ? 0 : c / gradient + (1 - 1 / gradient) x minimum) : min(c, maximum)
 *   c = saturate((c - threshold) x contrast + threshold) ; sun x= saturate((1 + scalar x (c - 1)) x opacity)
 * s is the way to the sun (leaned to the zenith by the level's tilt). On the Forge canvas the remap leaves c as it
 * is, the wind is (0, 0, 0), so the clouds stand still, and the level's origin lies on the picture's corner with a
 * tile 1200 units wide: under Sigma Stadium's sun the court's floor takes 0.75 to 0.93 of the sun (MEASURED on the
 * decoded picture: mean 0.86), the land round it less.
 *
 * INFERRED: the order the cascades are tried in (by range start, as the file has them). Only the first picture is
 * used: the canvas's cascades share one. The wind is not animated here (none of the canvas's moves).
 */
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Triple = [number, number, number];

/** One cascade: where it is used (the horizontal distance from the camera, in the game's units) and how its picture lies. */
export interface CloudCascade {
  rangeStart: number;
  rangeEnd: number;
  /** The game's units a tile of the picture covers. */
  scale: number;
  offsetX: number;
  offsetY: number;
}

/** The cloud shadows, from the court's environment. */
export interface GameCloudShadows {
  minimumStrength: number;
  gradient: number;
  maximumStrength: number;
  contrastFactor: number;
  contrastThreshold: number;
  opacity: number;
  scalar: number;
  tilt: number;
  /** The cascades of the one picture, nearest first (at most CLOUD_CASCADES). */
  cascades: CloudCascade[];
  /** The cloud picture (sRGB), as a URL. */
  picture: string;
}

/** As many cascades as the game has. */
export const CLOUD_CASCADES = 4;
/** The game's unit, in meters. */
const UNIT = 3.048;
const SETTINGS = ['minimumStrength', 'gradient', 'maximumStrength', 'contrastFactor', 'contrastThreshold', 'opacity', 'scalar', 'tilt'] as const;

const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);

/** The cloud shadows in the court's environment; null when the file carries none (an older file, a phone's copy). */
export function readGameCloudShadows(environment: unknown): GameCloudShadows | null {
  const raw = (environment as { cloudShadows?: Record<string, unknown> } | null)?.cloudShadows;
  if (!raw || typeof raw !== 'object' || !SETTINGS.every(name => finite(raw[name]))) return null;
  const pictures = raw['pictures'] as Record<string, unknown> | undefined;
  const all = Array.isArray(raw['cascades']) ? raw['cascades'] as Record<string, unknown>[] : [];
  const first = all.find(c => typeof c?.['picture'] === 'string' && typeof pictures?.[c['picture']] === 'string')?.['picture'] as string | undefined;
  if (first === undefined) return null;
  const cascades = all
    .filter(c => c['picture'] === first && [c['rangeStart'], c['rangeEnd'], c['scale'], c['offsetX'], c['offsetY']].every(finite) && (c['scale'] as number) > 0)
    .map(c => ({ rangeStart: c['rangeStart'], rangeEnd: c['rangeEnd'], scale: c['scale'], offsetX: c['offsetX'], offsetY: c['offsetY'] }) as CloudCascade)
    .slice(0, CLOUD_CASCADES);
  if (!cascades.length) return null;
  const settings = Object.fromEntries(SETTINGS.map(name => [name, raw[name]])) as Pick<GameCloudShadows, typeof SETTINGS[number]>;
  return { ...settings, cascades, picture: pictures![first] as string };
}

const cross = (a: readonly number[], b: readonly number[]): Triple => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const unit = (v: readonly number[]): Triple => {
  const length = Math.hypot(v[0], v[1], v[2]);
  return [v[0] / length, v[1] / length, v[2] / length];
};

/**
 * The two directions the picture is laid along, for the way to the sun (the game's axes, any length but 0) and the
 * level's tilt: right = normalize(s x (0, 1, 0)), up = right x s. Null for a sun along the game's y (the game takes
 * another axis there, not read) or with no direction.
 */
export function cloudBasis(sun: readonly number[], tilt = 0): { right: Triple, up: Triple } | null {
  if (!Math.hypot(sun[0], sun[1], sun[2])) return null;
  const s = unit(sun), way = unit([(1 - tilt) * s[0], (1 - tilt) * s[1], (1 - tilt) * s[2] + tilt]);
  const right = cross(way, [0, 1, 0]);
  if (Math.hypot(...right) < 0.01) return null;
  return { right: unit(right), up: cross(unit(right), way) };
}

/** The picture's value after the level's remap, and what the sun is multiplied by for it. */
export function cloudFactor(clouds: Pick<GameCloudShadows, typeof SETTINGS[number]>, value: number): number {
  const saturate = (v: number) => Math.min(1, Math.max(0, v));
  let c = value;
  if (c < clouds.minimumStrength) c = clouds.gradient === 0 ? 0 : c / clouds.gradient + (1 - 1 / clouds.gradient) * clouds.minimumStrength;
  else c = Math.min(c, clouds.maximumStrength);
  c = saturate((c - clouds.contrastThreshold) * clouds.contrastFactor + clouds.contrastThreshold);
  return saturate((1 + clouds.scalar * (c - 1)) * clouds.opacity);
}

const f = (v: number) => (Number.isInteger(v) ? v.toFixed(1) : String(v));

/** The cloud shadows' name in a lit material's program cache key. */
export const CLOUDS_PATCH = 'game-cloud-shadows';
/** three.js's line that takes a directional light's color (the sun's, each of its cascades'), and the chunk it is in. */
export const CLOUDS_LINE = 'light.color = directionalLight.color;';
export const CLOUDS_CHUNK = 'lights_pars_begin';
export const CLOUDS_TAKEN = 'light.color = directionalLight.color * gameCloudShadow();';

/**
 * The shader's part, the level's numbers written out: the factor on a directional light at this pixel. 1 while the
 * shadows are off (gameCloudOn 0). The picture's offsets are whole tiles less (it wraps), for the sum's precision.
 */
export function cloudsGlsl(clouds: GameCloudShadows): string {
  const cascades = clouds.cascades.map((cascade, i) => {
    const sample = `texture2D( gameCloudMap, gameCloudAt / ${f(cascade.scale)} + vec2( ${f(cascade.offsetX - Math.floor(cascade.offsetX))}, ${f(cascade.offsetY - Math.floor(cascade.offsetY))} ) ).r`;
    const within = `gameCloudFar >= ${f(cascade.rangeStart)} && gameCloudFar <= ${f(cascade.rangeEnd)}`;
    if (i === 0) return `\tif ( ${within} ) { gameCloud = ${sample}; gameCloudFound = 1; }`;
    const before = clouds.cascades[i - 1].rangeEnd, overlap = before - cascade.rangeStart;
    const blended = overlap > 0
      ? `{ float gameCloudShare = clamp( ( ${f(before)} - gameCloudFar ) / ${f(overlap)}, 0.0, 1.0 ); gameCloud = gameCloud * gameCloudShare + ${sample} * ( 1.0 - gameCloudShare ); gameCloudFound = 2; }`
      : '{ gameCloudFound = 2; }';
    return `\tif ( gameCloudFound < 2 && ${within} ) { if ( gameCloudFound == 0 ) { gameCloud = ${sample}; gameCloudFound = 1; } else ${blended} }`;
  }).join('\n');
  const under = clouds.gradient === 0 ? '0.0' : `gameCloud / ${f(clouds.gradient)} + ${f((1 - 1 / clouds.gradient) * clouds.minimumStrength)}`;
  return /* glsl */ `
uniform sampler2D gameCloudMap;
uniform vec3 gameCloudRight, gameCloudUp;
uniform float gameCloudOn, gameCloudFloor;
float gameCloudShadow() {
	if ( gameCloudOn < 0.5 ) return 1.0;
	// This pixel in the game's axes (z up) and units, the court's floor at its own height
	vec3 gameCloudWorld = cameraPosition + ( vec4( - vViewPosition, 0.0 ) * viewMatrix ).xyz;
	vec3 gameCloudPlace = vec3( - gameCloudWorld.z, - gameCloudWorld.x, gameCloudWorld.y + gameCloudFloor ) / ${f(UNIT)};
	float gameCloudFar = length( gameCloudWorld.xz - cameraPosition.xz ) / ${f(UNIT)};
	vec2 gameCloudAt = vec2( dot( gameCloudPlace, gameCloudRight ), dot( gameCloudPlace, gameCloudUp ) );
	float gameCloud = 1.0;
	int gameCloudFound = 0;
${cascades}
	gameCloud = gameCloud < ${f(clouds.minimumStrength)} ? ${under} : min( gameCloud, ${f(clouds.maximumStrength)} );
	gameCloud = clamp( ( gameCloud - ${f(clouds.contrastThreshold)} ) * ${f(clouds.contrastFactor)} + ${f(clouds.contrastThreshold)}, 0.0, 1.0 );
	return clamp( ( 1.0 + ${f(clouds.scalar)} * ( gameCloud - 1.0 ) ) * ${f(clouds.opacity)}, 0.0, 1.0 );
}
`;
}

/**
 * The uniforms the cloud shadows read: the picture (which this sets up), the two directions it lies along for the way
 * to the `sun` (the game's axes), and the court's floor height in meters (the scene's 0 is the floor). Off when the
 * sun gives no directions.
 */
export function gameCloudUniforms(THREE: Three, clouds: GameCloudShadows, picture: Texture, sun: readonly number[], floorMeters: number) {
  picture.wrapS = picture.wrapT = THREE.RepeatWrapping;
  // The picture's rows as the game samples them; its largest level alone, as the game's pass reads it
  picture.flipY = false;
  picture.generateMipmaps = false;
  picture.minFilter = picture.magFilter = THREE.LinearFilter;
  picture.colorSpace = THREE.SRGBColorSpace;
  picture.needsUpdate = true;
  const basis = cloudBasis(sun, clouds.tilt);
  return {
    gameCloudMap: { value: picture },
    gameCloudRight: { value: new THREE.Vector3(...(basis?.right ?? [1, 0, 0])) }, gameCloudUp: { value: new THREE.Vector3(...(basis?.up ?? [0, 1, 0])) },
    gameCloudOn: { value: basis ? 1 : 0 }, gameCloudFloor: { value: floorMeters },
  };
}

/**
 * Every lit material under `root` takes the cloud shadows on its directional lights (the sun and its cascades; the
 * map's own lights are points and spots): its own shader joined first. `uniforms` are shared by all.
 */
export function withGameCloudShadows(THREE: Three, root: Object3D, clouds: GameCloudShadows, uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material>) {
  const glsl = cloudsGlsl(clouds), include = `#include <${CLOUDS_CHUNK}>`;
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || (material as { isShaderMaterial?: boolean }).isShaderMaterial) continue;
      ready.add(material);
      joinShader(material, CLOUDS_PATCH, shader => {
        // The chunk as another join left it in the shader, or three.js's own (the sun's cascades') still to be included
        const fragment = shader.fragmentShader.includes(CLOUDS_LINE) ? shader.fragmentShader
          : shader.fragmentShader.replace(include, THREE.ShaderChunk[CLOUDS_CHUNK]);
        const at = fragment.indexOf('void getDirectionalLightInfo');
        if (at < 0 || !fragment.includes(CLOUDS_LINE)) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = fragment.slice(0, at) + glsl + fragment.slice(at).replace(CLOUDS_LINE, CLOUDS_TAKEN);
      });
    }
  });
}

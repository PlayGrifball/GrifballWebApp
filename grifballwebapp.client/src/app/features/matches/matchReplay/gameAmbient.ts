import { GAME_AXES, mapOverrides } from './gameSky';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Triple = [number, number, number];

/**
 * The game's sky light on opaque surfaces (its "deferred indirect irradiance" pass, ps 975957751, and the probe pass
 * cs -712368761 that feeds it), in the game's own units:
 *
 *   cube(n)  = nz^2 (nz > 0 ? c0 : c0 / 2) + nx^2 (nx > 0 ? c1 : c2) + ny^2 (ny > 0 ? c3 : c4)     (the game's axes, z up)
 *   ambient  = pvSkyTint x visibility x cube(n)          pvSkyTint = Sky Tint x Sky Intensity
 *   diffuse  = albedo x ambient                          (no 1 / pi: three.js's Lambert divides by pi, so pi x ambient here)
 *
 * c0..c4 are the level's five sky colors (up, +x, -x, +y, -y), the tint and the intensity its dws's, the intensity the
 * map's own Sky Light Intensity when the map overrides it (a plain copy in the game's code: 100 means x 100).
 * The visibility where no light probe covers a surface (this map's are not in its file): B = 0.6 + 0.4 nz, scaled near
 * the camera: lerp(B, B x depth(d), master(d)) over the distance d to the camera, in the game's units.
 */
export interface GameAmbientSettings {
  /** The sky's tint times its intensity (pvSkyTint). */
  tint: Triple;
  /** The sky's colors by the way a surface faces: up, +x, -x, +y, -y (the game's axes). */
  colors: [Triple, Triple, Triple, Triple, Triple];
}

/**
 * Exact (the level's dwsg -760765905, fo11_blank: every Forge map's on this canvas): the Sky Lighting Depth Scalar (near
 * 0.5 at 150 units, far 1 at 1500) and the Indirect Lighting Master Scalar (near 1 at 300, far 0 at 400).
 */
export const SKY_VISIBILITY = { depthNear: 0.5, depthNearAt: 150, depthFar: 1, depthFarAt: 1500, masterNear: 1, masterNearAt: 300, masterFar: 0, masterFarAt: 400 } as const;

/**
 * FITTED, the one number of the court's light that is: how much of the sky's light reaches a surface, against the
 * formula above with no light probes. The game's own pictures of Sigma Stadium (its floor, through the game's display
 * undone) are this much darker than the formula, the same on red, green and blue; the map's built light probes (a
 * visibility of about 0.43 where the formula takes 1) or its ambient occlusion would do it, and neither is in a file
 * read here. One value for every surface and every view.
 */
export const GAME_SKY_REACH = 0.43;

/** The map's override flag of its Sky Light Intensity (bit 5 of its Light & Atmosphere flags, field 11). */
const SKY_INTENSITY_FLAG = 5;

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const triple = (v: unknown): Triple | null =>
  (Array.isArray(v) && v.length >= 3 && v.slice(0, 3).every(c => typeof c === 'number' && Number.isFinite(c)) ? [v[0], v[1], v[2]] : null);
const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);

/** The sky's light from a court's environment (its level's dws sky and its map's sky intensity), or null without them. */
export function readGameAmbient(raw: unknown): GameAmbientSettings | null {
  const environment = record(raw);
  const sky = record(record(environment['dws'])['sky']);
  const tint = triple(sky['skyTint']);
  const colors = ['colorPositiveZ', 'colorPositiveX', 'colorNegativeX', 'colorPositiveY', 'colorNegativeY'].map(name => triple(sky[name]));
  if (!tint || colors.some(c => c === null)) return null;
  const lighting = environment['mapLighting'];
  const mapIntensity = record(lighting)['skyLightIntensity'];
  const levelIntensity = sky['intensity'];
  const own = finite(mapIntensity) && mapOverrides(lighting, 11, SKY_INTENSITY_FLAG);
  // The game clamps the intensity at 0
  const level = finite(levelIntensity) ? levelIntensity : 1;
  const intensity = Math.max(0, own ? mapIntensity : level);
  return { tint: [tint[0] * intensity, tint[1] * intensity, tint[2] * intensity], colors: colors as GameAmbientSettings['colors'] };
}

const f = (v: number) => v.toFixed(1);

/** The sky light's GLSL: gameAmbient(the surface's normal in the scene's axes, its distance to the camera in meters). */
export const AMBIENT_FRAGMENT = /* glsl */ `
uniform vec3 gameSkyUp, gameSkyXPositive, gameSkyXNegative, gameSkyYPositive, gameSkyYNegative;
uniform float gameSkyReach, gameSkyPicture;
#ifndef GAME_AXES
#define GAME_AXES
${GAME_AXES}
#endif
vec3 gameAmbient(vec3 sceneNormal, float meters) {
  // The game's axes (z up) and units (3.048 m)
  vec3 n = gameAxes(sceneNormal), s = n * n;
  float d = meters / 3.048;
  float depth = mix(${f(SKY_VISIBILITY.depthNear)}, ${f(SKY_VISIBILITY.depthFar)}, clamp((d - ${f(SKY_VISIBILITY.depthNearAt)}) / ${f(SKY_VISIBILITY.depthFarAt - SKY_VISIBILITY.depthNearAt)}, 0.0, 1.0));
  float master = mix(${f(SKY_VISIBILITY.masterNear)}, ${f(SKY_VISIBILITY.masterFar)}, clamp((d - ${f(SKY_VISIBILITY.masterNearAt)}) / ${f(SKY_VISIBILITY.masterFarAt - SKY_VISIBILITY.masterNearAt)}, 0.0, 1.0));
  float B = 0.6 + 0.4 * n.z;
  float visibility = mix(B, B * depth, master);
  vec3 cube = s.z * (n.z > 0.0 ? gameSkyUp : 0.5 * gameSkyUp) + s.x * (n.x > 0.0 ? gameSkyXPositive : gameSkyXNegative) + s.y * (n.y > 0.0 ? gameSkyYPositive : gameSkyYNegative);
  return gameSkyReach * visibility * cube;
}
`;

/** three.js's line the sky light joins (its ambient lights' irradiance), and its sky picture's diffuse light it replaces. */
export const AMBIENT_LINE = 'vec3 irradiance = getAmbientLightIrradiance( ambientLightColor );';
export const PICTURE_LINE = 'iblIrradiance += getIBLIrradiance( geometryNormal );';
/** The sky light's name in a lit material's program cache key (joinShader: a program is shared only by materials patched alike). */
export const AMBIENT_PATCH = 'game-ambient';

/**
 * Every lit material under `root` takes the game's sky light (its own shader joined first), in place of the diffuse
 * light of the scene's surroundings picture (whose reflections stay; gameSkyPicture 1 brings it back, with a
 * gameSkyReach of 0, when the game's sky goes). `uniforms` are shared by all.
 */
export function withGameAmbient(THREE: Three, root: Object3D, uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material>) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || (material as { isShaderMaterial?: boolean }).isShaderMaterial) continue;
      ready.add(material);
      joinShader(material, AMBIENT_PATCH, shader => {
        // The chunks as they are when the material is built (the sun's cascades replace the first)
        const lights = THREE.ShaderChunk.lights_fragment_begin, pictures = THREE.ShaderChunk.lights_fragment_maps;
        if (!lights.includes(AMBIENT_LINE) || !shader.fragmentShader.includes('#include <lights_fragment_begin>')) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = AMBIENT_FRAGMENT + shader.fragmentShader
          .replace('#include <lights_fragment_begin>', lights.replace(AMBIENT_LINE,
            `${AMBIENT_LINE}\n\tirradiance += PI * gameAmbient( inverseTransformDirection( geometryNormal, viewMatrix ), length( vViewPosition ) );`))
          .replace('#include <lights_fragment_maps>', pictures.replace(PICTURE_LINE, PICTURE_LINE.replace(';', ' * gameSkyPicture;')));
      });
    }
  });
}

/** The uniforms the sky light reads: the five colors times the tint, how much of it reaches a surface, and the share of the surroundings picture's diffuse light kept (none). */
export function gameAmbientUniforms(THREE: Three, settings: GameAmbientSettings, reach = GAME_SKY_REACH) {
  const tinted = (c: Triple) => ({ value: new THREE.Vector3(c[0] * settings.tint[0], c[1] * settings.tint[1], c[2] * settings.tint[2]) });
  const [up, xPositive, xNegative, yPositive, yNegative] = settings.colors;
  return {
    gameSkyUp: tinted(up), gameSkyXPositive: tinted(xPositive), gameSkyXNegative: tinted(xNegative),
    gameSkyYPositive: tinted(yPositive), gameSkyYNegative: tinted(yNegative), gameSkyReach: { value: reach }, gameSkyPicture: { value: 0 },
  };
}

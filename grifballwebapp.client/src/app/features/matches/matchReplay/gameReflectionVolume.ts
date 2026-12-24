/**
 * Halo Infinite's local reflections on the real court: what its floor mirrors inside the map's Forge Reflection Volume.
 *
 * EXACT (the map's file and the game's shaders):
 * - the game's deferred reflection pass mirrors, where a reflection cubemap placed in the level covers a surface, that
 *   cubemap, and the level's one global cubemap only where none does (gameReflections.ts);
 * - Sigma Stadium places one: a Forge "Reflection Volume" at the court's middle, 0.75 game units over the floor. Its
 *   extents in the map's file are 125 by 125 units wide and 1 unit up, 1 unit down: a box over the whole court whose
 *   top is 5.33 m over the floor. The court's file carries it as `environment.reflectionVolumes` (its place and its
 *   box, in the file's axes and meters).
 *
 * MEASURED (the game's own pictures of the court, three camera angles, their floor laid out top-down): the floor
 * shows one soft sky-blue patch about 8 m across, 10 to 13 m from the court's middle toward the camera, and it is
 * where a mirror would show something hanging 5 to 7 m over the middle, a little to the sun's side. That is what a
 * cubemap fitted to this box does: a ray leaving the floor meets the box's top 5.33 m up almost wherever it goes (the
 * box is 381 m wide), and the cubemap is read toward that point from where it was drawn, 3 m under the top. Straight
 * up in the cubemap is read at the mirror point of the middle of the box's top; 8 m from it the cubemap is read
 * 21 degrees over its horizon already, at the walls and cliffs it was drawn with. So the whole sky is squeezed into
 * one patch, and the rest of the floor mirrors the court's captured surroundings, not the sky.
 *
 * INFERRED:
 * - that the game fits a volume's cubemap to its box (the patch's place is the evidence; the shader's code for it was
 *   not read), and that the two 1s are the box's reach up and down;
 * - what the cubemap holds: the court as it stands, drawn from the volume's place with its sky, its light bridges and
 *   its lights, without what moves (the code that fills it was not read), without the atmospheric fog
 *   (`GAME_VOLUME_FOG`): the game's fog is a pass over the finished frame, which a cubemap's drawing would not have.
 *
 * EXACT too: its levels and their blur are the game's own (gameCubeFilter.ts). The sky in it has its sun, the disc and
 * the glare round it: nothing in the game's capture leaves them out. Its filter is what keeps them from showing as a
 * bright spot in the middle of the floor's patch.
 *
 * Outside the volume the level's global cubemap alone is mirrored (gameCubemap.ts).
 */
import { GAME_SKY_REACH, PROBE_LIGHT, SKY_VISIBILITY } from './gameAmbient';
import { CUBE_LEVEL_GLSL } from './gameCubeFilter';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Triple = [number, number, number];

/** A Forge Reflection Volume as a court's file carries it: where its cubemap is drawn from and its box, in the file's own axes and meters. */
export interface GameReflectionVolume { readonly position: Triple, readonly min: Triple, readonly max: Triple }

/**
 * How much of the volume's cubemap a surface mirrors, whichever way it faces. EXACT (the reflection pass, compute shader
 * shbc -1074107663): a cubemap the map places is taken without the sky's visibility, which dims the level's global one
 * alone. MEASURED, its cause not known: a half. At it the court's base walls, all metal, come to 1.05 to 1.16 of the
 * game's in two of its pictures, on red, green and blue alike; at 1 they are about twice too bright. It is not the
 * camera's exposure: the game captures a cubemap at an exposure of 1 (0x1406576b8, 0x1422e50a9).
 */
export const GAME_VOLUME_REACH = 0.5;
/**
 * EXACT (the same pass, and the map file's schema): a surface nearer to a face of the volume's box than its blend distance,
 * 0.5 of the game's units unless a map sets another, mirrors that much less of its cubemap, through a smoothstep, and the
 * level's global cubemap for the rest. Sigma Stadium's floor lies 0.25 over its box's bottom: it takes half. In meters.
 */
export const VOLUME_BLEND = 0.5 * 3.048;
/**
 * FITTED, for a court whose file carries no light probes: what a surface facing up mirrors of the volume's cubemap, and
 * 0.6 + 0.4 x the normal's rise of it for another facing. The rest of such a court's light is fitted without this
 * (gameAmbient.ts's GAME_SKY_REACH), so it keeps the look it was fitted to.
 */
export const VOLUME_REACH_WITHOUT_PROBES = GAME_SKY_REACH * SKY_VISIBILITY.depthNear;
/** Inferred: whether the volume's cubemap is drawn through the atmospheric fog (see the top). */
export const GAME_VOLUME_FOG = false;
/**
 * EXACT (0x142a558b8, 0x1428ef090, 0x140b734f0): when Forge bakes a map's cubemaps it draws one more than the map's volumes,
 * from 100 of the game's units over its origin, and that one takes the place of the level's global cubemap: what every
 * surface outside the volumes mirrors, by the sky's visibility there. In meters.
 */
export const BAKED_CUBEMAP_HEIGHT = 100 * 3.048;
/** The scene is drawn this many times with the court in it before the cubemap is: its pictures and shaders are the GPU's by then. */
export const VOLUME_AFTER_FRAMES = 2;
/** The volume's name in a lit material's program cache key (joinShader). */
export const VOLUME_PATCH = 'game-reflection-volume';

const triple = (v: unknown): v is Triple => Array.isArray(v) && v.length === 3 && v.every(n => typeof n === 'number' && Number.isFinite(n));

/** The map's reflection volumes as a court's file carries them (`environment.reflectionVolumes`): those with a place and a box that holds it. */
export function readGameReflectionVolumes(environment: unknown): GameReflectionVolume[] {
  const raw = (environment as { reflectionVolumes?: unknown } | null)?.reflectionVolumes;
  if (!Array.isArray(raw)) return [];
  return raw.flatMap((volume: { position?: unknown, min?: unknown, max?: unknown } | null) => {
    const { position, min, max } = volume ?? {};
    if (!triple(position) || !triple(min) || !triple(max)) return [];
    const holds = position.every((v, axis) => min[axis] < v && v < max[axis]);
    return holds ? [{ position: [...position] as Triple, min: [...min] as Triple, max: [...max] as Triple }] : [];
  });
}

/** A volume in the scene's axes: its box round the corners of the file's, turned and moved as the court's model is. */
export function volumeInScene(THREE: Three, court: Object3D, volume: GameReflectionVolume): GameReflectionVolume {
  court.updateWorldMatrix(true, false);
  const box = new THREE.Box3();
  for (const x of [volume.min[0], volume.max[0]]) for (const y of [volume.min[1], volume.max[1]]) for (const z of [volume.min[2], volume.max[2]]) {
    box.expandByPoint(court.localToWorld(new THREE.Vector3(x, y, z)));
  }
  return { position: court.localToWorld(new THREE.Vector3(...volume.position)).toArray(), min: box.min.toArray(), max: box.max.toArray() };
}

/** three.js's line that reads the surroundings for a reflection, in its standard shader's `getIBLRadiance`. */
export const VOLUME_LINE = 'vec4 envMapColor = textureLod( envMap, envMapRotation * reflectVec, roughnessToMip( roughness ) );';
/** The chunk that line is in. */
export const VOLUME_CHUNK = 'envmap_physical_pars_fragment';
export const VOLUME_UNIFORMS = /* glsl */ `
${PROBE_LIGHT}uniform samplerCube gameVolumeMap;
uniform vec3 gameVolumeMin, gameVolumeMax, gameVolumeAt;
uniform float gameVolumeOn, gameVolumeReach, gameVolumeReachUnlit;
`;
/**
 * Inside the volume's box the reflection is read from the volume's cubemap, fitted to the box: toward the point where
 * the reflected ray leaves the box, from where the cubemap was drawn. Outside it, three.js's own line.
 */
export const VOLUME_GLSL = /* glsl */ `vec4 envMapColor;
			vec3 gameWorld = cameraPosition + ( vec4( - vViewPosition, 0.0 ) * viewMatrix ).xyz;
			if ( gameVolumeOn > 0.5 && all( greaterThan( gameWorld, gameVolumeMin ) ) && all( lessThan( gameWorld, gameVolumeMax ) ) ) {
				vec3 gameAway = sign( reflectVec ) * max( abs( reflectVec ), vec3( 0.000001 ) );
				vec3 gameReach = ( mix( gameVolumeMin, gameVolumeMax, step( 0.0, reflectVec ) ) - gameWorld ) / gameAway;
				vec3 gameLeaves = gameWorld + reflectVec * min( min( gameReach.x, gameReach.y ), gameReach.z );
				envMapColor = textureLod( gameVolumeMap, normalize( gameLeaves - gameVolumeAt ), ${CUBE_LEVEL_GLSL} );
				if ( gameProbeLight.a >= 0.0 ) {
					vec3 gameInside = clamp( min( gameWorld - gameVolumeMin, gameVolumeMax - gameWorld ) / ${VOLUME_BLEND.toFixed(3)}, 0.0, 1.0 );
					float gameShare = smoothstep( 0.0, 1.0, gameInside.x * gameInside.y * gameInside.z );
					envMapColor.rgb = mix( gameProbeLight.a * textureLod( envMap, envMapRotation * reflectVec, roughnessToMip( roughness ) ).rgb, gameVolumeReach * envMapColor.rgb, gameShare );
				} else {
					envMapColor.rgb *= gameVolumeReachUnlit * ( 0.6 + 0.4 * transformDirectionByInverseViewMatrix( normal, viewMatrix ).y );
				}
			} else {
				envMapColor = textureLod( envMap, envMapRotation * reflectVec, roughnessToMip( roughness ) );
			}`;

/** The uniforms the volume's reflections read: off, with no cubemap, until one is drawn (showVolume). */
export function gameVolumeUniforms(THREE: Three) {
  return {
    gameVolumeMap: { value: null as InstanceType<Three['Texture']> | null },
    gameVolumeMin: { value: new THREE.Vector3() },
    gameVolumeMax: { value: new THREE.Vector3() },
    gameVolumeAt: { value: new THREE.Vector3() },
    gameVolumeOn: { value: 0 },
    gameVolumeReach: { value: GAME_VOLUME_REACH }, gameVolumeReachUnlit: { value: VOLUME_REACH_WITHOUT_PROBES },
  };
}
export type GameVolumeUniforms = ReturnType<typeof gameVolumeUniforms>;

/** The volume's cubemap and its box (the scene's axes) for the materials that read them; null takes them away. */
export function showVolume(uniforms: GameVolumeUniforms, cubemap: InstanceType<Three['Texture']> | null, volume: GameReflectionVolume | null) {
  uniforms.gameVolumeMap.value = cubemap;
  uniforms.gameVolumeOn.value = cubemap && volume ? 1 : 0;
  if (!volume) return;
  uniforms.gameVolumeMin.value.set(...volume.min);
  uniforms.gameVolumeMax.value.set(...volume.max);
  uniforms.gameVolumeAt.value.set(...volume.position);
}

/**
 * Every lit standard material under `root` mirrors the volume's cubemap where it lies in the volume's box (its own
 * shader joined first). `uniforms` are shared by all. A shader that is not three.js's own (no such line) is left.
 */
export function withGameReflectionVolume(THREE: Three, root: Object3D, uniforms: GameVolumeUniforms, ready: WeakSet<Material>) {
  const chunk = THREE.ShaderChunk[VOLUME_CHUNK];
  if (!chunk.includes(VOLUME_LINE)) return;
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
      ready.add(material);
      joinShader(material, VOLUME_PATCH, shader => {
        const include = `#include <${VOLUME_CHUNK}>`;
        if (!shader.fragmentShader.includes(include)) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = VOLUME_UNIFORMS + shader.fragmentShader.replace(include, chunk.replace(VOLUME_LINE, VOLUME_GLSL));
      });
    }
  });
}

/**
 * Draws with only the lights and `kept` showing among what stands in the scene itself (the court and its sky: not the
 * players, the ball or the marks on the floor), and shows the rest again after, whatever the drawing does.
 */
export function withTheCourtAlone<T>(scene: Object3D, kept: ReadonlySet<Object3D>, draw: () => T): T {
  const hidden = scene.children.filter(child => child.visible && !kept.has(child) && !(child as { isLight?: boolean }).isLight);
  for (const child of hidden) child.visible = false;
  try {
    return draw();
  } finally {
    for (const child of hidden) child.visible = true;
  }
}

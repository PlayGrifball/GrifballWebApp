/**
 * Halo Infinite's reflections on the real court's metal: what its Forerunner walls and towers mirror, and how much.
 *
 * A Forerunner piece is metal through and through (its swatches' metallic is 1): it has no diffuse color of its own, in
 * the game as in three.js, and all it shows is what it mirrors.
 *
 * EXACT (the game's shaders and its registered tunables):
 * - the sky's ambient light gives a metal nothing. The indirect irradiance pass (pixel shader shbc 975957751) lights
 *   `albedo x (1 - metal)` with it, and adds a specular share of the same light (irradiance x roughness x Fresnel x
 *   specular occlusion) only when `ddgiContributesToSpecular` is set, which is the render tunable
 *   "IndirectLightingContributesToSpecular", registered off (0x140196f90);
 * - a metal's ambient look comes from the deferred reflection pass instead (compute shaders shbc -1074107663 and its
 *   kin, cbCubemapConstants): the reflection cubemaps placed in the level, picked per screen cluster and blended, and
 *   for what they leave uncovered one global cubemap times the sky's visibility and the level's cubemap tint;
 * - both passes take the reflection through a Fresnel term that rises, at a grazing angle, to max(1 - roughness, F0)
 *   and no further: F0 + (max(1 - roughness, F0) - F0) x (1 - n.v)^5. A rough surface never turns into a mirror at a
 *   low angle. three.js's rises to 1 whatever the roughness, so every lit standard material of the court has its
 *   reflections' grazing value set to the game's (`withGameGrazing`).
 *
 * MEASURED (the game's own pictures of Sigma Stadium against this scene's, the same pixels, linear): mirroring the
 * game's sky alone (replayScene.ts's GAME_SKY_REFLECTION), the court's metal base walls come to 0.5 to 0.9 of the
 * game's, shortest on red. Drawing the court's surroundings from the map's Forge Reflection Volume for them to mirror
 * was tried and is not done: the walls then mirror the floor, 3 to 5 times brighter than the game's.
 *
 * Not read: what the game's cubemaps hold on a Forge map (the code that fills them), its roughness to mip mapping, and
 * the default material's variant of the reflection shader (the Fresnel term above is the indirect pass's and the
 * variants' read).
 */
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;

/** The grazing reflections' name in a lit material's program cache key. */
export const GRAZING_PATCH = 'game-grazing';
/** Where the reflections of the surroundings are worked out in three.js's standard shader, after its lights'. */
export const GRAZING_AT = '#include <lights_fragment_end>';
/**
 * Exact: what the reflections' Fresnel term rises to at a grazing angle, max(1 - roughness, F0) (F0: the specular
 * color, the base color's share of it by the metalness), in place of three.js's 1. `gameGrazing` 0 leaves three.js's.
 */
export const GRAZING_GLSL = /* glsl */ `{
	vec3 gameF0 = mix( material.specularColor, diffuseColor.rgb, metalnessFactor );
	float gameF90 = max( 1.0 - roughnessFactor, max( gameF0.r, max( gameF0.g, gameF0.b ) ) );
	material.specularF90 = mix( material.specularF90, gameF90, gameGrazing );
}
`;

/** The uniform the grazing reflections read: 1 as the game's, 0 as three.js's (when the game's sky goes). */
export function gameGrazingUniforms() {
  return { gameGrazing: { value: 1 } };
}

/**
 * Every lit standard material under `root` mirrors its surroundings as the game does at a grazing angle (its own
 * shader joined first): the direct lights' highlights, worked out before, keep three.js's term. `uniforms` are shared
 * by all.
 */
export function withGameGrazing(root: Object3D, uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material>) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
      ready.add(material);
      joinShader(material, GRAZING_PATCH, shader => {
        if (!shader.fragmentShader.includes(GRAZING_AT)) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = `uniform float gameGrazing;\n${shader.fragmentShader.replace(GRAZING_AT, `${GRAZING_GLSL}${GRAZING_AT}`)}`;
      });
    }
  });
}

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
 * - both passes, and the deferred sun (compute shaders shbc 2025529480 and 1980331037, the default material's), take
 *   their specular light through a Fresnel term that rises, at a grazing angle, to max(1 - roughness, F0) and no
 *   further: F0 + (max(1 - roughness, F0) - F0) x (1 - cos)^5. A rough surface never turns into a mirror at a low
 *   angle. three.js's rises to 1 whatever the roughness;
 * - the sun lights a metal's base color not at all (diffuse = albedo x (1 - metal)): its light on a metal is its
 *   highlight alone, F x GGX with F0 the base color, and that highlight is several times three.js's (HIGHLIGHT_GLSL:
 *   the game's geometry term has no 1 / (4 n.l n.v)). It is what lights a tower's sunlit face: before, that face came
 *   to (0.07, 0.13, 0.20) where the game's own picture has (0.20, 0.22, 0.26), linear.
 *
 * Every lit standard material of the court takes both terms (`withGameGrazing`).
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

/** The game's specular terms' name in a lit material's program cache key. */
export const GRAZING_PATCH = 'game-grazing';
/** Where three.js's standard shader has its material ready, before any light: the Fresnel term's grazing value is set here. */
export const GRAZING_AT = '#include <lights_physical_fragment>';
/** Where three.js's standard shader declares how a light is taken (its RE_Direct_Physical): the game's is put round it. */
export const HIGHLIGHT_AT = '#include <lights_physical_pars_fragment>';
/**
 * Exact: what the Fresnel term rises to at a grazing angle, max(1 - roughness, F0) (F0: the specular color, the base
 * color's share of it by the metalness), in place of three.js's 1: in the lights' highlights and in the reflections of
 * the surroundings alike. `gameGrazing` 0 leaves three.js's.
 */
export const GRAZING_GLSL = /* glsl */ `
{
	vec3 gameF0 = mix( material.specularColor, diffuseColor.rgb, metalnessFactor );
	float gameF90 = max( 1.0 - roughnessFactor, max( gameF0.r, max( gameF0.g, gameF0.b ) ) );
	material.specularF90 = mix( material.specularF90, gameF90, gameGrazing );
}
`;
/**
 * Exact: a light's highlight with the game's geometry term in place of three.js's. Both are F x D x V of the same GGX
 * D (alpha = roughness^2) on a light of the same strength (the game's value, pi times it in three.js, whose D divides
 * by pi); the game's V is 1 / ((n.l (1 - k) + k) (n.v (1 - k) + k)), k = ((1 + roughness) / 2)^2, where three.js's
 * (Smith, height-correlated) comes to about 1 / (4 n.l n.v): the game's highlight is about 4 times three.js's seen and
 * lit head on, 2.8 times at 45 degrees. three.js's own function is kept under another name and its highlight scaled
 * by the two terms' ratio.
 */
export const HIGHLIGHT_GLSL = /* glsl */ `
#define RE_Direct_Physical RE_Direct_PhysicalOfThree
${HIGHLIGHT_AT}
#undef RE_Direct_Physical
void RE_Direct_Physical( const in IncidentLight directLight, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in PhysicalMaterial material, inout ReflectedLight reflectedLight ) {
	vec3 gameBefore = reflectedLight.directSpecular;
	RE_Direct_PhysicalOfThree( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
	float gameNL = saturate( dot( geometryNormal, directLight.direction ) ), gameNV = saturate( dot( geometryNormal, geometryViewDir ) );
	float gameK = pow2( 0.5 + 0.5 * material.roughness );
	float gameV = 1.0 / max( ( gameNL * ( 1.0 - gameK ) + gameK ) * ( gameNV * ( 1.0 - gameK ) + gameK ), EPSILON );
	float gameOver = gameV / max( V_GGX_SmithCorrelated( pow2( material.roughness ), gameNL, gameNV ), EPSILON );
	reflectedLight.directSpecular = gameBefore + ( reflectedLight.directSpecular - gameBefore ) * mix( 1.0, gameOver, gameGrazing );
}
`;

/** The uniform the game's specular terms read: 1 as the game's, 0 as three.js's (when the game's sky goes). */
export function gameGrazingUniforms() {
  return { gameGrazing: { value: 1 } };
}

/**
 * Every lit standard material under `root` takes the game's specular terms (its own shader joined first): the
 * Fresnel term's grazing value, and the lights' highlights' geometry term. `uniforms` are shared by all.
 */
export function withGameGrazing(root: Object3D, uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material>) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
      ready.add(material);
      joinShader(material, GRAZING_PATCH, shader => {
        if (!shader.fragmentShader.includes(GRAZING_AT) || !shader.fragmentShader.includes(HIGHLIGHT_AT)) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = 'uniform float gameGrazing;\n' + shader.fragmentShader.replace(HIGHLIGHT_AT, HIGHLIGHT_GLSL).replace(GRAZING_AT, GRAZING_AT + GRAZING_GLSL);
      });
    }
  });
}

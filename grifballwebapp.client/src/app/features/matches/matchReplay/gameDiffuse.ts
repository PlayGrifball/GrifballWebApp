/**
 * Halo Infinite's diffuse light from its sun and its lights, where it is less than three.js's.
 *
 * EXACT (the game's deferred sun shader and its local lights', which name the same terms): a light of value S on a
 * surface of albedo A gives
 *
 *   diffuse = A x S x N.L x (1 - F) x (1 - r / 3) x Disney
 *   F       = F0 + (max(1 - r, F0') - F0') x (1 - L.H)^5        F0' = F0, at most 1 - r
 *   Disney  = (1 + (1 - N.L)^5 x d) x (1 + (1 - N.V)^5 x d)     d = r x (2 L.H^2 + 0.5) - 1
 *
 * r the surface's roughness. three.js's has the N.L and a (1 - F) of its own; it has neither (1 - r / 3) nor the
 * Disney term, which both take light away: a fifth to a quarter of it on a rough rock.
 *
 * EXACT for a surface that is part metal too (the default material's variant, shbc 1980331037): F0 is the blend of the
 * plain 0.04 at most and the base color by the metalness, by channel, and the highlight takes the same F, so a surface
 * 70% metal loses (1 - 0.57) of its diffuse sun light where three.js's loses (1 - 0.04).
 * MEASURED (the game's own pictures of Sigma Stadium's floor, 70% metal, roughness 0.1 to 0.35, against this scene's
 * with each light switched off in turn, linear light): the game's floor takes 0.33 to 0.40 of the sun's diffuse light
 * three.js gives it, and all of the sky's ambient light. These terms come to 0.38 there: (1 - 0.57) x 0.93 x 0.95.
 *
 * EXACT too: a surface's roughness is its maps' alone (the default material's shader, shbc 1172209746, and the sun's).
 * three.js adds to it how much the geometry's normal turns from one pixel to the next (its geometryRoughness), which on
 * a narrow bevel is most of a whole unit: a dark block's edges caught the sun as pale dotted lines the game does not have.
 *
 * Not done: the game's wrapped diffuse (its subsurface materials).
 */
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;

/** The diffuse light's name in a lit material's program cache key (joinShader). */
export const DIFFUSE_PATCH = 'game-diffuse';
/** three.js's chunk with its standard material's direct light, and the line that adds the diffuse part. */
export const DIFFUSE_CHUNK = 'lights_physical_pars_fragment';
export const DIFFUSE_LINE = 'reflectedLight.directDiffuse += irradiance * diffuseBRDF * ( 1.0 - F );';
/** The game's terms in that line's place; `gameDiffuse` 0 (a material that is not the court's) leaves three.js's. */
export const DIFFUSE_GLSL = /* glsl */ `float gameRough = material.roughness;
	float gameNV = saturate( dot( geometryNormal, geometryViewDir ) );
	float gameRetro = gameRough * ( 2.0 * dotVH * dotVH + 0.5 ) - 1.0;
	float gameDisney = ( 1.0 + pow( 1.0 - dotNL, 5.0 ) * gameRetro ) * ( 1.0 + pow( 1.0 - gameNV, 5.0 ) * gameRetro );
	vec3 gameF0 = min( material.specularColorBlended, vec3( 1.0 - gameRough ) );
	vec3 gameF = material.specularColorBlended + ( max( vec3( 1.0 - gameRough ), gameF0 ) - gameF0 ) * pow( 1.0 - dotVH, 5.0 );
	reflectedLight.directDiffuse += irradiance * diffuseBRDF * mix( 1.0 - F, ( 1.0 - min( gameF, vec3( 1.0 ) ) ) * ( 1.0 - gameRough / 3.0 ) * gameDisney, gameDiffuse );`;
/** three.js's chunk that sets a surface's roughness up, and the line that adds the geometry's to it: left out where `gameDiffuse` is 1. */
export const ROUGHNESS_CHUNK = 'lights_physical_fragment';
export const ROUGHNESS_LINE = 'material.roughness += geometryRoughness;';
export const ROUGHNESS_GLSL = 'material.roughness += geometryRoughness * ( 1.0 - gameDiffuse );';
export const DIFFUSE_UNIFORM = 'uniform float gameDiffuse;\n';

/**
 * three.js's standard direct light with the game's diffuse terms beside its own, for every material made after: the
 * chunk itself, as the game's lights' falloff is (gameLights.ts), so whatever else joins a material's shader finds the
 * chunk's include where it was. A shader that does not name `gameDiffuse` reads it as 0: three.js's own. False when
 * the chunk is not the one this was written against.
 */
export function withGameDiffuseChunk(THREE: Three): boolean {
  const chunk = THREE.ShaderChunk[DIFFUSE_CHUNK];
  if (chunk.includes(DIFFUSE_GLSL)) return true;
  if (!chunk.includes(DIFFUSE_LINE)) return false;
  THREE.ShaderChunk[DIFFUSE_CHUNK] = DIFFUSE_UNIFORM + chunk.replace(DIFFUSE_LINE, DIFFUSE_GLSL);
  THREE.ShaderChunk[ROUGHNESS_CHUNK] = THREE.ShaderChunk[ROUGHNESS_CHUNK].replace(ROUGHNESS_LINE, ROUGHNESS_GLSL);
  return true;
}

/** The uniform the diffuse light reads: 1 the game's, 0 three.js's (when the game's sky goes). */
export function gameDiffuseUniforms() {
  return { gameDiffuse: { value: 1 } };
}

/**
 * Every lit standard material under `root` takes its sun's and its lights' diffuse light as the game gives it (its
 * own shader joined first): the uniform alone, the terms being in three.js's chunk (withGameDiffuseChunk).
 * `uniforms` are shared by all.
 */
export function withGameDiffuse(root: Object3D, uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material>) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
      ready.add(material);
      joinShader(material, DIFFUSE_PATCH, shader => { Object.assign(shader.uniforms, uniforms); });
    }
  });
}

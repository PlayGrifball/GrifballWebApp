/**
 * Halo Infinite's light from its sun and its lights on a surface: its diffuse part and its highlight, where they are not three.js's.
 *
 * EXACT (the game's deferred sun shader and its local lights', which name the same terms): a light of value S on a
 * surface of albedo A gives
 *
 *   diffuse = A x S x N.L x (1 - F) x (1 - r / 3) x Disney
 *   F       = F0 + (max(1 - r, F0') - F0') x (1 - L.H)^5        F0' = F0, at most 1 - r
 *   Disney  = (1 + (1 - N.L)^5 x d) x (1 + (1 - N.V)^5 x d)     d = r x (2 L.H^2 + 0.5) - 1
 *
 *   specular = S x F x N.L x a / ((N.H^2 (a - 1) + 1)^2 x (k + N.L (1 - k)) x (k + N.V (1 - k)))     a = r^4, k = ((1 + r) / 2)^2
 *
 * r the surface's roughness. three.js's diffuse has the N.L and a (1 - F) of its own; it has neither (1 - r / 3) nor
 * the Disney term, which both take light away: a fifth to a quarter of it on a rough rock. The game's highlight is
 * GGX's without its 1 / pi (a game light value is pi times three.js's, as for the diffuse light) and with its own
 * visibility term in place of three.js's, which is about a quarter of it: the game's highlight is some three times
 * three.js's, so a glossy floor seen toward the sun is far brighter than seen away from it.
 *
 * INFERRED: F0 for a surface that is part metal. The shader's listing was read for its plain materials, whose F0 is
 * 0.04 at most; a metal's share of the specular color (three.js's blend of 0.04 and the base color by the metalness) is
 * taken here to stand in the same place, so a surface 70% metal loses (1 - 0.57) of its diffuse sun light where
 * three.js's loses (1 - 0.04).
 * MEASURED (the game's own pictures of Sigma Stadium's floor, 70% metal, roughness 0.1 to 0.35, against this scene's
 * with each light switched off in turn, linear light): the game's floor takes 0.33 to 0.40 of the sun's diffuse light
 * three.js gives it, and all of the sky's ambient light. These terms come to 0.38 there: (1 - 0.57) x 0.93 x 0.95.
 * Seen toward the sun from high up (the game's picture 20) the game's floor is 0.8 to 2.9, white hot, where the sun's
 * light alone gives ours 0.65 of that with three.js's highlight.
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
/** three.js's chunk with its standard material's direct light, and the lines that add the diffuse part and the highlight. */
export const DIFFUSE_CHUNK = 'lights_physical_pars_fragment';
export const DIFFUSE_LINE = 'reflectedLight.directDiffuse += irradiance * diffuseBRDF * ( 1.0 - F );';
export const HIGHLIGHT_LINE = 'reflectedLight.directSpecular += irradiance * specularBRDF * material.multiScatteringCompensation;';
/**
 * The game's highlight in that line's place (`irradiance` is N.L x the light, pi times the game's value);
 * `gameDiffuse` 0 leaves three.js's.
 */
export const HIGHLIGHT_GLSL = /* glsl */ `vec3 gameHalf = normalize( directLight.direction + geometryViewDir );
	float gameNH = saturate( dot( geometryNormal, gameHalf ) ), gameLH = saturate( dot( directLight.direction, gameHalf ) );
	float gameA = pow4( material.roughness ), gameK = pow2( ( 1.0 + material.roughness ) / 2.0 );
	vec3 gameSpecF0 = min( material.specularColorBlended, vec3( 1.0 - material.roughness ) );
	vec3 gameSpecF = material.specularColorBlended + ( max( vec3( 1.0 - material.roughness ), gameSpecF0 ) - gameSpecF0 ) * pow( 1.0 - gameLH, 5.0 );
	float gameLobe = gameA / ( pow2( gameNH * gameNH * ( gameA - 1.0 ) + 1.0 ) * ( gameK + dotNL * ( 1.0 - gameK ) ) * ( gameK + saturate( dot( geometryNormal, geometryViewDir ) ) * ( 1.0 - gameK ) ) );
	reflectedLight.directSpecular += mix( irradiance * specularBRDF * material.multiScatteringCompensation, irradiance * RECIPROCAL_PI * min( gameSpecF, vec3( 1.0 ) ) * gameLobe, gameDiffuse );`;
/** The game's terms in that line's place; `gameDiffuse` 0 (a material that is not the court's) leaves three.js's. */
export const DIFFUSE_GLSL = /* glsl */ `float gameRough = material.roughness;
	float gameNV = saturate( dot( geometryNormal, geometryViewDir ) );
	float gameRetro = gameRough * ( 2.0 * dotVH * dotVH + 0.5 ) - 1.0;
	float gameDisney = ( 1.0 + pow( 1.0 - dotNL, 5.0 ) * gameRetro ) * ( 1.0 + pow( 1.0 - gameNV, 5.0 ) * gameRetro );
	vec3 gameF0 = min( material.specularColorBlended, vec3( 1.0 - gameRough ) );
	vec3 gameF = material.specularColorBlended + ( max( vec3( 1.0 - gameRough ), gameF0 ) - gameF0 ) * pow( 1.0 - dotVH, 5.0 );
	reflectedLight.directDiffuse += irradiance * diffuseBRDF * mix( 1.0 - F, ( 1.0 - min( gameF, vec3( 1.0 ) ) ) * ( 1.0 - gameRough / 3.0 ) * gameDisney, gameDiffuse );`;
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
  if (!chunk.includes(DIFFUSE_LINE) || !chunk.includes(HIGHLIGHT_LINE)) return false;
  THREE.ShaderChunk[DIFFUSE_CHUNK] = DIFFUSE_UNIFORM + chunk.replace(DIFFUSE_LINE, DIFFUSE_GLSL).replace(HIGHLIGHT_LINE, HIGHLIGHT_GLSL);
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

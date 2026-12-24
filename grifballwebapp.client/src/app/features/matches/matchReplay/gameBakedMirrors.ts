/**
 * What a Forge map's surfaces mirror once its light is baked: the cubemaps the game draws of the map itself. For a court
 * whose file carries the map's light probes (gameProbes.ts); one without them keeps the look its light was fitted to
 * (gameReflectionVolume.ts, gameCubemap.ts).
 *
 * EXACT (Halo Infinite's code and shaders; addresses are the executable's, 6.10026.19225.0):
 * - Forge draws one cubemap from each Reflection Volume of the map (0x142a55720), and one more, from 100 of the game's
 *   units over the map's origin (0x142a558b8). That one takes the place of the level's authored global cubemap, a dusk
 *   landscape, for every surface no volume covers (0x140b734f0);
 * - nothing in a capture mirrors anything: the whole reflection pass is skipped for its view (0x141f65607). A metal floor
 *   or wall is close to black in it, but for the sun and the lights on it;
 * - a capture has both fogs: the volumetric one leaves out only its picture of the frame before (0x140659d70). It is drawn
 *   at an exposure of 1, into faces of 128 pixels, and blurred by the game's own filter (gameCubeFilter.ts);
 * - a surface mirrors a volume's cubemap by smoothstep(how deep it lies inside the box / the volume's blend distance, the
 *   three axes multiplied), and the one over the map for the rest, times the sky's visibility squared. The volume's part
 *   takes no visibility (compute shader shbc 673807976, the default material's). A volume's intensity is 1 and its blend
 *   distance 0.5 units unless the map says otherwise; Sigma Stadium's does not. Its court's floor lies 0.25 units over
 *   its box's bottom: it takes half of each;
 * - the ray is the plain mirror direction, and what comes back is multiplied by the Fresnel term alone (MIRRORED_GLSL),
 *   where three.js bends the ray to the normal and takes a rough surface's lost light into account;
 * - contact shading dims it by 1 + 0.8 x (the screen's occlusion - 1), without the material's own (gameAo.ts).
 *
 * Not here: the game's screen-space reflections, which replace the cubemaps where a ray meets something on the screen.
 */
import { GAME_SKY_REACH, PROBE_LIGHT, SKY_VISIBILITY } from './gameAmbient';
import { CUBE_LEVEL_GLSL } from './gameCubeFilter';
import { GameVolumeUniforms, VOLUME_CHUNK, VOLUME_LINE } from './gameReflectionVolume';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Texture = InstanceType<Three['Texture']>;

/**
 * MEASURED, its cause not known: how much of its cubemaps a surface mirrors, the volume's and the map's alike. By the code
 * read so far it is 1: a capture is drawn at an exposure of 1, the level's reflection intensity and cubemap tint are 1. In
 * the game's own pictures (20 cameras, their exposure divided out) three kinds of surface ask for the same half: the
 * court's floor for 0.41, its towers for 0.43 in the shade and 0.45 in the sun; its base walls, by themselves, for 0.5.
 * What shows the open sky asks for more: the floor's blue patch and the lake for about 1. So it may stand for
 * surroundings that are too bright in our captures, not for the mirrors' strength.
 */
export const BAKED_REACH = 0.5;
/** Exact: how high over the map's origin the cubemap of the whole map is drawn, in meters. */
export const BAKED_CUBEMAP_HEIGHT = 100 * 3.048;
/** Exact: a volume's blend distance, in meters. */
export const VOLUME_BLEND = 0.5 * 3.048;
/** The mirrors' name in a lit material's program cache key (joinShader). */
export const BAKED_PATCH = 'game-baked-mirrors';

const { depthNear, depthFar, depthNearAt, depthFarAt } = SKY_VISIBILITY;
/** GLSL: the mirrors' uniforms. GAME_PROBE_DEPTH is the sky visibility's scalar by the distance to the camera, as gameProbes.ts has multiplied it in; GAME_BAKED_MIRRORS tells the water's shader to give the lake its own visibility. */
export const BAKED_UNIFORMS = /* glsl */ `
${PROBE_LIGHT}#define GAME_BAKED_MIRRORS
#define GAME_PROBE_DEPTH mix( ${depthNear.toFixed(1)}, ${depthFar.toFixed(1)}, clamp( ( length( vViewPosition ) / 3.048 - ${depthNearAt.toFixed(1)} ) / ${(depthFarAt - depthNearAt).toFixed(1)}, 0.0, 1.0 ) )
uniform samplerCube gameVolumeMap, gameMapMap;
uniform vec3 gameVolumeMin, gameVolumeMax, gameVolumeAt;
uniform float gameVolumeOn, gameBakedReach;
`;
/**
 * In place of three.js's one line that reads the scene's surroundings, which these materials then read nowhere: they
 * take no more textures than before. Until the light probes are unpacked the sky's visibility is its fitted stand-in.
 */
export const BAKED_GLSL = /* glsl */ `vec4 envMapColor = vec4( 1.0 );
			{
				vec3 gameWorld = cameraPosition + ( vec4( - vViewPosition, 0.0 ) * viewMatrix ).xyz;
				vec3 gameRay = transformDirectionByInverseViewMatrix( reflect( - viewDir, normal ), viewMatrix );
				float gameLevel = ${CUBE_LEVEL_GLSL};
				float gameSeen = ${GAME_SKY_REACH.toFixed(2)} * ( 0.6 + 0.4 * transformDirectionByInverseViewMatrix( normal, viewMatrix ).y );
				// The probes' visibility without the scalar by distance, which is the ambient light's alone
				gameSeen = gameProbeLight.a >= 0.0 ? gameProbeLight.a / GAME_PROBE_DEPTH : gameSeen * gameSeen;
				envMapColor.rgb = gameSeen * textureLod( gameMapMap, gameRay, gameLevel ).rgb;
				vec3 gameInside = clamp( min( gameWorld - gameVolumeMin, gameVolumeMax - gameWorld ) / ${VOLUME_BLEND.toFixed(3)}, 0.0, 1.0 );
				float gameShare = gameVolumeOn * smoothstep( 0.0, 1.0, gameInside.x * gameInside.y * gameInside.z );
				if ( gameShare > 0.0 ) {
					vec3 gameAway = sign( gameRay ) * max( abs( gameRay ), vec3( 0.000001 ) );
					vec3 gameReach = ( mix( gameVolumeMin, gameVolumeMax, step( 0.0, gameRay ) ) - gameWorld ) / gameAway;
					vec3 gameLeaves = gameWorld + gameRay * min( min( gameReach.x, gameReach.y ), gameReach.z );
					envMapColor.rgb = mix( envMapColor.rgb, textureLod( gameVolumeMap, normalize( gameLeaves - gameVolumeAt ), gameLevel ).rgb, gameShare );
				}
				envMapColor.rgb *= gameBakedReach;
			}`;
/** three.js's line of the same chunk that reads the surroundings' diffuse light, which the game's sky light replaces (gameAmbient.ts). */
export const DIFFUSE_LINE = 'vec4 envMapColor = textureLod( envMap, envMapRotation * worldNormal, ENVMAP_MAX_LOD );';
/** Where three.js's standard shader has taken all its light from round it. */
export const MIRRORED_AT = '#include <lights_fragment_end>';
/** The mirrored light by the game's Fresnel term: c = min(F0, 1 - r) + max(F0 - (1 - r), 0) (1 - r) for what is no metal, rising to max(1 - r, F). */
export const MIRRORED_GLSL = /* glsl */ `${MIRRORED_AT}
#if defined( USE_ENVMAP ) && defined( RE_IndirectSpecular ) && defined( STANDARD )
	{
		float gameSmooth = 1.0 - min( material.roughness, 0.99 );
		vec3 gameF = min( material.specularColorBlended, vec3( gameSmooth ) );
		gameF = mix( gameF + ( material.specularColorBlended - gameF ) * gameSmooth, material.specularColorBlended, material.metalness );
		gameF += ( max( vec3( gameSmooth ), gameF ) - gameF ) * pow( 1.0 - saturate( dot( geometryNormal, geometryViewDir ) ), 5.0 );
		reflectedLight.indirectSpecular = radiance * gameF;
	}
#endif`;

/** The uniforms the baked mirrors read: the volume's own, and the cubemap of the whole map (none until it is drawn: black). */
export function gameBakedUniforms(volume: GameVolumeUniforms) {
  return { ...volume, gameMapMap: { value: null as Texture | null }, gameBakedReach: { value: BAKED_REACH } };
}
export type GameBakedUniforms = ReturnType<typeof gameBakedUniforms>;

/**
 * Every lit standard material under `root` mirrors the map's own cubemaps (its own shader joined first), in place of the
 * scene's surroundings. `uniforms` are shared by all. A shader that is not three.js's own (no such lines) is left.
 */
export function withGameBakedMirrors(THREE: Three, root: Object3D, uniforms: GameBakedUniforms, ready: WeakSet<Material>) {
  const chunk = THREE.ShaderChunk[VOLUME_CHUNK], include = `#include <${VOLUME_CHUNK}>`;
  if (!chunk.includes(VOLUME_LINE) || !chunk.includes(DIFFUSE_LINE)) return;
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) continue;
      ready.add(material);
      joinShader(material, BAKED_PATCH, shader => {
        if (!shader.fragmentShader.includes(include)) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = BAKED_UNIFORMS + shader.fragmentShader
          .replace(include, chunk.replace(VOLUME_LINE, BAKED_GLSL).replace(DIFFUSE_LINE, 'vec4 envMapColor = vec4( 0.0 );'))
          .replace(MIRRORED_AT, MIRRORED_GLSL);
      });
    }
  });
}

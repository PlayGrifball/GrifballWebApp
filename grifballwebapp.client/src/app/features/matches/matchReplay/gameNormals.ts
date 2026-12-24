/**
 * A court's normals as the game turns them.
 *
 * A placed object's normals go through the same matrix as its corners, scale and all (EXACT: every vertex shader read
 * of the game's blocks, rocks, terrain, plants, ice and snow multiplies its position, normal and tangent by the same
 * three rows, then makes the normal one long). three.js takes a scale out of them instead, which is what keeps a normal
 * square to a surface scaled more along one axis than another. The game's then lean toward the axis scaled most: a rock
 * drawn out to a column is dark on the faces that lean down a little and bright on those that lean up.
 */
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;

/** The normals' name in a lit material's program cache key. */
export const NORMALS_PATCH = 'game-normals';
/** Stands for three.js's own chunk of that name: the normal through the object's matrix, an instance's before the scene's. */
export const GAME_NORMAL = /* glsl */ `mat3 gameTurn = mat3( modelViewMatrix );
	#ifdef USE_INSTANCING
		gameTurn = gameTurn * mat3( instanceMatrix );
	#endif
	#ifdef USE_BATCHING
		gameTurn = gameTurn * mat3( batchingMatrix );
	#endif
	vec3 transformedNormal = gameTurn * objectNormal;
	#ifdef FLIP_SIDED
		transformedNormal = - transformedNormal;
	#endif
	#ifdef USE_TANGENT
		vec3 transformedTangent = gameTurn * objectTangent;
	#endif`;
/** three.js's own, which GAME_NORMAL stands for. */
export const OWN_NORMAL = '#include <defaultnormal_vertex>';

/** Every lit material under `root` turns its normals as the game does. `ready`: those that already do. */
export function withGameNormals(root: Object3D, ready = new WeakSet<Material>()): void {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      if (ready.has(material) || (material as { isShaderMaterial?: boolean }).isShaderMaterial) continue;
      ready.add(material);
      joinShader(material, NORMALS_PATCH, shader => { shader.vertexShader = shader.vertexShader.replace(OWN_NORMAL, GAME_NORMAL); });
    }
  });
}

/**
 * What casts a court's shadows in the game: not the pieces one sees but a much simpler mesh of each, which its model
 * carries for that alone. Exact: the render service reads them from the game's models (its shadowmeshes.py) into the
 * court's file, as the environment's `shadowMeshes`, and marks the seen meshes they stand for (`shadowMesh`, the mesh's
 * userData).
 *
 * With them a piece is not shaded by its own detail (a cliff lay in its own shadow where the game's is lit), and Sigma
 * Stadium casts 3.7 million triangles where the seen pieces are 10.8 million. A phone's copy has none: the seen pieces
 * cast, as they do for a file from before.
 */
import { HIDDEN_LAYER } from './gameShadowKeep';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;

/** One kind of shadow mesh as the file has it: base64 of 16-bit positions over min to max, 16-bit corners, and 3 x 4 matrices of its places. */
interface Stored { positions: string, indices: string, min: number[], max: number[], at: string }

/** Numbers of a place: a 3 x 4 matrix, row by row. */
const PLACE = 12;

const bufferOf = (text: string): ArrayBuffer => Uint8Array.from(atob(text), c => c.codePointAt(0)!).buffer;

/** One kind's corners, triangles and places. Throws when the file's are not what they should be. */
function unpack({ positions, indices, min, max, at }: Stored) {
  const stored = new Uint16Array(bufferOf(positions)), corners = new Uint16Array(bufferOf(indices)), places = new Float32Array(bufferOf(at));
  const vertices = Float32Array.from(stored, (value, i) => min[i % 3] + (value / 65535) * (max[i % 3] - min[i % 3]));
  if (!places.length || places.length % PLACE || !vertices.every(Number.isFinite) || corners.some(corner => corner * 3 >= vertices.length)) throw new Error('A shadow mesh is not whole');
  return { vertices, corners, places };
}

/**
 * Puts the file's shadow meshes in the court (`model`, its scene), on the layer the sun alone sees, and has the seen
 * meshes they stand for cast nothing: after the court's pieces are told to cast. Returns how many kinds there are: 0
 * for a file without them, whose pieces cast their own shadows as before.
 */
export function castShadowMeshes(THREE: Three, model: Object3D): number {
  const stored = (model.userData['environment'] as { shadowMeshes?: Stored[] } | undefined)?.shadowMeshes;
  if (!stored?.length) return 0;
  // All of them are read before any is used: half a court's shadows would be worse than the seen pieces'
  const kinds = stored.map(unpack);
  model.traverse(part => {
    if ((part as Mesh).isMesh && part.userData['shadowMesh']) part.castShadow = false;
  });
  // Never seen: only a map of depths is drawn with it, and a shader of its own keeps the fog's and the lights' patches off
  const material = new THREE.ShaderMaterial({ side: THREE.DoubleSide });
  const place = new THREE.Matrix4();
  for (const { vertices, corners, places } of kinds) {
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.BufferAttribute(vertices, 3));
    geometry.setIndex(new THREE.BufferAttribute(corners, 1));
    const count = places.length / PLACE, mesh = new THREE.InstancedMesh(geometry, material, count);
    for (let i = 0; i < count; i++) {
      const [a, b, c, d, e, f, g, h, j, k, l, m] = places.subarray(i * PLACE, (i + 1) * PLACE);
      mesh.setMatrixAt(i, place.set(a, b, c, d, e, f, g, h, j, k, l, m, 0, 0, 0, 1));
    }
    mesh.name = 'shadow mesh';
    mesh.castShadow = true;
    mesh.layers.set(HIDDEN_LAYER);
    model.add(mesh);
    mesh.updateMatrixWorld(true);
  }
  return kinds.length;
}

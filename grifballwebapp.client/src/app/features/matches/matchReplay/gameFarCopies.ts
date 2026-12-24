/**
 * The copies of a court's far pieces that are out of the view, left undrawn. The rocks and trees round a court are drawn
 * a kind at a time, every copy in one go (instancing), and three.js looks only at whether any of a kind may be seen:
 * on Sigma Stadium 5.8 million triangles a frame, three quarters or more of them behind the camera or beside the view.
 *
 * Here each copy is looked at by the sphere round it, as three.js looks at a piece drawn alone: one that touches the
 * view is drawn, in its usual order. The sun's shadow maps and any other view of the court have all of them (`all`).
 *
 * The pieces near the court of one shape and one material (a few hundred of Sigma Stadium's thousand) are drawn so too
 * (`oneOf`), and there a copy may be hidden to clear the view: from the camera alone, its shadow stays.
 */
import { Batches, only as onlyOf } from './gameBatches';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type InstancedMesh = InstanceType<Three['InstancedMesh']>;
type Camera = InstanceType<Three['Camera']>;
type Mesh = InstanceType<Three['Mesh']>;
type Matrix4 = InstanceType<Three['Matrix4']>;
type Attribute = InstanceType<Three['InstancedBufferAttribute']>;

interface Copies {
  mesh: InstancedMesh, count: number, whole: Attribute, seen: Attribute,
  /** Each copy's sphere in the world, four numbers a copy (its middle, its radius). */
  spheres: Float64Array,
  /** Which copies `seen` holds. */
  held: Uint8Array,
  /** Which copies are hidden from the camera. */
  hidden: Uint8Array,
}

/** Kinds with fewer triangles than this in all their copies are left as they are. */
export const WORTH_TRIANGLES = 2000;

/**
 * Whether a piece may be drawn with others of its shape and material: a solid mesh by itself, and not a mirrored one
 * (which way its triangles face is told for a whole set), nor one the look added to the court, which may move.
 */
export function mayJoin(part: Object3D): boolean {
  const mesh = part as Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean };
  return !!mesh.isMesh && !mesh.isInstancedMesh && !mesh.isSkinnedMesh && mesh.children.length === 0 && mesh.visible && mesh.frustumCulled && !mesh.matrixAutoUpdate
    && !Array.isArray(mesh.material) && !mesh.material.transparent && mesh.matrixWorld.determinant() > 0;
}

/** Pieces of one shape and one material as one set, in the place of `from` (the world as its holder has it), each copy where its piece was; the pieces leave their holders. */
export function oneOf(THREE: Three, pieces: readonly Mesh[], from: Matrix4): InstancedMesh {
  const [first] = pieces, together = new THREE.InstancedMesh(first.geometry, first.material, pieces.length), at = new THREE.Matrix4();
  pieces.forEach((piece, copy) => {
    together.setMatrixAt(copy, at.multiplyMatrices(from, piece.matrixWorld));
    piece.removeFromParent();
  });
  together.castShadow = first.castShadow;
  together.receiveShadow = first.receiveShadow;
  // It stands where its holder does
  together.matrixAutoUpdate = false;
  together.computeBoundingSphere();
  return together;
}

/** Whether a piece may stand as a set of one (setOfOne): a lit mesh by itself, still, of one material. */
export function mayBeSet(part: Object3D): part is Mesh {
  const mesh = part as Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean };
  return !!mesh.isMesh && !mesh.isInstancedMesh && !mesh.isSkinnedMesh && mesh.children.length === 0 && mesh.frustumCulled && !mesh.matrixAutoUpdate
    && !!(mesh.material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial;
}

/**
 * A piece as a set of one copy, in its very place in the scene and with all that was said of it. three.js has another shader
 * for sets: with every piece a set there is one, and each of the game's takes about a second to make.
 */
export function setOfOne(THREE: Three, piece: Mesh): InstancedMesh {
  const set = new THREE.InstancedMesh(piece.geometry, piece.material, 1), holder = piece.parent;
  set.setMatrixAt(0, new THREE.Matrix4());
  THREE.Object3D.prototype.copy.call(set, piece, false);
  set.computeBoundingSphere();
  if (holder) {
    holder.children[holder.children.indexOf(piece)] = set;
    set.parent = holder;
    piece.parent = null;
  }
  return set;
}

/**
 * The copies under a court that has been put in its place (its matrices are read once: a court stands still). `near` are
 * sets to look at however few triangles they have: their copies may be hidden. The pieces of `batches` are looked at too.
 */
export function farCopies(THREE: Three, court: Object3D, near: ReadonlySet<Object3D> = new Set(), batches: Batches['batches'] = []) {
  court.updateMatrixWorld(true);
  const kinds: Copies[] = [];
  const at = new THREE.Matrix4(), sphere = new THREE.Sphere();
  court.traverse(part => {
    const mesh = part as InstancedMesh;
    if (!mesh.isInstancedMesh || mesh.count < 2 || !mesh.frustumCulled || mesh.instanceColor || mesh.morphTexture) return;
    const { geometry, count } = mesh, corners = geometry.index?.count ?? geometry.getAttribute('position')?.count ?? 0;
    if (!near.has(mesh) && (corners / 3) * count < WORTH_TRIANGLES) return;
    if (!geometry.boundingSphere) geometry.computeBoundingSphere();
    if (!geometry.boundingSphere || !mesh.boundingSphere) mesh.computeBoundingSphere();
    const spheres = new Float64Array(count * 4);
    for (let copy = 0; copy < count; copy++) {
      mesh.getMatrixAt(copy, at);
      sphere.copy(geometry.boundingSphere!).applyMatrix4(at.premultiply(mesh.matrixWorld));
      spheres.set([sphere.center.x, sphere.center.y, sphere.center.z, sphere.radius], copy * 4);
    }
    const whole = mesh.instanceMatrix, seen = new THREE.InstancedBufferAttribute(new Float32Array(whole.array), 16);
    seen.setUsage(THREE.DynamicDrawUsage);
    kinds.push({ mesh, count, whole, seen, spheres, held: new Uint8Array(count).fill(1), hidden: new Uint8Array(count) });
  });
  const view = new THREE.Matrix4(), frustum = new THREE.Frustum();

  /** Whether the sphere at `n` touches the view: 1 or 0. */
  const touches = (spheres: Float64Array, n: number): number => {
    for (const { normal, constant } of frustum.planes)
      if (normal.x * spheres[n] + normal.y * spheres[n + 1] + normal.z * spheres[n + 2] + constant < -spheres[n + 3]) return 0;
    return 1;
  };
  /** The copies `held` says are seen, one after another in `seen`. */
  const gather = ({ count, whole, seen, held }: Copies) => {
    let to = 0;
    for (let copy = 0; copy < count; copy++) {
      if (!held[copy]) continue;
      for (let k = 0; k < 16; k++) seen.array[to * 16 + k] = whole.array[copy * 16 + k];
      to++;
    }
    seen.clearUpdateRanges();
    seen.addUpdateRange(0, to * 16);
    seen.needsUpdate = true;
  };
  const only = (kind: Copies) => {
    const { mesh, count, seen, spheres, held, hidden } = kind;
    let drawn = 0, turned = false;
    for (let copy = 0; copy < count; copy++) {
      const inside = hidden[copy] ? 0 : touches(spheres, copy * 4);
      if (held[copy] !== inside) {
        held[copy] = inside;
        turned = true;
      }
      drawn += inside;
    }
    if (turned) gather(kind);
    mesh.instanceMatrix = seen;
    mesh.count = drawn;
  };

  const all = () => {
    for (const { mesh, count, whole } of kinds) {
      mesh.instanceMatrix = whole;
      mesh.count = count;
    }
    for (const batch of batches) onlyOf(batch, () => 1);
  };
  const kindOf = new Map<Object3D, Copies>(kinds.map(kind => [kind.mesh, kind]));
  return {
    kinds: kinds as readonly Copies[],
    /** Hides a copy of a set from the camera, or shows it again. False for a set that is not looked at here. */
    hide(set: Object3D, copy: number, hidden: boolean): boolean {
      const kind = kindOf.get(set), batch = batches.find(({ from }) => from.has(set));
      if (kind) kind.hidden[copy] = Number(hidden);
      if (batch) batch.hidden[batch.from.get(set)! + copy] = Number(hidden);
      return !!(kind ?? batch);
    },
    /** Only the copies `camera` may see are drawn from now on. */
    seenBy(camera: Camera) {
      view.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse);
      frustum.setFromProjectionMatrix(view, camera.coordinateSystem, camera.reversedDepth);
      for (const kind of kinds) only(kind);
      for (const batch of batches) onlyOf(batch, piece => (batch.hidden[piece] ? 0 : touches(batch.spheres, piece * 4)));
    },
    /** Every copy is drawn again. */
    all,
  };
}

export type FarCopies = ReturnType<typeof farCopies>;

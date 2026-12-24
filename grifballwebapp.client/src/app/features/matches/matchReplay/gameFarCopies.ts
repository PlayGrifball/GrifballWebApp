/**
 * The copies of a court's far pieces that are out of the view, left undrawn. The rocks and trees round a court are drawn
 * a kind at a time, every copy in one go (instancing), and three.js looks only at whether any of a kind may be seen:
 * on Sigma Stadium 5.8 million triangles a frame, three quarters or more of them behind the camera or beside the view.
 *
 * Here each copy is looked at by the sphere round it, as three.js looks at a piece drawn alone: one that touches the
 * view is drawn, in its usual order. The sun's shadow maps and any other view of the court have all of them (`all`).
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type InstancedMesh = InstanceType<Three['InstancedMesh']>;
type Camera = InstanceType<Three['Camera']>;
type Attribute = InstanceType<Three['InstancedBufferAttribute']>;

interface Copies {
  mesh: InstancedMesh, count: number, whole: Attribute, seen: Attribute,
  /** Each copy's sphere in the world, four numbers a copy (its middle, its radius). */
  spheres: Float64Array,
  /** Which copies `seen` holds. */
  held: Uint8Array,
}

/** Kinds with fewer triangles than this in all their copies are left as they are. */
export const WORTH_TRIANGLES = 2000;

/** The copies under a court that has been put in its place (its matrices are read once: a court stands still). */
export function farCopies(THREE: Three, court: Object3D) {
  court.updateMatrixWorld(true);
  const kinds: Copies[] = [];
  const at = new THREE.Matrix4(), sphere = new THREE.Sphere();
  court.traverse(part => {
    const mesh = part as InstancedMesh;
    if (!mesh.isInstancedMesh || mesh.count < 2 || !mesh.frustumCulled || mesh.instanceColor || mesh.morphTexture) return;
    const { geometry, count } = mesh, corners = geometry.index?.count ?? geometry.getAttribute('position')?.count ?? 0;
    if ((corners / 3) * count < WORTH_TRIANGLES) return;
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
    kinds.push({ mesh, count, whole, seen, spheres, held: new Uint8Array(count).fill(1) });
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
    const { mesh, count, seen, spheres, held } = kind;
    let drawn = 0, turned = false;
    for (let copy = 0; copy < count; copy++) {
      const inside = touches(spheres, copy * 4);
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
  };
  return {
    kinds: kinds as readonly Copies[],
    /** Only the copies `camera` may see are drawn from now on. */
    seenBy(camera: Camera) {
      view.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse);
      frustum.setFromProjectionMatrix(view, camera.coordinateSystem, camera.reversedDepth);
      for (const kind of kinds) only(kind);
    },
    /** Every copy is drawn again. */
    all,
  };
}

export type FarCopies = ReturnType<typeof farCopies>;

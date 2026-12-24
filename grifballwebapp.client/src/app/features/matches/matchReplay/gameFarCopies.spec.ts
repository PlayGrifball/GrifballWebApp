import * as THREE from 'three';
import { farCopies, mayBeSet, mayJoin, oneOf, setOfOne } from './gameFarCopies';

describe('gameFarCopies', () => {
  /** A court at a height, with copies of a finely cut ball in a row along x, and a camera at the middle looking along +x. */
  const court = (count = 5) => {
    const root = new THREE.Group();
    root.position.y = -10;
    const copies = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 48, 24), new THREE.MeshStandardMaterial(), count);
    for (let copy = 0; copy < count; copy++) copies.setMatrixAt(copy, new THREE.Matrix4().makeTranslation((copy - 2) * 20, 10, 0));
    root.add(copies);
    const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 100);
    camera.lookAt(1, 0, 0);
    camera.updateMatrixWorld();
    return { root, copies, camera };
  };
  /** Where the copies drawn now stand along x. */
  const drawn = (copies: THREE.InstancedMesh) => Array.from({ length: copies.count }, (_, copy) => {
    const at = new THREE.Matrix4();
    copies.getMatrixAt(copy, at);
    return at.elements[12];
  });

  it('makes one set of pieces of a shape and a material, each copy where its piece stood', () => {
    const holder = new THREE.Group(), shape = new THREE.BoxGeometry(), look = new THREE.MeshStandardMaterial();
    holder.position.set(0, -10, 0);
    const pieces = [1, 2, 3].map(x => {
      const piece = new THREE.Mesh(shape, look);
      piece.position.x = x;
      piece.castShadow = piece.receiveShadow = true;
      return piece;
    });
    holder.add(...pieces);
    holder.updateMatrixWorld(true);

    const set = oneOf(THREE, pieces, holder.matrixWorld.clone().invert());

    expect(holder.children).toEqual([]);
    expect(drawn(set)).toEqual([1, 2, 3]);
    expect([set.geometry, set.material, set.castShadow, set.receiveShadow, set.matrixAutoUpdate]).toEqual([shape, look, true, true, false]);
    holder.add(set);
    holder.updateMatrixWorld(true);
    expect(set.matrixWorld.elements[13]).toBe(-10);
  });

  it('joins a solid still mesh by itself alone: none see-through, mirrored, moving, hidden, kept in the picture, holding others or drawn in parts', () => {
    const piece = (change: (mesh: THREE.Mesh) => void = () => undefined) => {
      const mesh = new THREE.Mesh<THREE.BufferGeometry, THREE.Material | THREE.Material[]>(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
      mesh.matrixAutoUpdate = false;
      change(mesh);
      mesh.updateMatrix();
      mesh.updateMatrixWorld(true);
      return mesh;
    };
    expect(mayJoin(piece())).toBeTrue();
    const not: ((mesh: THREE.Mesh) => void)[] = [
      mesh => { (mesh.material as THREE.Material).transparent = true; }, mesh => { mesh.scale.x = -1; }, mesh => { mesh.matrixAutoUpdate = true; }, mesh => { mesh.visible = false; },
      mesh => { mesh.frustumCulled = false; }, mesh => { mesh.add(new THREE.Group()); }, mesh => { mesh.material = [new THREE.MeshStandardMaterial()]; },
    ];
    for (const change of not) expect(mayJoin(piece(change))).withContext(change.toString()).toBeFalse();
    expect(mayJoin(new THREE.InstancedMesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial(), 2))).toBeFalse();
    expect(mayJoin(new THREE.Group())).toBeFalse();
  });

  it('hides a copy of a near set from the camera alone, however few triangles the set has', () => {
    const { root, camera } = court(), set = new THREE.InstancedMesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial(), 3);
    for (let copy = 0; copy < 3; copy++) set.setMatrixAt(copy, new THREE.Matrix4().makeTranslation(10 * (copy + 1), 10, 0));
    root.add(set);
    const copies = farCopies(THREE, root, new Set([set]));

    copies.hide(set, 1, true);
    copies.seenBy(camera);
    expect(drawn(set)).toEqual([10, 30]);
    // The sun has it
    copies.all();
    expect(drawn(set)).toEqual([10, 20, 30]);
    copies.hide(set, 1, false);
    copies.seenBy(camera);
    expect(drawn(set)).toEqual([10, 20, 30]);
    expect(() => copies.hide(new THREE.Group(), 0, true)).not.toThrow();
  });

  it('draws the copies in the view alone, in their order, and all of them again when asked', () => {
    const { root, copies, camera } = court();
    const far = farCopies(THREE, root), whole = copies.instanceMatrix;

    far.seenBy(camera);
    // The one round the camera touches the view; two are behind it
    expect(drawn(copies)).toEqual([0, 20, 40]);
    camera.lookAt(-1, 0, 0);
    camera.updateMatrixWorld();
    far.seenBy(camera);
    expect(drawn(copies)).toEqual([-40, -20, 0]);

    far.all();
    expect(copies.instanceMatrix).toBe(whole);
    expect(drawn(copies)).toEqual([-40, -20, 0, 20, 40]);
  });

  it('sends the copies to the GPU again only when others are in the view', () => {
    const { root, copies, camera } = court();
    const far = farCopies(THREE, root);
    far.seenBy(camera);
    const { version } = copies.instanceMatrix;

    far.all();
    far.seenBy(camera);
    expect(copies.instanceMatrix.version).toBe(version);
    camera.lookAt(-1, 0, 0);
    camera.updateMatrixWorld();
    far.seenBy(camera);
    expect(copies.instanceMatrix.version).toBeGreaterThan(version);
  });

  it('draws none of a kind that is wholly out of the view', () => {
    const { root, copies, camera } = court();
    camera.position.x = 200;
    camera.updateMatrixWorld();
    farCopies(THREE, root).seenBy(camera);

    expect(copies.count).toBe(0);
  });

  it('leaves what is not worth it: few triangles, one copy, a kind kept in the picture wherever it is, copies with colors', () => {
    const { root, copies } = court();
    const kind = (geometry: THREE.BufferGeometry, count: number) => {
      const mesh = new THREE.InstancedMesh(geometry, new THREE.MeshStandardMaterial(), count);
      root.add(mesh);
      return mesh;
    };
    kind(new THREE.BoxGeometry(), 3);
    kind(new THREE.BufferGeometry(), 3);
    kind(copies.geometry, 1);
    kind(copies.geometry, 3).frustumCulled = false;
    kind(copies.geometry, 3).setColorAt(0, new THREE.Color());

    expect(farCopies(THREE, root).kinds.map(k => k.mesh)).toEqual([copies]);
  });

  it('has a piece stand as a set of one in its very place, with all that was said of it', () => {
    const holder = new THREE.Group(), before = new THREE.Group(), after = new THREE.Group(), piece = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
    holder.add(before, piece, after);
    holder.position.set(5, 0, 0);
    // Mirrored: which way its triangles face is still told by its own place
    piece.position.set(1, 2, 3);
    piece.scale.set(-2, 1, 1);
    piece.updateMatrix();
    Object.assign(piece, { name: 'wall @7', matrixAutoUpdate: false, castShadow: true, renderOrder: 4, userData: { shadowMesh: true } });
    piece.layers.set(3);
    holder.updateMatrixWorld(true);

    expect(mayBeSet(piece)).toBeTrue();
    const set = setOfOne(THREE, piece);

    expect(holder.children).toEqual([before, set, after]);
    expect([set.parent, piece.parent]).toEqual([holder, null]);
    expect([set.name, set.castShadow, set.renderOrder, set.userData, set.layers.mask, set.count]).toEqual(['wall @7', true, 4, { shadowMesh: true }, 1 << 3, 1]);
    expect([set.geometry, set.material]).toEqual([piece.geometry, piece.material]);
    expect(set.matrixWorld.equals(piece.matrixWorld)).toBeTrue();
    const copy = new THREE.Matrix4();
    set.getMatrixAt(0, copy);
    expect(copy.equals(new THREE.Matrix4())).toBeTrue();
    expect(set.boundingSphere).not.toBeNull();
    // One that nobody holds is still made
    expect(setOfOne(THREE, piece).parent).toBeNull();
  });

  it('leaves alone what cannot be a set: what moves, what is one already, what has more materials or a shader of its own', () => {
    const still = (material: THREE.Material | THREE.Material[]) => Object.assign(new THREE.Mesh(new THREE.BoxGeometry(), material), { matrixAutoUpdate: false });
    const lit = new THREE.MeshStandardMaterial(), holding = still(lit), far = still(lit);
    holding.add(new THREE.Group());
    far.frustumCulled = false;
    for (const part of [new THREE.Mesh(new THREE.BoxGeometry(), lit), Object.assign(new THREE.InstancedMesh(new THREE.BoxGeometry(), lit, 1), { matrixAutoUpdate: false }), still([lit, lit]), still(new THREE.ShaderMaterial()), holding, far, new THREE.Group()])
      expect(mayBeSet(part)).toBeFalse();
  });
});

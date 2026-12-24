import * as THREE from 'three';
import { farCopies } from './gameFarCopies';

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
});

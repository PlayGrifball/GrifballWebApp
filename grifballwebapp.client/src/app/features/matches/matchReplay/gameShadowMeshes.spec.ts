import * as THREE from 'three';
import { HIDDEN_LAYER } from './gameShadowKeep';
import { castShadowMeshes } from './gameShadowMeshes';

describe('gameShadowMeshes', () => {
  const base64 = (values: Uint16Array | Float32Array) => btoa(String.fromCodePoint(...new Uint8Array(values.buffer)));
  /** A triangle over a box of 2 x 4 x 0, standing at two places: one moved, one turned a quarter about y and twice as big. */
  const triangle = () => ({
    positions: base64(new Uint16Array([0, 0, 0, 65535, 0, 0, 0, 65535, 0])), indices: base64(new Uint16Array([0, 1, 2])),
    min: [-1, 0, 5], max: [1, 4, 5],
    at: base64(new Float32Array([1, 0, 0, 10, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 2, 0, 0, -2, 0, 0, 0])),
  });
  /** A court with a cliff that has a shadow mesh, and a post that has none. */
  const court = (shadowMeshes?: unknown) => {
    const model = new THREE.Group();
    model.userData['environment'] = { shadowMeshes };
    const [cliff, post] = ['cliff', 'post'].map(name => {
      const mesh = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
      mesh.name = name;
      mesh.castShadow = true;
      model.add(mesh);
      return mesh;
    });
    cliff.userData['shadowMesh'] = true;
    return { model, cliff, post };
  };
  const added = (model: THREE.Object3D) => model.children.filter(part => part.name === 'shadow mesh') as THREE.InstancedMesh[];

  it('casts with the file\'s shadow meshes, at each of their places, in place of the pieces they stand for', () => {
    const { model, cliff, post } = court([triangle()]);

    expect(castShadowMeshes(THREE, model)).toBe(1);

    expect([cliff.castShadow, post.castShadow]).toEqual([false, true]);
    const [mesh] = added(model);
    expect([mesh.count, mesh.castShadow, mesh.receiveShadow]).toEqual([2, true, false]);
    const places = [0, 1].map(i => {
      const at = new THREE.Matrix4();
      mesh.getMatrixAt(i, at);
      return new THREE.Vector3().fromBufferAttribute(mesh.geometry.getAttribute('position'), 1).applyMatrix4(at).toArray();
    });
    expect(places).toEqual([[11, 0, 5], [10, 0, -2]]);
    expect([...mesh.geometry.index!.array]).toEqual([0, 1, 2]);
  });

  it('is seen by the sun alone, which draws the piece from either side', () => {
    const { model } = court([triangle()]);
    castShadowMeshes(THREE, model);

    const [mesh] = added(model);
    expect(mesh.layers.isEnabled(0)).toBeFalse();
    expect(mesh.layers.isEnabled(HIDDEN_LAYER)).toBeTrue();
    expect((mesh.material as THREE.Material).side).toBe(THREE.DoubleSide);
  });

  it('leaves a court without them casting its own shadows', () => {
    for (const none of [undefined, []]) {
      const { model, cliff } = court(none);

      expect(castShadowMeshes(THREE, model)).toBe(0);
      expect(cliff.castShadow).toBeTrue();
      expect(model.children).toHaveSize(2);
    }
    expect(castShadowMeshes(THREE, new THREE.Group())).toBe(0);
  });

  it('changes nothing when one of them is not whole', () => {
    const broken = [
      { ...triangle(), indices: base64(new Uint16Array([0, 1, 3])) },
      { ...triangle(), at: base64(new Float32Array(11)) },
      { ...triangle(), at: '' },
      { ...triangle(), min: [0, 0] },
    ];
    for (const one of broken) {
      const { model, cliff } = court([triangle(), one]);

      expect(() => castShadowMeshes(THREE, model)).toThrowError('A shadow mesh is not whole');
      expect(cliff.castShadow).toBeTrue();
      expect(model.children).toHaveSize(2);
    }
  });
});

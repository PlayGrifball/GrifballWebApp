import * as THREE from 'three';
import { castMoving, MOVER_LAYER } from './gameShadowKeep';
import { joined, joinShapes, shapeOf } from './gameWhole';

describe('gameWhole', () => {
  /** A triangle at a height, its corners as a light model keeps them: bytes for the normals, padded to four. */
  const part = (y: number, skinned = false, kind: 'bytes' | 'floats' = 'bytes') => {
    const made = new THREE.BufferGeometry();
    made.setAttribute('position', new THREE.BufferAttribute(new Float32Array([0, y, 0, 1, y, 0, 0, y, 1]), 3));
    made.setAttribute('normal', kind === 'floats' ? new THREE.BufferAttribute(new Float32Array(9), 3)
      : new THREE.InterleavedBufferAttribute(new THREE.InterleavedBuffer(new Int8Array([0, 127, 0, 9, 0, 126, 0, 9, 0, 125, 0, 9]), 4), 3, 0, true));
    made.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(6), 2));
    if (skinned) {
      made.setAttribute('skinIndex', new THREE.BufferAttribute(new Uint8Array(12), 4));
      made.setAttribute('skinWeight', new THREE.BufferAttribute(new Float32Array([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]), 4));
    }
    made.setIndex([0, 1, 2]);
    return made;
  };
  const look = (settings: THREE.MeshStandardMaterialParameters = {}) => new THREE.MeshStandardMaterial(settings);

  it('puts the parts\' corners one after another, their numbers as they are, without what only colors need', () => {
    const made = joined(THREE, [part(1), part(2)])!;
    const attribute = (name: string) => made.getAttribute(name) as THREE.BufferAttribute;

    expect(Object.keys(made.attributes)).toEqual(['position', 'normal']);
    expect([...attribute('position').array].filter((_, i) => i % 3 === 1)).toEqual([1, 1, 1, 2, 2, 2]);
    const normal = attribute('normal');
    expect([normal.array.constructor, normal.normalized, [...normal.array]]).toEqual([Int8Array, true, [0, 127, 0, 0, 126, 0, 0, 125, 0, 0, 127, 0, 0, 126, 0, 0, 125, 0]]);
    expect([...made.index!.array]).toEqual([0, 1, 2, 3, 4, 5]);
  });

  it('joins none that are kept differently, change their shape, or have no index', () => {
    const morphed = part(1), loose = part(1);
    morphed.morphAttributes['position'] = [new THREE.Float32BufferAttribute(9, 3)];
    loose.setIndex(null);
    for (const other of [part(2, true), part(2, false, 'floats'), morphed, loose]) expect(joined(THREE, [part(1), other])).toBeNull();
  });

  it('gives a body\'s parts one shape on the movers\' layer, with their skeleton and in their place, and leaves the parts to be lit', () => {
    const root = new THREE.Group(), body = new THREE.Group(), bone = new THREE.Bone(), skeleton = new THREE.Skeleton([bone]);
    const parts = [1, 2].map(y => {
      const mesh = new THREE.SkinnedMesh(part(y, true), look());
      mesh.bind(skeleton, new THREE.Matrix4());
      mesh.scale.setScalar(2);
      return mesh;
    });
    const visor = new THREE.SkinnedMesh(part(3, true), look({ transparent: true }));
    visor.bind(skeleton, new THREE.Matrix4());
    visor.scale.setScalar(2);
    root.add(bone, body.add(...parts, visor));
    castMoving(root);

    expect(joinShapes(THREE, root)).toBe(1);

    const shape = shapeOf(parts[0]) as THREE.SkinnedMesh;
    expect(shapeOf(parts[1])).toBe(shape);
    expect(shapeOf(visor)).toBeUndefined();
    expect([shape.parent, shape.skeleton, shape.scale.x, shape.frustumCulled]).toEqual([body, skeleton, 2, false]);
    expect(shape.geometry.getAttribute('position').count).toBe(6);
    expect([shape, ...parts].map(mesh => [mesh.layers.isEnabled(0), mesh.layers.isEnabled(MOVER_LAYER)])).toEqual([[false, true], [true, false], [true, false]]);
    // Once
    expect(joinShapes(THREE, root)).toBe(0);
  });

  it('joins the parts of a marked weapon, and leaves an unmarked model\'s apart: those are shown one by one', () => {
    const weapon = (marked: boolean) => {
      const root = new THREE.Group(), node = new THREE.Group();
      if (marked) node.userData['weapon'] = 'Gravity Hammer';
      const parts = [1, 2].map(y => new THREE.Mesh(part(y), look()));
      root.add(node.add(...parts, new THREE.Mesh(part(3), look())));
      node.children[2].position.x = 1;
      castMoving(root);
      return { root, parts, other: node.children[2] };
    };
    const marked = weapon(true), unmarked = weapon(false);

    expect([joinShapes(THREE, marked.root), joinShapes(THREE, unmarked.root)]).toEqual([1, 0]);
    expect(shapeOf(marked.parts[1])?.geometry.getAttribute('position').count).toBe(6);
    // One that stands elsewhere keeps its own
    expect([shapeOf(marked.other), marked.other.layers.isEnabled(MOVER_LAYER)]).toEqual([undefined, true]);
    expect(unmarked.parts[0].layers.isEnabled(MOVER_LAYER)).toBeTrue();
  });
});

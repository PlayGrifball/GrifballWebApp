import * as THREE from 'three';
import { partSides, partSkinned } from './gameBothSides';
import { joinShader } from './shaderPatch';

describe('gameBothSides', () => {
  const glass = (settings: THREE.MeshStandardMaterialParameters = {}) => new THREE.MeshStandardMaterial({ transparent: true, side: THREE.DoubleSide, name: 'glass', ...settings });
  const mesh = (material: THREE.Material | THREE.Material[]) => new THREE.Mesh(new THREE.BoxGeometry(), material);

  it('gives the pieces no bones move a material of their own where they share one with those they do', () => {
    const root = new THREE.Group(), shared = new THREE.MeshStandardMaterial({ name: 'lite' }), alone = new THREE.MeshStandardMaterial(), joined = new THREE.MeshStandardMaterial();
    joined.onBeforeCompile = () => undefined;
    const armor = new THREE.SkinnedMesh(new THREE.BoxGeometry(), shared), cape = new THREE.SkinnedMesh(new THREE.BoxGeometry(), joined);
    const [hammer, sword, other, held] = [shared, shared, alone, joined].map(material => mesh(material));
    root.add(armor, cape, hammer, sword, other, held);

    expect(partSkinned(root)).toBe(1);

    expect(armor.material).toBe(shared);
    expect(hammer.material).not.toBe(shared);
    expect(sword.material).toBe(hammer.material);
    expect((hammer.material as THREE.Material).name).toBe('lite');
    // One worn by neither kind with the other, or with something joined to its shader already, is left
    expect([other.material, held.material, cape.material]).toEqual([alone, joined, joined]);
    expect(partSkinned(root)).toBe(0);
  });

  it('parts a see-through piece in its back and then its front, in the same place, each side one material for all pieces', () => {
    const root = new THREE.Group(), whole = glass({ opacity: 0.25 });
    const [one, two] = [mesh(whole), mesh(whole)];
    one.position.set(1, 2, 3);
    one.userData['kept'] = 1;
    root.add(one, two);
    const freed = jasmine.createSpy('dispose');
    whole.addEventListener('dispose', freed);

    expect(partSides(THREE, root)).toBe(2);

    const [, , front, other] = root.children as THREE.Mesh<THREE.BufferGeometry, THREE.MeshStandardMaterial>[];
    expect([one.material, front.material].map(m => (m as THREE.MeshStandardMaterial).side)).toEqual([THREE.BackSide, THREE.FrontSide]);
    expect([two.material, other.material]).toEqual([one.material, front.material]);
    expect([front.geometry, front.position.toArray(), front.userData, front.material.opacity, front.material.name]).toEqual([one.geometry, [1, 2, 3], { kept: 1 }, 0.25, 'glass']);
    // As far off as its back, it is drawn after it
    expect(front.id).toBeGreaterThan(one.id);
    expect(freed).toHaveBeenCalledTimes(1);
    // Neither side is drawn in two goes again
    expect(partSides(THREE, root)).toBe(0);
  });

  it('parts a set drawn in one go in two, each copy in its place', () => {
    const whole = glass(), set = new THREE.InstancedMesh(new THREE.BoxGeometry(), whole, 2), root = new THREE.Group().add(set);
    set.setMatrixAt(1, new THREE.Matrix4().makeTranslation(4, 5, 6));

    expect(partSides(THREE, root)).toBe(1);

    const [back, front] = root.children as THREE.InstancedMesh[];
    expect([back, front].map(side => (side.material as THREE.Material).side)).toEqual([THREE.BackSide, THREE.FrontSide]);
    expect([front.isInstancedMesh, front.count, front.geometry === back.geometry, front.id > back.id]).toEqual([true, 2, true, true]);
    expect([...front.instanceMatrix.array]).toEqual([...back.instanceMatrix.array]);
    expect([...front.instanceMatrix.array].slice(28, 31)).toEqual([4, 5, 6]);
  });

  it('gives each side what was joined to the whole\'s shader', () => {
    const whole = glass(), joined = jasmine.createSpy('joined'), piece = mesh(whole), root = new THREE.Group().add(piece);
    joinShader(whole, 'game-normals', joined);
    const key = whole.customProgramCacheKey();

    expect(partSides(THREE, root)).toBe(1);

    const sides = root.children.map(side => (side as THREE.Mesh).material as THREE.Material);
    expect(sides.map(side => side.customProgramCacheKey())).toEqual([key, key]);
    for (const side of sides) side.onBeforeCompile({} as never, null as never);
    expect(joined).toHaveBeenCalledTimes(2);
    // What joins one side later is its own
    joinShader(sides[0], 'late', () => undefined);
    expect(sides.map(side => side.customProgramCacheKey().endsWith('|late'))).toEqual([true, false]);
  });

  it('leaves what is drawn in one go, or whose copy would not be the same', () => {
    const joined = glass();
    joined.onBeforeCompile = () => undefined;
    const parent = mesh(glass());
    parent.add(new THREE.Object3D());
    const kept = [
      mesh(glass({ transparent: false })), mesh(glass({ side: THREE.FrontSide })), mesh(glass({ forceSinglePass: true })), mesh(joined), mesh([glass()]), parent,
      new THREE.SkinnedMesh(new THREE.BoxGeometry(), glass()),
    ];
    const root = new THREE.Group().add(...kept);

    expect(partSides(THREE, root)).toBe(0);
    expect(root.children).toEqual(kept);
  });

  it('does not let go of a material another piece still wears whole', () => {
    const whole = glass(), holder = mesh(whole);
    holder.add(new THREE.Object3D());
    const freed = jasmine.createSpy('dispose');
    whole.addEventListener('dispose', freed);

    expect(partSides(THREE, new THREE.Group().add(mesh(whole), holder))).toBe(1);
    expect(holder.material).toBe(whole);
    expect(freed).not.toHaveBeenCalled();
  });
});

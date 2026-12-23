import * as THREE from 'three';
import { INFINITE_COATING_EXTENSION } from '../../players';
import { holdCourtGlow, OWN_GLOW } from './gameGlow';

describe('gameGlow', () => {
  const zone = (emissive: number) => ({ on: true, emissive });
  const coated = (zones: (ReturnType<typeof zone> | null)[], strength = 1) => {
    const material = new THREE.MeshStandardMaterial({ emissive: 0xffffff, emissiveIntensity: strength });
    material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: { zones } };
    return material;
  };
  const court = (...materials: (THREE.Material | THREE.Material[])[]) => {
    const root = new THREE.Group();
    for (const material of materials) root.add(new THREE.Mesh(new THREE.BufferGeometry(), material));
    return root;
  };
  const amounts = (material: THREE.Material) =>
    (material.userData['gltfExtensions'][INFINITE_COATING_EXTENSION].zones as ({ emissive: number } | null)[]).map(z => z?.emissive ?? null);

  it('holds a baked material\'s emissive strength and a coating zone\'s emissive amount to the glow\'s own color', () => {
    // Sigma Stadium's floor lines (Forerunner Emissive, 13) and a tower's trim (Emissive, 51), as the render service writes them
    const lines = coated([zone(13), zone(0), null, zone(0.5)]);
    const trim = new THREE.MeshStandardMaterial({ emissive: 0xffffff, emissiveIntensity: 51 });

    expect(holdCourtGlow(court(lines, trim))).toBe(2);

    expect(amounts(lines)).toEqual([OWN_GLOW, 0, null, 0.5]);
    expect(trim.emissiveIntensity).toBe(OWN_GLOW);
  });

  it('leaves what glows within its color, and what does not glow, as it is', () => {
    const dim = coated([zone(1), zone(0.25)], 0.4);
    const plain = new THREE.MeshStandardMaterial();
    const unlit = new THREE.MeshBasicMaterial();

    expect(holdCourtGlow(court(dim, plain, unlit))).toBe(0);

    expect(amounts(dim)).toEqual([1, 0.25]);
    expect(dim.emissiveIntensity).toBeCloseTo(0.4, 6);
    expect(plain.emissiveIntensity).toBe(1);
  });

  it('counts a material once however many pieces wear it, alone or among a piece\'s several', () => {
    const shared = new THREE.MeshStandardMaterial({ emissiveIntensity: 13 });
    const other = coated([zone(51)]);

    expect(holdCourtGlow(court(shared, shared, [shared, other]))).toBe(2);

    expect(shared.emissiveIntensity).toBe(OWN_GLOW);
    expect(amounts(other)).toEqual([OWN_GLOW]);
  });

  it('reads a material with no coating, or a coating with no zones, as having none', () => {
    const bare = new THREE.MeshStandardMaterial({ emissiveIntensity: 2 });
    bare.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: {} };
    const root = court(bare);
    root.add(new THREE.Group());

    expect(holdCourtGlow(root)).toBe(1);
    expect(bare.emissiveIntensity).toBe(OWN_GLOW);
  });
});

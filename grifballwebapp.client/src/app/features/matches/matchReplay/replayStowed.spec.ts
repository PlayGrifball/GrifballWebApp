import * as THREE from 'three';
import { weaponNodes } from './replayHeld';
import { STOWED, stowWeapons } from './replayStowed';

describe('replayStowed', () => {
  /** A Spartan's model as the light one has it: its bones, and two weapons at rest under the grip. */
  const spartan = () => {
    const model = new THREE.Group(), bone = (name: string, parent: THREE.Object3D = model) => {
      const made = Object.assign(new THREE.Bone(), { name });
      parent.add(made);
      return made;
    };
    const torso = bone('b_torso'), thigh = bone('b_r_thigh'), grip = bone('b_r_grip');
    const weapon = (name: string, ...parts: THREE.Object3D[]) => {
      const node = Object.assign(new THREE.Group(), { name: `weapon:${name}`, userData: { weapon: name } });
      node.scale.setScalar(0);
      node.add(...parts);
      grip.add(node);
      return node;
    };
    const part = (material: THREE.Material) => new THREE.Mesh(new THREE.BoxGeometry(0.01, 0.02, 0.01), material);
    const handle = part(new THREE.MeshStandardMaterial()), blade = part(new THREE.MeshStandardMaterial({ transparent: true })), glow = part(new THREE.ShaderMaterial());
    const shaft = part(new THREE.MeshStandardMaterial()), holder = new THREE.Group();
    handle.name = 'handle';
    holder.position.set(0, 0.5, 0);
    shaft.position.set(0.1, 0, 0);
    holder.add(shaft);
    weapon('Energy Sword', handle, blade, glow);
    weapon('Gravity Hammer', holder);
    weapon('S7 Sniper', part(new THREE.MeshStandardMaterial()));
    return { model, torso, thigh, handle, shaft };
  };
  const stowedUnder = (bone: THREE.Object3D) => bone.children.filter(child => child.userData['stowed'] !== undefined);

  it('hangs the sword\'s handle on the right thigh and the hammer on the torso, sharing what the held ones are drawn with', () => {
    const { model, torso, thigh, handle, shaft } = spartan();

    stowWeapons(THREE, model, weaponNodes(model));

    const [sword] = stowedUnder(thigh), [hammer] = stowedUnder(torso);
    // No blade, and no other weapon
    expect(sword.children.map(child => child.name)).toEqual(['handle']);
    expect([(sword.children[0] as THREE.Mesh).geometry, (sword.children[0] as THREE.Mesh).material]).toEqual([handle.geometry, handle.material]);
    expect(sword.children[0]).not.toBe(handle);
    expect([stowedUnder(thigh).length, stowedUnder(torso).length, hammer.children.length]).toEqual([1, 1, 1]);
    // Where the part is in the weapon, though that rests at scale 0
    expect(hammer.children[0].position.toArray()).toEqual([0.1, 0.5, 0]);
    expect(hammer.children[0].scale.toArray()).toEqual([1, 1, 1]);
    expect((hammer.children[0] as THREE.Mesh).geometry).toBe(shaft.geometry);
    // Still what the hands could hold: the model's own alone
    expect(weaponNodes(model).map(node => node.userData['weapon'])).toEqual(['Energy Sword', 'Gravity Hammer', 'S7 Sniper']);
  });

  it('lays the weapon\'s own marker on the body\'s, as the game does', () => {
    const { model, torso, thigh } = spartan();
    stowWeapons(THREE, model, weaponNodes(model));
    model.updateMatrixWorld(true);

    for (const [bone, name] of [[thigh, 'Energy Sword'], [torso, 'Gravity Hammer']] as const) {
      const { body, anchor } = STOWED[name], [x, y, z] = anchor[0];
      // The weapon's marker is told in the game's axes, its model in the file's (y up)
      const at = stowedUnder(bone)[0].localToWorld(new THREE.Vector3(x, z, -y));
      expect(at.distanceTo(new THREE.Vector3(...body[0]))).withContext(name).toBeLessThan(1e-5);
    }
  });

  it('shows what is not in the hands: the other weapon, both with the ball, and none for a player who has no second one', () => {
    const { model, torso, thigh } = spartan(), stowed = stowWeapons(THREE, model, weaponNodes(model));
    const seen = () => [stowedUnder(thigh)[0].visible, stowedUnder(torso)[0].visible];

    expect(seen()).withContext('until told').toEqual([false, false]);
    stowed.show('hammer', true);
    expect(seen()).toEqual([true, false]);
    stowed.show('sword', true);
    expect(seen()).toEqual([false, true]);
    stowed.show('none', true);
    expect(seen()).toEqual([true, true]);
    stowed.show('hammer', false);
    expect(seen()).toEqual([false, false]);
  });

  it('has none on a body, whatever its hands are told to hold, and the same as before on one who lives again', () => {
    const { model, torso, thigh } = spartan(), stowed = stowWeapons(THREE, model, weaponNodes(model));
    const seen = () => [stowedUnder(thigh)[0].visible, stowedUnder(torso)[0].visible];
    stowed.show('hammer', true);

    stowed.wear(false);
    expect(seen()).toEqual([false, false]);
    stowed.show('sword', true);
    expect(seen()).toEqual([false, false]);
    stowed.wear(true);
    expect(seen()).toEqual([false, true]);
  });

  it('leaves a model without those bones, or without marked weapons, as it is', () => {
    const { model, torso, thigh } = spartan(), bare = new THREE.Group();
    const weapons = weaponNodes(model);

    expect(() => stowWeapons(THREE, bare, weapons).show('hammer', true)).not.toThrow();
    stowWeapons(THREE, model, []).show('hammer', true);

    expect([stowedUnder(torso), stowedUnder(thigh)]).toEqual([[], []]);
  });
});

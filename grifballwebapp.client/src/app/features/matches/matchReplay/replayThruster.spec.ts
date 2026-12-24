import * as THREE from 'three';
import { weaponNodes } from './replayHeld';
import { hasThrusters, thrusterIn, wearThruster } from './replayThruster';

describe('replayThruster', () => {
  describe('hasThrusters', () => {
    /** Two players of ten lives of ten seconds each, with a use in so many of them (the first ones). */
    const match = (used: number, { grifball = true, seconds = 10 } = {}) => {
      const lives = [0, 1].flatMap(player => Array.from({ length: 10 }, (_, n) => ({ player, t: Float64Array.of(n * 1000, n * 1000 + 30), death: n * 1000 + seconds * 60 })));
      const players = [0, 1].map(id => ({ id, lives: lives.filter(life => life.player === id) }));
      return { grifball, tickRate: 60, players, thrusts: lives.slice(0, used).map(({ player, t }) => ({ player, tick: t[0] + 60 })) } as unknown as Parameters<typeof hasThrusters>[0];
    };

    it('says yes where most lives have a use, though not every one', () => {
      expect(hasThrusters(match(17))).toBeTrue();
      expect(hasThrusters(match(10))).toBeTrue();
    });

    it('says no where there is none, or the odd one misread', () => {
      expect([0, 1, 2].map(used => hasThrusters(match(used)))).toEqual([false, false, false]);
    });

    it('says no where they are picked up now and then, which the replay does not tell', () => {
      expect(hasThrusters(match(9))).toBeFalse();
    });

    it('says no in another game, and where no life is long enough to tell', () => {
      expect(hasThrusters(match(20, { grifball: false }))).toBeFalse();
      expect(hasThrusters(match(20, { seconds: 4 }))).toBeFalse();
    });
  });

  describe('wearThruster', () => {
    const setup = () => {
      const model = new THREE.Group(), pelvis = Object.assign(new THREE.Bone(), { name: 'b_pelvis' }), file = new THREE.Group();
      model.add(pelvis);
      file.add(Object.assign(new THREE.Mesh(new THREE.BoxGeometry(0.02, 0.03, 0.11), new THREE.MeshStandardMaterial()), { name: 'thruster' }));
      return { model, pelvis, mesh: thrusterIn(file)! };
    };

    it('hangs it at the game\'s marker on the pelvis, sharing its mesh, and as no weapon', () => {
      const { model, pelvis, mesh } = setup();
      wearThruster(THREE, model, mesh);

      const node = model.getObjectByName('thruster')!, own = node.children[0] as THREE.Mesh;
      expect(node.parent).toBe(pelvis);
      expect(node.position.toArray()).toEqual([-0.0529, 0.0301, 0.0009]);
      expect([own.geometry, own.material]).toEqual([mesh.geometry, mesh.material]);
      expect(weaponNodes(model)).toEqual([]);
      // Its long side, z in the file, lies across the body, whose left is the pelvis' y
      const along = new THREE.Vector3(0, 0, 1).applyQuaternion(node.quaternion);
      expect(Math.max(...along.toArray().map(Math.abs))).toBeCloseTo(1, 1);
    });

    it('leaves a Spartan without one when there is no file, no mesh in it, or no pelvis', () => {
      const { model, mesh } = setup(), bare = new THREE.Group();
      wearThruster(THREE, model, thrusterIn(new THREE.Group()));
      wearThruster(THREE, bare, mesh);
      expect([model, bare].map(each => each.getObjectByName('thruster'))).toEqual([undefined, undefined]);
    });
  });
});

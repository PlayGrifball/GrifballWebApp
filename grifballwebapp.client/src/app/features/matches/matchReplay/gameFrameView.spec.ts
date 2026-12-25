import * as THREE from 'three';
import { frameView } from './gameFrameView';

describe('gameFrameView', () => {
  const box = (name: string, x: number, z: number) => {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
    mesh.name = name;
    mesh.position.set(x, 0, z);
    return mesh;
  };
  const stage = () => {
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, 1, 0.1, 100), view = frameView(THREE, scene);
    const names = () => view.see(camera, () => view.scene.children.map(part => part.name || part.type));
    return { scene, camera, view, names };
  };

  it('lists the lights and what the camera sees, in the scene\'s order, and nothing hidden, behind or on another layer', () => {
    const { scene, names } = stage();
    const group = new THREE.Group(), hidden = new THREE.Group(), other = box('other layer', 0, -5), always = box('always', 0, 50);
    other.layers.set(3);
    always.frustumCulled = false;
    const none = new THREE.InstancedMesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial(), 1);
    none.count = 0;
    group.add(box('first', 0, -5), box('behind', 0, 50), new THREE.Sprite(), new THREE.Line(new THREE.BoxGeometry(), new THREE.LineBasicMaterial()));
    group.children[2].position.z = group.children[3].position.z = -5;
    hidden.visible = false;
    hidden.add(box('hidden', 0, -5));
    scene.add(new THREE.PointLight(), group, hidden, other, none, always, box('last', 1, -5));
    scene.updateMatrixWorld();

    expect(names()).toEqual(['PointLight', 'first', 'Sprite', 'Line', 'always', 'last']);
  });

  it('is the scene itself in all but that, and has all of its children outside a frame', () => {
    const { scene, view, camera } = stage();
    scene.background = new THREE.Color(0x123456);
    scene.add(box('behind', 0, 50));
    scene.updateMatrixWorld();

    expect((view.scene as THREE.Scene).isScene).toBeTrue();
    expect(view.scene).not.toBe(scene);
    expect(view.scene.background).toBe(scene.background);
    expect(view.scene.children).toBe(scene.children);
    expect(view.see(camera, () => view.scene.children.length)).toBe(0);
    expect(scene.children).toHaveSize(1);
  });

  it('lists what a piece holds by itself, not twice, and gives it back, a failed drawing too', () => {
    const { scene, camera, view } = stage();
    const armor = box('armor', 0, -5), glow = box('glow', 0, 0);
    armor.add(glow);
    scene.add(armor);
    scene.updateMatrixWorld();

    expect(() => view.see(camera, () => {
      expect(view.scene.children.map(part => part.name)).toEqual(['armor', 'glow']);
      expect(armor.children).toEqual([]);
      throw new Error('lost');
    })).toThrowError('lost');
    expect(armor.children).toEqual([glow]);
    expect(view.scene.children).toBe(scene.children);
  });

  it('passes by bones that hold nothing, and finds what hangs on one', () => {
    const { scene, names } = stage(), root = new THREE.Bone(), hand = new THREE.Bone(), finger = new THREE.Bone();
    root.add(hand, finger);
    hand.add(box('hammer', 0, -5));
    scene.add(root);
    scene.updateMatrixWorld();
    let looked = 0;
    Object.defineProperty(finger, 'visible', { get: () => { looked++; return true; } });

    expect(names()).toEqual(['hammer']);
    expect(names()).toEqual(['hammer']);
    // It is looked at, and not gone through
    expect(looked).toBe(2);
  });

  it('lists one thing alone with the lights, hidden or behind the camera as it may be, and leaves it as it was', () => {
    const { scene, camera, view } = stage();
    const armor = box('armor', 0, 50), glow = box('glow', 0, 0), dark = new THREE.PointLight();
    dark.visible = false;
    armor.add(glow);
    armor.visible = false;
    armor.layers.set(9);
    scene.add(new THREE.PointLight(), dark, box('wall', 0, -5));
    scene.updateMatrixWorld();

    view.alone(armor, camera, () => {
      expect(view.scene.children.map(part => part.name || part.type)).toEqual(['PointLight', 'armor']);
      expect([armor.visible, armor.frustumCulled, armor.layers.test(camera.layers), armor.children]).toEqual([true, false, true, []]);
    });

    expect([armor.visible, armor.frustumCulled, armor.layers.isEnabled(9), armor.layers.isEnabled(0), armor.children]).toEqual([false, true, true, false, [glow]]);
  });

  it('gives what shows under a thing on a layer, wherever the camera looks, and does not go through bones that hold nothing', () => {
    const { view } = stage(), body = new THREE.Group(), spine = new THREE.Bone(), hand = new THREE.Bone(), finger = new THREE.Bone();
    const [armor, hammer, sword, tag, gem] = ['armor', 'hammer', 'sword', 'tag', 'gem'].map(name => box(name, 0, 50));
    for (const part of [armor, hammer, sword, gem]) part.layers.enable(29);
    sword.visible = false;
    hammer.add(gem);
    body.add(armor, tag, spine.add(hand.add(hammer, sword), finger));

    // What the hammer holds is reached from it
    expect(view.on(body, 29).map(part => part.name)).toEqual(['armor', 'hammer']);
    expect(view.on(body, 29)).toHaveSize(2);
    hand.visible = false;
    expect(view.on(body, 29)).toEqual([armor]);
  });

  it('reads a skeleton\'s bones once a frame', () => {
    const { scene, camera, view } = stage();
    const bone = new THREE.Bone(), skeleton = new THREE.Skeleton([bone]);
    const spartan = new THREE.SkinnedMesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
    spartan.frustumCulled = false;
    spartan.add(bone);
    spartan.bind(skeleton);
    const read = spyOn(skeleton, 'update').and.callThrough();
    scene.add(spartan);
    const drawTwice = () => view.see(camera, () => { for (let k = 0; k < 2; k++) skeleton.update(); });

    drawTwice();
    expect(read).toHaveBeenCalledTimes(1);
    drawTwice();
    expect(read).toHaveBeenCalledTimes(1);
    view.next();
    drawTwice();
    expect(read).toHaveBeenCalledTimes(2);
  });
});

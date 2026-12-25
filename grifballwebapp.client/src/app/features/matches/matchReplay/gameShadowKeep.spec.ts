import * as THREE from 'three';
import { CSM } from 'three/examples/jsm/csm/CSM.js';
import { canKeepShadows, castHidden, castMoving, EDGE_TEXELS, HIDDEN_LAYER, KEPT_ROOM, keepShadows, mapsToDraw, MOVER_LAYER, roomLeft, ShadowRenderer, SUN_LAYER } from './gameShadowKeep';

describe('gameShadowKeep', () => {
  const chunks = { ...THREE.ShaderChunk };
  // The cascades put their own light chunks in three.js's
  afterEach(() => { Object.assign(THREE.ShaderChunk, chunks); });

  /** A wall and a camera under a sun in cascades, whose renderer does with the maps what three.js's does, and says so. */
  const stage = () => {
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, 1, 0.2, 700);
    const wall = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
    wall.castShadow = true;
    scene.add(wall);
    const csm = new CSM({ camera, parent: scene, cascades: 4, maxFar: 700, mode: 'practical', shadowMapSize: 2048, lightDirection: new THREE.Vector3(-1, -2, 0.5).normalize(), lightMargin: 2000, lightFar: 4000 });
    let target: unknown = 'the canvas';
    /** What the renderer did since it was last asked. */
    let said: string[] = [];
    const itself = new Set<boolean>();
    const nameOf = (texture: unknown) => {
      const index = csm.lights.findIndex(light => light.shadow.map?.depthTexture === texture);
      return index < 0 ? 'still' : `map ${index}`;
    };
    const renderer: ShadowRenderer = {
      autoClear: true,
      getRenderTarget: () => target,
      setRenderTarget: next => { target = next; },
      clear: () => { said.push('clear'); },
      copyTextureToTexture: (from, to) => { said.push(`${nameOf(from)} to ${nameOf(to)}`); },
      render: (drawn, eye) => {
        if (drawn.children !== scene.children) {
          said.push(`${drawn.children.map(child => child.name).join()} over ${nameOf((target as THREE.WebGLRenderTarget).depthTexture)}, ${renderer.autoClear ? 'cleared' : 'kept'}`);
          return;
        }
        itself.add(drawn === scene);
        scene.updateMatrixWorld();
        csm.lights.forEach((light, index) => {
          const { shadow } = light;
          if (!light.layers.test(eye.layers) || (!shadow.autoUpdate && !shadow.needsUpdate)) return;
          if (!shadow.map) Object.assign(shadow, { map: new THREE.WebGLRenderTarget(4, 4, { depthTexture: new THREE.DepthTexture(4, 4, THREE.UnsignedIntType) }) });
          shadow.updateMatrices(light);
          shadow.needsUpdate = false;
          said.push(`map ${index}`);
        });
      },
    };
    const kept = keepShadows(THREE, renderer, csm, scene, camera);
    /** A frame seen from a place along x: what the renderer did. */
    const frame = (x = 0, movers: THREE.Object3D[] = []) => {
      camera.position.x = x;
      camera.updateMatrixWorld();
      csm.update();
      scene.updateMatrixWorld();
      said = [];
      kept.draw(movers);
      return said;
    };
    return { scene, camera, csm, wall, renderer, kept, frame, target: () => target, drew: () => [...itself] };
  };
  const ALL = ['map 0', 'map 1', 'map 2', 'map 3'];

  it('draws every map once, and none again while nothing changes', () => {
    const { frame, renderer, kept, target, drew } = stage();

    expect(frame()).toEqual(ALL);
    expect(frame()).toEqual([]);
    expect(frame(0.5)).toEqual([]);
    expect(kept.draw()).withContext('nor with nothing said to move').toEqual([]);
    expect([renderer.autoClear, target()]).toEqual([true, 'the canvas']);
    // The scene itself is never drawn for the sun: its lights stay those three.js has for it
    expect(drew()).toEqual([false]);
  });

  it('gives each map more room, in texels as large as before, so a kept map lies on the court as a new one would', () => {
    const { csm, frame } = stage();
    const plain = new CSM({ camera: new THREE.PerspectiveCamera(45, 1, 0.2, 700), parent: new THREE.Scene(), cascades: 4, maxFar: 700, mode: 'practical', shadowMapSize: 2048, lightMargin: 2000, lightFar: 4000 });

    csm.lights.forEach(({ shadow }, index) => {
      const before = plain.lights[index].shadow.camera, { camera } = shadow;
      expect(shadow.mapSize.x).toBe(2048 * KEPT_ROOM);
      expect((camera.right - camera.left) / shadow.mapSize.x).toBeCloseTo((before.right - before.left) / 2048, 10);
      expect((camera.top - camera.bottom) / shadow.mapSize.y).toBeCloseTo((before.top - before.bottom) / 2048, 10);
    });
    // Drawn again from elsewhere, a map has moved by whole texels
    frame();
    const first = csm.lights.map(light => light.shadow.matrix.clone());
    frame(400);
    csm.lights.forEach(({ shadow }, index) => {
      const at = new THREE.Vector3(3, 1, -7), was = at.clone().applyMatrix4(first[index]), is = at.applyMatrix4(shadow.matrix);
      for (const axis of ['x', 'y'] as const) {
        const texels = (is[axis] - was[axis]) * shadow.mapSize.x;
        expect(Math.abs(texels)).toBeGreaterThan(1);
        expect(Math.abs(texels - Math.round(texels))).toBeLessThan(0.01);
      }
    });
  });

  it('always covers the view, drawing at most one map a frame while the camera glides', () => {
    const { csm, camera, frame } = stage();
    frame();
    let drawn = 0;
    for (let x = 0.5; x <= 150; x += 0.5) {
      const now = frame(x);
      expect(now.length).toBeLessThanOrEqual(1);
      drawn += now.length;
      csm.lights.forEach((light, index) => {
        const { near, far } = csm.frustums[index].vertices;
        const corners = [...near, ...far].map(corner => corner.clone().applyMatrix4(camera.matrixWorld));
        expect(roomLeft(corners, light.shadow.matrix, new THREE.Vector3())).toBeGreaterThanOrEqual(EDGE_TEXELS / csm.shadowMapSize);
      });
    }
    expect(drawn).toBeGreaterThan(0);
    // A camera that jumps has left them all
    expect(frame(5000)).toEqual(ALL);
  });

  it('chooses every map the view has left, else the one that runs out first, else none', () => {
    expect(mapsToDraw([0.2, -0.1, 0.02, -Infinity], 0.01, 0.05)).toEqual([1, 3]);
    expect(mapsToDraw([0.2, 0.04, 0.02, 0.1], 0.01, 0.05)).toEqual([2]);
    expect(mapsToDraw([0.2, 0.06, 0.07, 0.1], 0.01, 0.05)).toEqual([]);
    expect(mapsToDraw([], 0.01, 0.05)).toEqual([]);
  });

  it('draws them again when a caster goes or comes back, or when told that others cast', () => {
    const { wall, kept, frame } = stage();
    frame();
    wall.visible = false;
    expect(frame()).toEqual(ALL);
    expect(frame()).toEqual([]);
    wall.visible = true;
    expect(frame()).toEqual(ALL);
    // Hidden from the camera alone, it casts as before
    wall.layers.set(HIDDEN_LAYER);
    expect(frame()).toEqual([]);
    kept.changed();
    expect(frame()).toEqual(ALL);
    // The whole court is asked for only then
    const whole = jasmine.createSpy('whole');
    kept.draw([], whole);
    expect(whole).not.toHaveBeenCalled();
    kept.changed();
    kept.draw([], whole);
    expect(whole).toHaveBeenCalledTimes(1);
  });

  it('draws what moves over a copy of the still map, in the cascades it is seen in, and puts the still map back after', () => {
    const { scene, frame, kept } = stage();
    const spartan = new THREE.Group();
    spartan.name = 'spartan';
    spartan.position.set(0, 0, -20);
    scene.add(spartan);

    expect(frame(0, [spartan])).toEqual([...ALL, 'clear', 'map 0 to still', 'spartan over map 0, kept']);
    expect(spartan.parent).toBe(scene);
    // Next frame: the court without it, then it where it is now
    expect(frame(0, [spartan])).toEqual(['still to map 0', 'spartan over map 0, kept']);
    // Far off, it is seen in another map: the first is the still court's again
    spartan.position.z = -550;
    expect(frame(0, [spartan])).toEqual(['still to map 0', 'clear', 'map 3 to still', 'spartan over map 3, kept']);
    expect(frame()).toEqual(['still to map 3']);
    expect(frame()).toEqual([]);
    // Behind the camera it is in none
    spartan.position.z = 100;
    expect(frame(0, [spartan])).toEqual([]);
    expect(() => kept.dispose()).not.toThrow();
  });

  it('draws of what moves the parts it is told cast, each mover looked through once for all its maps', () => {
    const { scene, csm, frame, kept, renderer } = stage(), spartan = new THREE.Group(), armor = new THREE.Mesh();
    frame();
    // Where two maps meet
    spartan.position.set(0, 0, -csm.breaks[0] * 700);
    spartan.add(armor);
    scene.add(spartan);
    scene.updateMatrixWorld(true);
    const drawn: THREE.Object3D[][] = [], render = renderer.render, casting = jasmine.createSpy('casting').and.returnValue([armor]);
    renderer.render = (what, eye) => {
      if (what.name === 'shadow-movers') drawn.push([...what.children]);
      render(what, eye);
    };

    kept.draw([spartan], undefined, null, casting);

    expect(drawn).toEqual([[armor], [armor]]);
    expect(casting).toHaveBeenCalledOnceWith(spartan);
    expect(armor.parent).toBe(spartan);
  });

  it('copies no map that the renderer has not made', () => {
    const { scene, frame, renderer } = stage(), behind = new THREE.Group();
    const render = renderer.render = jasmine.createSpy('render');
    behind.position.set(0, 0, 100);
    scene.add(behind);

    expect(frame(0, [behind])).toEqual([]);
    expect(render).withContext('the still court alone').toHaveBeenCalledTimes(1);
  });

  it('has the solid parts of what moves cast, and all of it take shadows', () => {
    const root = new THREE.Group();
    const add = (material: THREE.Material | THREE.Material[]) => {
      const mesh = new THREE.Mesh(new THREE.BoxGeometry(), material);
      root.add(mesh);
      return mesh;
    };
    const armor = add(new THREE.MeshStandardMaterial()), both = add([new THREE.MeshStandardMaterial(), new THREE.MeshStandardMaterial({ transparent: true })]);
    const visor = add(new THREE.MeshStandardMaterial({ transparent: true })), blade = add(new THREE.ShaderMaterial());

    castMoving(root);
    expect([armor, both, visor, blade].map(mesh => mesh.layers.isEnabled(MOVER_LAYER))).toEqual([true, false, false, false]);
    expect([armor, both, visor, blade].every(mesh => mesh.receiveShadow && mesh.layers.isEnabled(0))).toBeTrue();
  });

  it('has a cascade see the pieces hidden from the camera, and the sun\'s own drawing the lights alone', () => {
    const { csm, camera } = stage(), hidden = new THREE.Object3D();
    hidden.layers.set(HIDDEN_LAYER);
    for (const light of csm.lights) {
      castHidden(light);
      expect(hidden.layers.test(light.shadow.camera.layers)).toBeTrue();
      expect([light.layers.isEnabled(SUN_LAYER), light.layers.isEnabled(0)]).toEqual([true, true]);
    }
    expect(hidden.layers.test(camera.layers)).toBeFalse();
  });

  it('keeps no maps with a renderer that cannot copy them', () => {
    const { renderer } = stage();
    expect(canKeepShadows(renderer)).toBeTrue();
    expect(canKeepShadows({ ...renderer, copyTextureToTexture: undefined })).toBeFalse();
    expect(canKeepShadows(null)).toBeFalse();
  });
});

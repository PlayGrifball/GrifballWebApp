import { TestBed } from '@angular/core/testing';
import { AppLog } from '@core/telemetry/appLog';
import { movingTriangle, skipHeavyGraphics, triangle, triangleWith, webgl } from '@shared/testing/spartanModels';
import { boundsOf, createLineupScene, LINEUP_SCENE, LINEUP_SPACING, lineupWidth, PHONE_WIDTH, shrinkTextures, textureSize } from './lineupScene';

describe('lineupWidth', () => {
  it('frames at least three places, so one or two Spartans are not shown huge', () => {
    expect(lineupWidth(1)).toBeCloseTo(3 * LINEUP_SPACING, 5);
    expect(lineupWidth(3)).toBeCloseTo(3 * LINEUP_SPACING, 5);
    expect(lineupWidth(5)).toBeCloseTo(5 * LINEUP_SPACING, 5);
  });
});

describe('textureSize', () => {
  it('keeps textures at the Spartan\'s height on screen, a power of two from 128 to 512', () => {
    expect(textureSize(1200, 100)).toBe(128);
    expect(textureSize(1200, 255)).toBe(128);
    expect(textureSize(1200, 256)).toBe(256);
    // A desktop row (~520 CSS pixels tall): a Spartan ~437 device pixels at 1x, ~874 at 2x
    expect(textureSize(1200, 437)).toBe(256);
    expect(textureSize(1200, 874)).toBe(512);
    expect(textureSize(1200, 4000)).toBe(512);
  });

  it('keeps 128 on a phone, however many pixels its screen has', () => {
    expect(textureSize(PHONE_WIDTH - 1, 2000)).toBe(128);
    expect(textureSize(PHONE_WIDTH, 2000)).toBe(512);
  });

  it('says nothing before the canvas has a size', () => {
    expect(textureSize(0, 0)).toBeNull();
    expect(textureSize(1200, 0)).toBeNull();
  });
});

describe('boundsOf', () => {
  it('measures a skinned model where its bones put it, before it has ever been drawn', async () => {
    const THREE = await import('three');
    // One triangle bound to one bone, which stands it two metres to the right
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.Float32BufferAttribute([0, 0, 0, 1, 0, 0, 0, 1, 0], 3));
    geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 4));
    geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0], 4));
    const bone = new THREE.Bone();
    const mesh = new THREE.SkinnedMesh(geometry, new THREE.MeshBasicMaterial());
    const model = new THREE.Group().add(bone, mesh);
    mesh.bind(new THREE.Skeleton([bone]));
    bone.position.x = 2;

    const box = boundsOf(THREE, model);

    expect(box.min.x).toBeCloseTo(2, 5);
    expect(box.max.x).toBeCloseTo(3, 5);
  });
});

describe('shrinkTextures', () => {
  const bitmap = async (width: number, height: number) => createImageBitmap(new ImageData(width, height));
  const warnings = () => jasmine.createSpyObj<AppLog>('AppLog', ['warn']);
  const mesh = (THREE: typeof import('three'), material: InstanceType<typeof import('three').Material> | InstanceType<typeof import('three').Material>[]) => new THREE.Mesh(new THREE.BufferGeometry(), material);

  it('scales every picture larger than the size down to it, keeping its shape, and lets go of the full size one', async () => {
    const THREE = await import('three');
    const big = await bitmap(64, 16);
    const map = new THREE.Texture(big);
    const small = new THREE.Texture(await bitmap(8, 8));
    const smallImage = small.image;
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshStandardMaterial({ map, normalMap: small })));
    const versions = [map.source.version, small.source.version];

    await shrinkTextures(THREE, root, 16, warnings());

    expect([map.image.width, map.image.height]).toEqual([16, 4]);
    expect(small.image).toBe(smallImage);
    expect([map.source.version, small.source.version]).toEqual([versions[0] + 1, versions[1]]);
    // A closed bitmap has no size left
    expect(big.width).toBe(0);
  });

  it('scales a picture that cloned textures share once', async () => {
    const THREE = await import('three');
    const map = new THREE.Texture(await bitmap(64, 64));
    const clone = map.clone();
    const scale = spyOn(window, 'createImageBitmap').and.callThrough();
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshStandardMaterial({ map, emissiveMap: clone })));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(scale).toHaveBeenCalledTimes(1);
    expect(clone.image).toBe(map.image);
    expect(clone.image.width).toBe(16);
  });

  it('leaves the energy sword blade\'s pictures as they are (its palette is looked up a row at a time), not the rest of its mesh\'s', async () => {
    const THREE = await import('three');
    const palette = new THREE.Texture(await bitmap(64, 8));
    const image = palette.image;
    const hilt = new THREE.Texture(await bitmap(64, 64));
    const blade = new THREE.ShaderMaterial({ uniforms: { palette: { value: palette } } });
    const root = new THREE.Group().add(mesh(THREE, [blade, new THREE.MeshBasicMaterial({ map: hilt })]));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(palette.image).toBe(image);
    expect(hilt.image.width).toBe(16);
  });

  it('keeps a picture it cannot scale (the browser short of memory) full size, and says so', async () => {
    const THREE = await import('three');
    const map = new THREE.Texture(await bitmap(64, 64));
    const image = map.image;
    spyOn(window, 'createImageBitmap').and.rejectWith(new DOMException('out of memory', 'InvalidStateError'));
    const log = warnings();
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshBasicMaterial({ map })));

    await shrinkTextures(THREE, root, 16, log);

    expect(map.image).toBe(image);
    expect(image.width).toBe(64);
    expect(log.warn).toHaveBeenCalled();
  });

  it('leaves a texture with no picture be', async () => {
    const THREE = await import('three');
    const empty = new THREE.Texture();
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshBasicMaterial({ map: empty })));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(empty.source.version).toBe(0);
  });
});

describe('createLineupScene', () => {
  const log = () => jasmine.createSpyObj<AppLog>('AppLog', ['warn']);
  const none = () => undefined;
  /** The triangle with a size × size picture on it. */
  const texturedTriangle = (size: number): string => {
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    const picture = document.createElement('canvas');
    picture.width = picture.height = size;
    gltf.images = [{ uri: picture.toDataURL('image/png') }];
    gltf.textures = [{ source: 0 }];
    gltf.materials = [{ pbrMetallicRoughness: { baseColorTexture: { index: 0 } } }];
    gltf.meshes[0].primitives[0].material = 0;
    return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
  };
  /** Says whether the canvas is on screen, as the browser's IntersectionObserver would. */
  let onScreen: (seen: boolean) => void;
  let watched: jasmine.Spy;

  const realObserver = window.IntersectionObserver;

  beforeEach(async () => {
    await skipHeavyGraphics();
    watched = jasmine.createSpy('disconnect');
    const disconnect = watched;
    window.IntersectionObserver = class {
      constructor(callback: IntersectionObserverCallback) {
        onScreen = seen => callback([{ isIntersecting: seen } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
      }
      observe(): void { /* the test says when it is on screen */ }
      unobserve(): void { /* nothing to stop */ }
      disconnect(): void { disconnect(); }
      takeRecords(): IntersectionObserverEntry[] { return []; }
    } as unknown as typeof IntersectionObserver;
  });

  afterEach(() => { window.IntersectionObserver = realObserver; });

  const reducedMotion = (reduced: boolean) => {
    const matchMedia = window.matchMedia.bind(window);
    spyOn(window, 'matchMedia').and.callFake(query => query.includes('reduced-motion') ? { matches: reduced } as MediaQueryList : matchMedia(query));
  };

  it('draws at the canvas\'s size on screen', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    // A size as if laid out, without putting it on the page
    const canvas = document.createElement('canvas');
    Object.defineProperties(canvas, { clientWidth: { value: 300 }, clientHeight: { value: 100 } });

    const scene = await createLineupScene(canvas, 3, none, log());

    const ratio = Math.min(window.devicePixelRatio, 2);
    expect([canvas.width, canvas.height]).toEqual([Math.floor(300 * ratio), Math.floor(100 * ratio)]);
    scene.dispose();
  }, 30000);

  it('stands each model in its own place, feet on the floor, left to right', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());

    await scene.place(0, triangle, []);
    await scene.place(2, triangle, []);

    // The triangle, a metre along x (the model's front), turned to face the camera runs a metre towards it: its middle
    // is on its place's line, half a metre forward, and it stands on y = 0
    const [left, right] = add.calls.all().slice(-2).map(c => c.args[0].position);
    expect(left.y).toBeCloseTo(0, 5);
    expect(left.x).toBeCloseTo(-LINEUP_SPACING, 5);
    expect(right.x).toBeCloseTo(LINEUP_SPACING, 5);
    expect(left.z).toBeCloseTo(-0.5, 5);
    scene.dispose();
  }, 30000);

  for (const { clip, facing, turn } of [
    { clip: 'Floss', facing: 'faces the camera', turn: -Math.PI / 2 },
    { clip: 'Twerk', facing: 'turns its back to the camera', turn: Math.PI / 2 },
  ]) {
    it(`stands a Spartan doing the ${clip} so it ${facing} (a model's front is its +x)`, async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const THREE = await import('three');
      const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
      const matchMedia = window.matchMedia.bind(window);
      spyOn(window, 'matchMedia').and.callFake(query => query.includes('reduced-motion') ? { matches: false } as MediaQueryList : matchMedia(query));
      const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());

      await scene.place(0, triangleWith(clip), [clip]);

      const model = add.calls.mostRecent().args[0];
      expect(model.rotation.y).toBeCloseTo(turn, 5);
      // Its front, turned, points at the camera (+z) or away
      const front = new THREE.Vector3(1, 0, 0).applyEuler(model.rotation);
      expect(front.z).toBeCloseTo(clip === 'Twerk' ? -1 : 1, 5);
      scene.dispose();
    }, 30000);
  }

  it('plays the first of the clips asked for that the model has, and none when it has none of them', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    reducedMotion(false);
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());

    expect(await scene.place(0, triangleWith('Floss'), ['Twerk', 'Floss', 'stance'])).toBe('Floss');
    expect(await scene.place(1, triangleWith('Floss'), ['Twerk', 'stance'])).toBeNull();
    scene.dispose();
  }, 30000);

  it('stands everyone in their stance, not their move, for a visitor who asked for reduced motion', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    reducedMotion(true);
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());

    expect(await scene.place(0, triangleWith('Floss'), ['Floss', 'stance'])).toBeNull();
    expect(await scene.place(1, triangleWith('stance'), ['Floss', 'stance'])).toBe('stance');
    scene.dispose();
  }, 30000);

  it('draws only while the row is on screen', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const frames = window.requestAnimationFrame as jasmine.Spy<typeof window.requestAnimationFrame>;
    const cancel = spyOn(window, 'cancelAnimationFrame');
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());
    const before = frames.calls.count();

    onScreen(true);
    expect(frames.calls.count()).toBe(before + 1);
    onScreen(false);
    expect(cancel).toHaveBeenCalled();

    scene.dispose();
    expect(watched).toHaveBeenCalled();
    // Disposed, it stays stopped
    onScreen(true);
    expect(frames.calls.count()).toBe(before + 1);
  }, 30000);

  for (const { motion, reduced, index, x } of [
    { motion: 'plays each clip on as frames are drawn', reduced: false, index: 0, x: 2.05 },
    { motion: 'starts each place at its own point of its clip, so two of the same move are not in step', reduced: false, index: 1, x: 2.42 },
    { motion: 'holds the first frame for a visitor who asked for reduced motion', reduced: true, index: 1, x: 2 },
  ]) {
    it(motion, async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const THREE = await import('three');
      const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
      reducedMotion(reduced);
      let now = 1000;
      spyOn(performance, 'now').and.callFake(() => now);
      const frames = window.requestAnimationFrame as jasmine.Spy<typeof window.requestAnimationFrame>;
      const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());
      await scene.place(index, movingTriangle(), ['stance']);
      const shown = add.calls.mostRecent().args[0];
      const before = frames.calls.count();
      onScreen(true);

      now += 50;
      // A still row asks for no frames at all
      if (reduced) expect(frames.calls.count()).toBe(before);
      else frames.calls.mostRecent().args[0](now);

      expect(shown.children[0].position.x).toBeCloseTo(x, 5);
      scene.dispose();
    }, 30000);
  }

  it('gives the WebGL context back when disposed, and frees the room it lit the scene with', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { RoomEnvironment } = await import('three/examples/jsm/environments/RoomEnvironment.js');
    const room = spyOn(RoomEnvironment.prototype, 'dispose').and.callThrough();
    const canvas = document.createElement('canvas');
    const scene = await createLineupScene(canvas, 3, none, log());
    expect(room).toHaveBeenCalledTimes(1);
    const gl = canvas.getContext('webgl2')!;

    scene.dispose();

    expect(gl.isContextLost()).toBeTrue();
  }, 30000);

  it('stops, and says so, when the browser takes its WebGL context away', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const lost = jasmine.createSpy('lost');
    const cancel = spyOn(window, 'cancelAnimationFrame');
    const canvas = document.createElement('canvas');
    const scene = await createLineupScene(canvas, 3, lost, log());
    onScreen(true);

    const event = new Event('webglcontextlost', { cancelable: true });
    canvas.dispatchEvent(event);

    expect(lost).toHaveBeenCalledTimes(1);
    expect(event.defaultPrevented).toBeTrue();
    expect(cancel).toHaveBeenCalled();
    // Nothing more stands in it
    expect(await scene.place(0, triangle, [])).toBeNull();
    scene.dispose();
    // Its own giving back of the context is not a loss to report
    expect(lost).toHaveBeenCalledTimes(1);
  }, 30000);

  it('adds no model that finishes loading after it is disposed, and lets go of those it stood', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    const remove = spyOn(THREE.Scene.prototype, 'remove').and.callThrough();
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());
    await scene.place(0, triangle, []);
    const stood = add.calls.mostRecent().args[0];
    const before = add.calls.count();

    const late = scene.place(1, triangleWith('Floss'), ['Floss']);
    scene.dispose();

    expect(await late).toBeNull();
    expect(add.calls.count()).toBe(before);
    expect(remove.calls.allArgs().map(a => a[0])).toContain(stood);
  }, 30000);

  it('stands a model with its textures scaled down to its size on screen', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    const canvas = document.createElement('canvas');
    // 600 pixels wide: a phone's
    Object.defineProperties(canvas, { clientWidth: { value: 600 }, clientHeight: { value: 200 } });
    const scene = await createLineupScene(canvas, 3, none, log());

    await scene.place(0, texturedTriangle(256), []);

    const mesh = add.calls.mostRecent().args[0].children[0] as unknown as { material: { map: { image: { width: number } } } };
    expect(mesh.material.map.image.width).toBe(128);
    scene.dispose();
  }, 30000);

  it('keeps a model\'s textures as they are while the canvas has no size yet', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());

    await scene.place(0, texturedTriangle(256), []);

    const mesh = add.calls.mostRecent().args[0].children[0] as unknown as { material: { map: { image: { width: number } } } };
    expect(mesh.material.map.image.width).toBe(256);
    scene.dispose();
  }, 30000);

  it('refuses a model that is not one', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const scene = await createLineupScene(document.createElement('canvas'), 3, none, log());

    await expectAsync(scene.place(0, 'data:model/gltf+json;base64,e30=', [])).toBeRejected();
    scene.dispose();
  }, 30000);

  it('is what the scene token gives by default, logging through the app\'s log', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    TestBed.overrideProvider(AppLog, { useValue: log() });

    const scene = await TestBed.inject(LINEUP_SCENE)(document.createElement('canvas'), 2, none);

    expect(await scene.place(0, triangle, [])).toBeNull();
    scene.dispose();
  }, 30000);
});

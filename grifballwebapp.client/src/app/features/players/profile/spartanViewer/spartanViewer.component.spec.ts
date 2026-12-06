import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AppLog } from '@core/telemetry/appLog';
import { ENERGY_SWORD_EXTENSION } from './energySword';
import { createSpartanScene, keepInView, releaseModel, SPARTAN_SCENE, SpartanScene, SpartanSceneFactory } from './spartanScene';
import { SpartanViewerComponent } from './spartanViewer.component';
import { movingTriangle, skipHeavyGraphics, texturedTriangle, triangle, triangleWith, webgl } from '@shared/testing/spartanModels';
import { FACING_CAMERA } from './spartanModel';

describe('SpartanViewerComponent', () => {
  let shown: string[];
  let played: string[];
  let disposed: number;
  let scene: SpartanScene;

  beforeEach(() => {
    shown = [];
    played = [];
    disposed = 0;
    scene = { show: async url => { shown.push(url); return ["neutral", "stance"]; }, play: clip => { played.push(clip); }, dispose: () => { disposed++; } };
  });

  function create(factory: SpartanSceneFactory, url = '/a.glb'): ComponentFixture<SpartanViewerComponent> {
    TestBed.configureTestingModule({ providers: [{ provide: SPARTAN_SCENE, useValue: factory }] });
    const fixture = TestBed.createComponent(SpartanViewerComponent);
    fixture.componentRef.setInput('url', url);
    fixture.detectChanges();
    return fixture;
  }
  async function settle(f: ComponentFixture<SpartanViewerComponent>): Promise<void> {
    for (let i = 0; i < 3; i++) {
      await f.whenStable();
      f.detectChanges();
      await new Promise<void>(resolve => setTimeout(resolve));
    }
  }
  const text = (f: ComponentFixture<SpartanViewerComponent>) => (f.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

  it('says it is loading, then shows the model in the canvas it made the scene for', async () => {
    let canvas: HTMLCanvasElement | undefined;
    const fixture = create(async c => { canvas = c; return scene; });
    expect(text(fixture)).toContain('Loading the 3D model');

    await settle(fixture);

    expect(canvas).toBe((fixture.nativeElement as HTMLElement).querySelector('canvas')!);
    expect(shown).toEqual(['/a.glb']);
    expect(fixture.componentInstance.state()).toBe('ready');
    expect(text(fixture)).not.toContain('3D model');
  });

  it('poses the model with the clip, and again when the clip changes', async () => {
    const fixture = create(async () => scene);
    fixture.componentRef.setInput('clip', 'neutral');
    await settle(fixture);

    fixture.componentRef.setInput('clip', 'stance');
    await settle(fixture);

    expect(played).toContain('neutral');
    expect(played.at(-1)).toBe('stance');
  });

  it('tells which clips the model has once it is shown', async () => {
    const fixture = create(async () => scene);
    const named: (readonly string[])[] = [];
    fixture.componentInstance.clipNames.subscribe(names => named.push(names));
    await settle(fixture);

    expect(named).toEqual([['neutral', 'stance']]);
  });

  it('tells there are no clips when the next model cannot be read', async () => {
    const fixture = create(async () => scene);
    const named: (readonly string[])[] = [];
    fixture.componentInstance.clipNames.subscribe(names => named.push(names));
    await settle(fixture);

    scene.show = async () => { throw new Error('bad glb'); };
    fixture.componentRef.setInput('url', '/b.glb');
    await settle(fixture);

    expect(named).toEqual([['neutral', 'stance'], []]);
  });

  it('ignores a slow model that fails after a newer one was shown', async () => {
    const pending: { resolve: (names: string[]) => void; reject: (e: Error) => void }[] = [];
    scene.show = url => { shown.push(url); return new Promise((resolve, reject) => pending.push({ resolve, reject })); };
    const fixture = create(async () => scene);
    const named: (readonly string[])[] = [];
    fixture.componentInstance.clipNames.subscribe(names => named.push(names));
    await settle(fixture);
    fixture.componentRef.setInput('url', '/b.glb');
    await settle(fixture);

    pending[1].resolve(['neutral', 'stance']);
    pending[0].reject(new Error('bad glb'));
    await settle(fixture);

    expect(named).toEqual([['neutral', 'stance']]);
    expect(fixture.componentInstance.state()).toBe('ready');
  });

  it('tells only the clips of the newest model when a slow one is overtaken', async () => {
    const pending: ((names: string[]) => void)[] = [];
    scene.show = url => { shown.push(url); return new Promise(resolve => pending.push(resolve)); };
    const fixture = create(async () => scene);
    const named: (readonly string[])[] = [];
    fixture.componentInstance.clipNames.subscribe(names => named.push(names));
    await settle(fixture);
    fixture.componentRef.setInput('url', '/b.glb');
    await settle(fixture);

    pending[1](['neutral', 'Ruthless War Club']);
    pending[0](['neutral', 'stance']);
    await settle(fixture);

    expect(shown).toEqual(['/a.glb', '/b.glb']);
    expect(named).toEqual([['neutral', 'Ruthless War Club']]);
  });

  it('shows the next model when the address changes', async () => {
    const fixture = create(async () => scene);
    await settle(fixture);

    fixture.componentRef.setInput('url', '/b.glb');
    await settle(fixture);

    expect(shown).toEqual(['/a.glb', '/b.glb']);
  });

  it('says so when the browser cannot draw it', async () => {
    const fixture = create(async () => { throw new Error('no WebGL'); });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.componentInstance.state()).toBe('unavailable');
    expect(text(fixture)).toContain('The 3D model cannot be shown here.');
  });

  it('says so when the model cannot be read', async () => {
    scene.show = async () => { throw new Error('bad glb'); };
    const fixture = create(async () => scene);
    await settle(fixture);

    expect(fixture.componentInstance.state()).toBe('unavailable');
  });

  it('lets go of the scene when it goes away', async () => {
    const fixture = create(async () => scene);
    await settle(fixture);

    fixture.destroy();

    expect(disposed).toBe(1);
  });

  it('lets go of a scene that was made after it went away', async () => {
    let finish!: (s: SpartanScene) => void;
    const fixture = create(() => new Promise<SpartanScene>(resolve => { finish = resolve; }));
    await Promise.resolve();
    fixture.destroy();

    finish(scene);
    await Promise.resolve();
    await Promise.resolve();

    expect(disposed).toBe(1);
    expect(shown).toEqual([]);
  });
});

describe('releaseModel', () => {
  it('takes the model out of the scene and frees what it holds, textures included', async () => {
    const THREE = await import('three');
    const scene = new THREE.Scene();
    const texture = new THREE.Texture();
    const material = new THREE.MeshStandardMaterial({ map: texture });
    const geometry = new THREE.BufferGeometry();
    const group = new THREE.Group();
    group.add(new THREE.Mesh(geometry, [material]), new THREE.Mesh(geometry, material), new THREE.Group());
    scene.add(group);
    const freed = { texture: 0, material: 0, geometry: 0 };
    texture.addEventListener('dispose', () => freed.texture++);
    material.addEventListener('dispose', () => freed.material++);
    geometry.addEventListener('dispose', () => freed.geometry++);

    releaseModel(THREE, scene, group);

    expect(scene.children).toEqual([]);
    expect(freed.texture).toBeGreaterThan(0);
    expect(freed.material).toBeGreaterThan(0);
    expect(freed.geometry).toBeGreaterThan(0);
  });

  it('is what the scene token gives by default, logging through the app\'s log', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    TestBed.overrideProvider(AppLog, { useValue: jasmine.createSpyObj<AppLog>('AppLog', ['warn']) });
    const canvas = document.createElement('canvas');
    await skipHeavyGraphics();

    const scene = await TestBed.inject(SPARTAN_SCENE)(canvas);
    scene.dispose();

    expect(scene.show).toEqual(jasmine.any(Function));
  }, 30000);
});

describe('createSpartanScene', () => {
  beforeEach(skipHeavyGraphics);

  it('shows a model and lets go of it, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    // A size as if laid out, without putting it on the page
    const canvas = document.createElement('canvas');
    Object.defineProperties(canvas, { clientWidth: { value: 200 }, clientHeight: { value: 100 } });
    const scene = await createSpartanScene(canvas, jasmine.createSpyObj<AppLog>('AppLog', ['warn']));

    await scene.show(triangle);
    await scene.show(triangle);
    scene.dispose();

    // Drawn at the canvas's size on screen
    const ratio = Math.min(window.devicePixelRatio, 2);
    expect([canvas.width, canvas.height]).toEqual([Math.floor(200 * ratio), Math.floor(100 * ratio)]);
  }, 30000);

  it('adds only the newest model, and none once it is disposed', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    const canvas = document.createElement('canvas');
    const scene = await createSpartanScene(canvas, jasmine.createSpyObj<AppLog>('AppLog', ['warn']));

    const before = add.calls.count();
    // The older model is never shown, and the newer one has no clips
    expect(await Promise.all([scene.show(triangle), scene.show(triangle)])).toEqual([[], []]);
    const afterBoth = add.calls.count();
    expect(afterBoth - before).toBe(1);

    const late = scene.show(triangle);
    scene.dispose();
    await late;
    expect(add.calls.count()).toBe(afterBoth);
  }, 30000);

  it('poses the model with the clip asked for, before or after it loads, and leaves it be for a clip it lacks', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const stop = spyOn(THREE.AnimationMixer.prototype, 'stopAllAction').and.callThrough();
    const canvas = document.createElement('canvas');
    const scene = await createSpartanScene(canvas, jasmine.createSpyObj<AppLog>('AppLog', ['warn']));

    scene.play('stance');
    expect(await scene.show(triangleWith('stance'))).toEqual(['stance']);
    expect(stop).toHaveBeenCalledTimes(1);
    // Asked for again, the clip that is playing goes on from where it is
    scene.play('stance');
    scene.play('missing');
    expect(stop).toHaveBeenCalledTimes(1);
    // Back from a clip the model lacks, it still is the one playing
    scene.play('stance');
    expect(stop).toHaveBeenCalledTimes(1);
    scene.dispose();
  }, 30000);

  for (const { motion, reduced, after, x } of [
    { motion: 'plays the clip on as frames are drawn', reduced: false, after: 50, x: 2.05 },
    { motion: 'moves a clip on by no more than a tenth of a second after a stalled frame', reduced: false, after: 500, x: 2.1 },
    { motion: 'holds the first frame for a visitor who asked for reduced motion', reduced: true, after: 50, x: 2 },
  ]) {
    it(motion, async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const THREE = await import('three');
      const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
      const matchMedia = window.matchMedia.bind(window);
      spyOn(window, 'matchMedia').and.callFake(query => query.includes('reduced-motion') ? { matches: reduced } as MediaQueryList : matchMedia(query));
      let now = 1000;
      spyOn(performance, 'now').and.callFake(() => now);
      const frames = window.requestAnimationFrame as jasmine.Spy<typeof window.requestAnimationFrame>;
      const scene = await createSpartanScene(document.createElement('canvas'), jasmine.createSpyObj<AppLog>('AppLog', ['warn']));
      scene.play('stance');
      await scene.show(movingTriangle());
      const shown = add.calls.mostRecent().args[0];

      now += after;
      frames.calls.mostRecent().args[0](now);

      expect(shown.children[0].position.x).toBeCloseTo(x, 5);
      scene.dispose();
    }, 30000);
  }

  it('leaves a model with a one-frame clip in its pose as frames are drawn', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    let now = 1000;
    spyOn(performance, 'now').and.callFake(() => now);
    const frames = window.requestAnimationFrame as jasmine.Spy<typeof window.requestAnimationFrame>;
    const scene = await createSpartanScene(document.createElement('canvas'), jasmine.createSpyObj<AppLog>('AppLog', ['warn']));
    scene.play('stance');
    await scene.show(triangleWith('stance'));
    const shown = add.calls.mostRecent().args[0];

    for (now of [1016, 1032]) frames.calls.mostRecent().args[0](now);

    expect(shown.children[0].position.x).toBe(5);
    scene.dispose();
  }, 30000);

  it('never leaves a skinned mesh out of a frame for where it was first posed', async () => {
    const THREE = await import('three');
    const skinned = new THREE.SkinnedMesh();
    const plain = new THREE.Mesh();
    const group = new THREE.Group().add(new THREE.Group().add(skinned), plain);

    keepInView(THREE, group);

    expect([skinned.frustumCulled, plain.frustumCulled]).toEqual([false, true]);
  });

  it('frees the skeleton of a skinned mesh it lets go of', async () => {
    const THREE = await import('three');
    const skinned = new THREE.SkinnedMesh();
    skinned.bind(new THREE.Skeleton([new THREE.Bone()]));
    const dispose = spyOn(skinned.skeleton, 'dispose');
    const group = new THREE.Group().add(skinned);

    releaseModel(THREE, new THREE.Scene(), group);

    expect(dispose).toHaveBeenCalled();
  });

  // The triangle drawn as an energy sword blade, every texture it needs the same one white dot
  const bladeTriangle = (): string => {
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    const dot = document.createElement('canvas').toDataURL('image/png');
    const slots = ['AlphaMap', 'EnergyLayer1', 'EnergyLayer2', 'Flowmap', 'FlowmapOffset', 'Palette', 'RevealGradient', 'UvDistort'];
    gltf.images = [{ uri: dot }];
    gltf.textures = [{ source: 0 }];
    gltf.materials = [{ extensions: { [ENERGY_SWORD_EXTENSION]: { textures: Object.fromEntries(slots.map(slot => [slot, 0])), values: {} } } }];
    gltf.extensionsUsed = [ENERGY_SWORD_EXTENSION];
    gltf.meshes[0].primitives[0].material = 0;
    return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
  };

  for (const { motion, reduced, time } of [
    { motion: 'moves an energy sword blade as frames are drawn', reduced: false, time: 2 },
    { motion: 'holds an energy sword blade still for a visitor who asked for reduced motion', reduced: true, time: 0 },
  ]) {
    it(motion, async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const THREE = await import('three');
      const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
      const matchMedia = window.matchMedia.bind(window);
      spyOn(window, 'matchMedia').and.callFake(query => query.includes('reduced-motion') ? { matches: reduced } as MediaQueryList : matchMedia(query));
      let now = 1000;
      spyOn(performance, 'now').and.callFake(() => now);
      const frames = window.requestAnimationFrame as jasmine.Spy<typeof window.requestAnimationFrame>;
      const scene = await createSpartanScene(document.createElement('canvas'), jasmine.createSpyObj<AppLog>('AppLog', ['warn']));
      await scene.show(bladeTriangle());
      const mesh = add.calls.mostRecent().args[0].children[0] as unknown as { material: { uniforms: { time: { value: number } } } };

      now = 3000;
      frames.calls.mostRecent().args[0](now);

      expect(mesh.material.uniforms.time.value).toBe(time);
      scene.dispose();
    }, 30000);
  }

  it('stands the model facing the visitor, and leaves it be: it does not turn by itself', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    let now = 1000;
    spyOn(performance, 'now').and.callFake(() => now);
    const frames = window.requestAnimationFrame as jasmine.Spy<typeof window.requestAnimationFrame>;
    // The controls aim the camera at what it turns about, each time they update
    const aim = spyOn(THREE.Object3D.prototype, 'lookAt').and.callThrough();
    const cameraOf = () => aim.calls.all().map(c => c.object).reverse().find(o => o instanceof THREE.PerspectiveCamera) as InstanceType<typeof THREE.PerspectiveCamera>;
    const scene = await createSpartanScene(document.createElement('canvas'), jasmine.createSpyObj<AppLog>('AppLog', ['warn']));
    await scene.show(triangle);
    const model = add.calls.mostRecent().args[0];
    const before = cameraOf().position.clone();

    for (now of [2000, 3000, 4000]) frames.calls.mostRecent().args[0](now);

    expect(model.rotation.y).toBeCloseTo(FACING_CAMERA, 5);
    expect(cameraOf().position.distanceTo(before)).toBeLessThan(1e-6);
    scene.dispose();
  }, 30000);

  it('centers the view on the model where it stands', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    // The controls aim the camera at what it turns about, each time they update
    const aim = spyOn(THREE.Object3D.prototype, 'lookAt').and.callThrough();
    const cameraOf = () => aim.calls.all().map(c => c.object).reverse().find(o => o instanceof THREE.PerspectiveCamera) as InstanceType<typeof THREE.PerspectiveCamera>;
    const scene = await createSpartanScene(document.createElement('canvas'), jasmine.createSpyObj<AppLog>('AppLog', ['warn']));

    await scene.show(triangle);

    // The triangle (a meter along x, the model's front, and up) turned to face the camera: its middle is half a meter
    // towards the camera and up, and the camera looks straight at it from in front
    const target = aim.calls.all().filter(c => c.object instanceof THREE.PerspectiveCamera).at(-1)!.args[0] as unknown as InstanceType<typeof THREE.Vector3>;
    expect(target.toArray().map(v => +v.toFixed(5))).toEqual([0, 0.5, 0.5]);
    expect(cameraOf().position.x).toBeCloseTo(0, 5);
    expect(cameraOf().position.y).toBeCloseTo(0.5, 5);
    scene.dispose();
  }, 30000);

  it('scales the model\'s textures to its size on screen', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const add = spyOn(THREE.Scene.prototype, 'add').and.callThrough();
    const canvas = document.createElement('canvas');
    // 100 pixels tall: a model under 256 device pixels at up to 2x, so 128
    Object.defineProperties(canvas, { clientWidth: { value: 70 }, clientHeight: { value: 100 } });
    const scene = await createSpartanScene(canvas, jasmine.createSpyObj<AppLog>('AppLog', ['warn']));

    await scene.show(texturedTriangle(256));

    const mesh = add.calls.mostRecent().args[0].children[0] as unknown as { material: { map: { image: { width: number } } } };
    expect(mesh.material.map.image.width).toBe(128);
    scene.dispose();
  }, 30000);

  it('refuses a model that is not one', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const canvas = document.createElement('canvas');
    const scene = await createSpartanScene(canvas, jasmine.createSpyObj<AppLog>('AppLog', ['warn']));

    await expectAsync(scene.show('data:model/gltf+json;base64,e30=')).toBeRejected();
    scene.dispose();
  }, 30000);
});

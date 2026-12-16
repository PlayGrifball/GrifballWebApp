import { TestBed } from '@angular/core/testing';
import { AppLog } from '@core/telemetry/appLog';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { fakeGraphics, FakeGraphics, skipHeavyGraphics, triangle, triangleWith, webgl, texturedTriangle } from '@shared/testing/spartanModels';
import type { Object3D, PerspectiveCamera, Scene } from 'three';
import { momentsAt, readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { createReplayScene, metersPerFoot, REPLAY_SCENE, toScene } from './replayScene';

describe('toScene', () => {
  const replay = readReplay(sampleReplayFile());

  it('turns feet into meters, the film\'s up into the scene\'s, and its +y into the screen', () => {
    const [x, y, z] = toScene(replay, 10, 20, replay.floor + 5);
    expect([x, y, z]).toEqual([10 * metersPerFoot, 5 * metersPerFoot, -20 * metersPerFoot]);
  });

  it('stands a position with no height, or one under the floor, on the floor', () => {
    expect(toScene(replay, 0, 0, null)[1]).toBe(0);
    expect(toScene(replay, 0, 0, replay.floor - 30)[1]).toBe(0);
  });
});

describe('createReplayScene', () => {
  const replay = readReplay(sampleReplayFile());
  const colors = DEFAULT_HUD_COLORS;
  const log = () => jasmine.createSpyObj<AppLog>('AppLog', ['warn']);
  const none = () => undefined;
  let fake: FakeGraphics;
  /** What the scene last drew: its objects and its camera. */
  let stage: { scene: Scene, camera: PerspectiveCamera };
  /** Says whether the canvas is on screen, as the browser's IntersectionObserver would. */
  let onScreen: (seen: boolean) => void;
  const realObserver = window.IntersectionObserver;
  /** The clock the scene reads, in milliseconds. */
  let now: number;

  /** The fake graphics, keeping what each frame draws. */
  const graphics: FakeGraphics['graphics'] = async (THREE, canvas) => {
    const made = await fake.graphics(THREE, canvas);
    return { ...made, renderer: { ...made.renderer, render: (scene, camera) => { stage = { scene: scene as Scene, camera: camera as PerspectiveCamera }; } } };
  };

  beforeEach(() => {
    fake = fakeGraphics();
    now = 1000;
    spyOn(performance, 'now').and.callFake(() => now);
    window.IntersectionObserver = class {
      constructor(callback: IntersectionObserverCallback) {
        onScreen = seen => callback([{ isIntersecting: seen } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
      }
      observe(): void { /* the test says when it is on screen */ }
      unobserve(): void { /* nothing to stop */ }
      disconnect(): void { /* nothing to stop */ }
      takeRecords(): IntersectionObserverEntry[] { return []; }
    } as unknown as typeof IntersectionObserver;
  });

  afterEach(() => { window.IntersectionObserver = realObserver; });

  /** A canvas with a size, as if laid out. */
  const sized = () => {
    const canvas = document.createElement('canvas');
    Object.defineProperties(canvas, { clientWidth: { value: 800 }, clientHeight: { value: 450 } });
    return canvas;
  };
  /** Draws a frame `ms` later, and gives what it drew. */
  const draw = (ms = 16) => {
    now += ms;
    fake.loop!(now);
    return stage;
  };
  const named = (name: string): Object3D => draw(0).scene.getObjectByName(name)!;
  const key = (canvas: HTMLCanvasElement, type: 'keydown' | 'keyup', code: string, init: KeyboardEventInit = {}) => {
    const event = new KeyboardEvent(type, { code, cancelable: true, ...init });
    canvas.dispatchEvent(event);
    return event;
  };

  it('draws at the canvas\'s size, with the whole court in view from the side', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    const { camera } = draw();
    expect(fake.size).toEqual([800, 450]);
    expect(camera.aspect).toBeCloseTo(800 / 450, 5);
    // Above the floor, back from the court's middle
    expect(camera.position.y).toBeGreaterThan(10);
    expect(camera.position.z).toBeGreaterThan(0);
    scene.dispose();
  });

  it('keeps its size when the canvas has none yet', async () => {
    const scene = await createReplayScene(document.createElement('canvas'), replay, null, colors, none, log(), graphics);

    expect(fake.size).toBeNull();
    scene.dispose();
  });

  it('puts everyone alive where they are, facing the way they aim, and hides the others', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    scene.show(momentsAt(replay, 1200), null);

    const ana = named('player-0');
    // Ana is at the court's middle at tick 1200, a quarter turn of her half turn made
    expect(ana.visible).toBeTrue();
    expect([ana.position.x, ana.position.y, ana.position.z].map(v => Math.abs(v))).toEqual([0, 0, 0]);
    expect(ana.rotation.y).toBeCloseTo(0.785, 3);
    // Her front (+x), turned, points toward the film's +y: into the screen
    expect(Math.sin(ana.rotation.y)).toBeGreaterThan(0);
    // Bo died at tick 1200 and lives again from 1500
    scene.show(momentsAt(replay, 1300), null);
    expect(named('player-1').visible).toBeFalse();
    scene.show(momentsAt(replay, 1600), null);
    const bo = named('player-1');
    expect(bo.visible).toBeTrue();
    expect(bo.position.x).toBeCloseTo(40 * metersPerFoot, 5);
    expect(bo.position.z).toBeCloseTo(-20 * metersPerFoot, 5);
    scene.dispose();
  });

  it('faces a player the film has no aim for the way they move, or the court\'s middle when they are just back', async () => {
    const file = sampleReplayFile();
    // Ana, with no aim: across the court (toward the film's +y) for ten seconds at 6 feet a second, then standing
    file.lives[0] = { player: 0, t: [600, 600, 600], x: [-2000, 0, 0], y: [0, 1200, 0] };
    // Bo's first life is in the low-x half; his second (from tick 1500) in the other
    file.lives[1].x = [-100, 0];
    const aimless = readReplay(file);
    const scene = await createReplayScene(sized(), aimless, null, colors, none, log(), graphics);

    scene.show(momentsAt(aimless, 900), null);
    expect(named('player-0').rotation.y).toBeCloseTo(Math.PI / 2, 5);
    // Standing from the start of his life, Bo faces the middle from the low-x half: toward +x
    expect(named('player-1').rotation.y).toBe(0);

    // Ana has stopped: she stays as she was, not turned to the middle
    scene.show(momentsAt(aimless, 1500), null);
    expect(named('player-0').rotation.y).toBeCloseTo(Math.PI / 2, 5);

    // Bo, down and then back in the high-x half, faces the middle from there
    scene.show(momentsAt(aimless, 1300), null);
    scene.show(momentsAt(aimless, 1600), null);
    expect(named('player-1').rotation.y).toBe(Math.PI);
    scene.dispose();
  });

  it('shows the ball in its carrier\'s hands, ringed, or lying where it was left, or not at all', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    scene.show(momentsAt(replay, 1000), null);
    const ball = named('ball');
    const ana = named('player-0');
    expect(ball.visible).toBeTrue();
    expect(ana.getObjectByName('carrier')!.visible).toBeTrue();
    expect(named('player-1').getObjectByName('carrier')!.visible).toBeFalse();
    // Held up, a little ahead of her
    expect(ball.position.y).toBeGreaterThan(1);
    expect(Math.hypot(ball.position.x - ana.position.x, ball.position.z - ana.position.z)).toBeGreaterThan(0.3);

    scene.show(momentsAt(replay, 1500), { x: 100, y: 0 });
    expect(ana.getObjectByName('carrier')!.visible).toBeFalse();
    expect(ball.position.x).toBeCloseTo(100 * metersPerFoot, 5);
    expect(ball.position.y).toBeLessThan(0.5);

    scene.show(momentsAt(replay, 1500), null);
    expect(ball.visible).toBeFalse();
    scene.dispose();
  });

  it('looks straight down on the court from the top, and back from the side again', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const side = draw().camera.position.clone();

    scene.look('top', null);
    const top = draw().camera.position.clone();
    expect(top.y).toBeGreaterThan(side.y);
    expect(Math.abs(top.x)).toBeLessThan(0.01);
    expect(Math.abs(top.z)).toBeLessThan(1);
    // Asked for again, the view is left as the visitor has it
    scene.look('top', null);
    expect(draw().camera.position.y).toBeCloseTo(top.y, 1);

    scene.look('orbit', null);
    expect(draw().camera.position.z).toBeCloseTo(side.z, 1);
    scene.dispose();
  });

  it('stays on the player it follows as they move, and on nobody when none is picked', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    scene.look('follow', 1);
    scene.show(momentsAt(replay, 1600), null);
    const near = draw().camera.position.clone();
    // Bo stands at 40 ft along the court: the camera is by him, not over the middle
    expect(near.x).toBeGreaterThan(8);
    expect(near.y).toBeLessThan(12);

    scene.look('follow', null);
    scene.show(momentsAt(replay, 1700), null);
    expect(draw().camera.position.x).toBeCloseTo(near.x, 0);
    scene.dispose();
  });

  it('comes nearer to follow a player shown as their Spartan than a figure, or nobody', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    await scene.spartan(1, triangle);
    /** How high the camera is once it follows this player (everyone stands on the floor at tick 1600). */
    const height = (player: number | null) => {
      scene.look('orbit', null);
      scene.look('follow', player);
      scene.show(momentsAt(replay, 1600), null);
      return draw().camera.position.y;
    };

    const [spartan, figure, nobody] = [height(1), height(0), height(null)];

    // Above the chest of whoever is followed; above the court's middle when nobody is
    expect(spartan).toBeLessThan(figure - 2);
    expect(spartan).toBeGreaterThan(3);
    expect(nobody).toBeCloseTo(figure - 2.1 * 0.6, 1);
    scene.dispose();
  });

  it('flies the camera with the keys while they are held, and not below the floor', async () => {
    const canvas = sized();
    const scene = await createReplayScene(canvas, replay, null, colors, none, log(), graphics);
    const start = draw().camera.position.clone();

    const pressed = key(canvas, 'keydown', 'KeyW');
    const flown = draw(100).camera.position.clone();
    // Forward is into the screen, toward the court
    expect(pressed.defaultPrevented).toBeTrue();
    expect(flown.z).toBeLessThan(start.z);
    expect(flown.y).toBeCloseTo(start.y, 3);

    key(canvas, 'keyup', 'KeyW');
    expect(draw(100).camera.position.z).toBeCloseTo(flown.z, 1);

    // Right, then up; a key with Ctrl is the browser's, and any other key is nothing here
    key(canvas, 'keydown', 'KeyD');
    key(canvas, 'keydown', 'KeyE');
    expect(key(canvas, 'keydown', 'KeyS', { ctrlKey: true }).defaultPrevented).toBeFalse();
    expect(key(canvas, 'keydown', 'KeyP').defaultPrevented).toBeFalse();
    const sideways = draw(100).camera.position.clone();
    expect(sideways.x).toBeGreaterThan(flown.x);
    expect(sideways.y).toBeGreaterThan(flown.y);

    // Leaving the view lets go of every key
    canvas.dispatchEvent(new Event('blur'));
    expect(draw(100).camera.position.x).toBeCloseTo(sideways.x, 1);

    // Down for a long while: it stops above the floor
    key(canvas, 'keydown', 'KeyQ');
    for (let i = 0; i < 200; i++) draw(100);
    expect(draw(100).camera.position.y).toBeGreaterThanOrEqual(0.5);

    // Opposite keys together go nowhere
    key(canvas, 'keyup', 'KeyQ');
    const still = draw(100).camera.position.clone();
    key(canvas, 'keydown', 'KeyA');
    key(canvas, 'keydown', 'KeyD');
    expect(draw(100).camera.position.x).toBeCloseTo(still.x, 1);
    scene.dispose();
  });

  it('stands a player\'s own Spartan in for their figure, feet on the floor', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.spartan(0, triangleWith('stance'))).toBeTrue();

    const ana = named('player-0');
    expect(ana.getObjectByName('figure')!.visible).toBeFalse();
    // The figure, its ring, the carrier's ring, the name and now the model
    expect(ana.children).toHaveSize(5);
    // The stance holds the triangle 5 m along from its own origin: it stays there (the origin is where the player is),
    // not pulled back to the middle of its box
    const model = ana.children[4];
    expect([model.position.x, Math.abs(model.position.y), model.position.z]).toEqual([0, 0, 0]);
    // Shown again (a new render), the newer one takes its place
    expect(await scene.spartan(0, triangle)).toBeTrue();
    expect(ana.children).toHaveSize(5);
    scene.dispose();
  });

  it('swings a Spartan\'s legs as they go and bows it through a swing, and leaves one without those bones as posed', async () => {
    // The triangle with the legs and spine of the game's rig under it
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.nodes = [{ mesh: 0, children: [1, 3, 5] }, { name: 'b_l_thigh', children: [2] }, { name: 'b_l_calf' },
      { name: 'b_r_thigh', children: [4] }, { name: 'b_r_calf' }, { name: 'b_spine1' }];
    const file = sampleReplayFile();
    // Ana runs 18 ft a second along +x, and swings at tick 1200
    file.lives[0] = { player: 0, t: [600, 1200], x: [0, 7200], y: [0, 0] };
    file.actions.melee = [[1200, 0]];
    const running = readReplay(file);
    const scene = await createReplayScene(sized(), running, null, colors, none, log(), graphics);
    expect(await scene.spartan(0, 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();
    expect(await scene.spartan(1, triangle)).toBeTrue();
    const bone = (name: string) => named('player-0').getObjectByName(name)!;
    const about = (name: string) => 2 * Math.atan2(bone(name).quaternion.z, bone(name).quaternion.w);

    // A quarter of a stride (9 ft) into the life: the left leg furthest forward, the right as far back
    scene.show(momentsAt(running, 600 + 60 * (2.25 / 18)), null);
    expect(about('b_l_thigh')).toBeCloseTo(0.75, 4);
    expect(about('b_r_thigh')).toBeCloseTo(-0.75, 4);
    // The knee turns with its thigh, and so only by its own bend against it
    expect(about('b_l_calf')).toBeCloseTo(-0.2, 4);
    expect(about('b_spine1')).toBeCloseTo(-0.16, 4);
    // Mid swing the body is bowed further and turned about its upright
    scene.show(momentsAt(running, 1200 + 60 * 0.225), null);
    expect(about('b_spine1')).toBeLessThan(-0.5);
    expect(Math.abs(bone('b_spine1').quaternion.y)).toBeGreaterThan(0.1);
    scene.dispose();
  });

it('poses a Spartan with the game\'s own clips once they are in, and shows the weapon they are for in its hands', async () => {
    const read = (url: string) => JSON.parse(atob(url.split(',')[1]));
    const address = (gltf: unknown) => 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
    // A Spartan: a hammer its own "Ruthless War Club" clip shows (moves, here), and one bone
    const model = read(triangleWith('Ruthless War Club'));
    model.nodes = [{ mesh: 0, name: 'hammer' }, { name: 'b_pelvis' }];
    model.scenes[0].nodes = [0, 1];
    // The game's clips, each putting that bone 5 m along: an idle (the file says nothing of it), a run and a swing
    const clips = read(triangleWith('combat:hammer:idle'));
    clips.nodes[0].name = 'b_pelvis';
    const [idle] = clips.animations;
    clips.animations = [idle, { ...idle, name: 'combat:hammer:locomote_run_front', extras: { speed: 6, layer: 'base' } },
      { ...idle, name: 'combat:hammer:melee_lunge', extras: { layer: 'replacement' } }];
    const ballClips = read(triangleWith('combat:ball:idle'));
    ballClips.nodes[0].name = 'b_pelvis';
    // Ana stands until tick 900 (swinging at 700), then runs 18 ft a second along +x, aiming that way; she has the ball 900 to 1100
    const file = sampleReplayFile();
    file.lives[0] = { player: 0, t: [600, 300, 300], x: [0, 0, 1800], y: [0, 0, 0], yaw: [0, 0, 0] };
    file.actions.melee = [[700, 0]];
    const acting = readReplay(file);
    const scene = await createReplayScene(sized(), acting, null, colors, none, log(), graphics);
    expect(await scene.spartan(0, address(model))).toBeTrue();
    const part = (name: string) => named('player-0').getObjectByName(name)!;

    // Until the clips are in, it stands as its model has it
    scene.show(momentsAt(acting, 650), null);
    expect([part('b_pelvis').position.x, part('hammer').position.x]).toEqual([0, 0]);

    expect(await scene.animations('hammer', address(clips))).toBeTrue();
    scene.show(momentsAt(acting, 650), null);
    expect(part('b_pelvis').position.x).toBeCloseTo(5, 5);
    expect(part('hammer').position.x).toBeCloseTo(5, 5);
    // Through a swing, running (with the ball: no clips of its own yet, so the hammer's), and back again: one pose each time
    for (const tick of [720, 1000, 1150, 650]) {
      scene.show(momentsAt(acting, tick), null);
      expect(part('b_pelvis').position.x).withContext(`tick ${tick}`).toBeCloseTo(5, 5);
    }
    // With the ball's own clips in, a carrier's hands hold no weapon: the hammer goes back to where the model has it
    expect(await scene.animations('ball', address(ballClips))).toBeTrue();
    scene.show(momentsAt(acting, 1000), null);
    expect(part('hammer').position.x).toBe(0);
    scene.dispose();
  });

  it('keeps the swung legs when the game\'s clips cannot be read, or the file has none', async () => {
    const warned = log();
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, graphics);

    expect(await scene.animations('hammer', 'data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
    expect(await scene.animations('sword', triangle)).toBeFalse();

    expect(warned.warn).toHaveBeenCalledTimes(1);
    const late = scene.animations('ball', triangleWith('combat:ball:idle'));
    scene.dispose();
    expect(await late).toBeFalse();
  });

  it('keeps the figure for a Spartan that cannot be loaded, and for a player it does not know', async () => {
    const warned = log();
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, graphics);

    expect(await scene.spartan(0, 'data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
    expect(await scene.spartan(99, triangle)).toBeFalse();

    expect(warned.warn).toHaveBeenCalledTimes(1);
    expect(named('player-0').getObjectByName('figure')!.visible).toBeTrue();
    scene.dispose();
  });

  it('stands the map\'s real court in for the plain floor, set down so its floor is the scene\'s', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(named('plain-court').visible).toBeTrue();

    expect(await scene.court(triangle)).toBeTrue();

    const court = named('real-court');
    expect(named('plain-court').visible).toBeFalse();
    // The model is at the film's heights, in meters: lowered by the floor's
    expect(court.position.y).toBeCloseTo(-replay.floor * metersPerFoot, 6);
    expect([court.position.x, court.position.z]).toEqual([0, 0]);
    // Loaded again, the newer one takes its place
    expect(await scene.court(triangle)).toBeTrue();
    expect(draw(0).scene.children.filter(child => child.name === 'real-court')).toHaveSize(1);
    scene.dispose();
  });

  it('lifts the goals onto the real court\'s floor and the rings clear of it, where that floor is not the plain one\'s height', async () => {
    const marks = { goals: [{ team: 0, x: -140, y: 0, z: 499.8, radius: 5 }], ball: null, spawns: [] };
    // The triangle laid flat as a floor 20 cm above the plain one, wide enough to be under the spot looked at
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.nodes[0] = { ...gltf.nodes[0], name: 'floor', translation: [-100, replay.floor * metersPerFoot + 0.2, 100], rotation: [-Math.SQRT1_2, 0, 0, Math.SQRT1_2], scale: [400, 400, 1] };
    const scene = await createReplayScene(sized(), replay, marks, colors, none, log(), graphics);
    const ring = named('player-0').children[1];
    expect([named('goal-0').position.y, ring.position.y]).toEqual([0.05, 0.03]);

    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    expect(named('goal-0').position.y).toBeCloseTo(0.25, 5);
    expect(ring.position.y).toBeCloseTo(0.08, 5);
    // A court with no floor there to find leaves the goals at the plain floor's height
    expect(await scene.court(triangle)).toBeTrue();
    expect(named('goal-0').position.y).toBeCloseTo(0.05, 5);
    scene.dispose();
  });

  for (const { screen, width, kept } of [
    { screen: 'a desktop', width: 1200, kept: 512 },
    { screen: 'a phone', width: 390, kept: 256 },
  ]) {
    it(`scales the real court\'s pictures down to ${kept} on ${screen}: a whole map has hundreds of them`, async () => {
      spyOnProperty(window, 'innerWidth').and.returnValue(width);
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

      expect(await scene.court(texturedTriangle(1024))).toBeTrue();

      const mesh = named('real-court').children[0] as unknown as { material: { map: { image: { width: number } } } };
      expect(mesh.material.map.image.width).toBe(kept);
      scene.dispose();
    });
  }

  it('draws what a whole map places again and again far from the court in one go, and leaves the rest piece by piece', async () => {
    // One rock placed three times far off and once near; another placed once far off
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    const height = replay.floor * metersPerFoot;
    // The second rock has a look of its own
    gltf.materials = [{ name: 'other' }];
    gltf.meshes = [gltf.meshes[0], { primitives: [{ ...gltf.meshes[0].primitives[0], material: 0 }] }];
    gltf.nodes = [
      { mesh: 0, name: 'near', translation: [3, height, 3] },
      { mesh: 0, name: 'rock', translation: [400, height, 0] }, { mesh: 0, name: 'rock-b', translation: [-400, height, 0] }, { mesh: 0, name: 'rock-c', translation: [0, height, 400] },
      { mesh: 1, name: 'alone', translation: [0, height, -400] },
    ];
    gltf.scenes[0].nodes = [0, 1, 2, 3, 4];
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    const court = named('real-court');
    const together = court.getObjectByName('far-rock') as unknown as { isInstancedMesh: boolean, count: number };
    expect([together.isInstancedMesh, together.count]).toEqual([true, 3]);
    expect(['rock', 'rock-b', 'rock-c'].map(name => court.getObjectByName(name))).toEqual([undefined, undefined, undefined]);
    // The one near the court and the one of its kind stay as they came
    expect(court.getObjectByName('near')).toBeDefined();
    expect(court.getObjectByName('alone')).toBeDefined();
    scene.dispose();
  });

  it('hides a wall of the real court that stands between the camera and the court, and shows it again from above', async () => {
    // The triangle as a wall 3 m high on the near side of the middle, at the floor's height in the film
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.nodes[0] = { ...gltf.nodes[0], name: 'wall', translation: [-0.5, replay.floor * metersPerFoot, 2], scale: [1, 3, 1] };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    // From the side the camera looks through it at the middle
    expect(draw().scene.getObjectByName('wall')!.visible).toBeFalse();
    scene.look('top', null);
    expect(draw().scene.getObjectByName('wall')!.visible).toBeTrue();
    scene.dispose();
  });

  it('keeps the plain floor when the real court cannot be loaded, or comes after the scene has gone', async () => {
    const warned = log();
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, graphics);

    expect(await scene.court('data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();

    expect(warned.warn).toHaveBeenCalledTimes(1);
    expect(named('plain-court').visible).toBeTrue();
    const late = scene.court(triangle);
    scene.dispose();
    expect(await late).toBeFalse();
  });

  it('draws nothing while it is off screen, and lets go of everything when it goes', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(fake.loop).not.toBeNull();

    onScreen(false);
    expect(fake.loop).toBeNull();
    onScreen(true);
    expect(fake.loop).not.toBeNull();

    const loading = scene.spartan(0, triangle);
    scene.dispose();
    expect(fake.loop).toBeNull();
    expect(fake.disposed).toBe(1);
    // A Spartan still loading as the scene went is let go of, not shown
    expect(await loading).toBeFalse();
    // Coming on screen after it has gone starts nothing
    onScreen(true);
    expect(fake.loop).toBeNull();
  });

  it('stops and says so when the browser takes its WebGL away', async () => {
    const lost = jasmine.createSpy('lost');
    const canvas = sized();
    const scene = await createReplayScene(canvas, replay, null, colors, lost, log(), graphics);

    const event = new Event('webglcontextlost', { cancelable: true });
    canvas.dispatchEvent(event);

    expect(lost).toHaveBeenCalledTimes(1);
    expect(event.defaultPrevented).toBeTrue();
    expect(fake.loop).toBeNull();
    scene.dispose();
  });

  it('lays each team\'s goal and the ball\'s stand on the floor when the court is known', async () => {
    const court = { goals: [{ team: 0, x: -140, y: 0, z: 499.8, radius: 5 }, { team: 1, x: 140, y: 0, z: 499.8, radius: 5 }], ball: { x: 0, y: 0, z: 499.8 }, spawns: [] };
    const scene = await createReplayScene(sized(), replay, court, colors, none, log(), graphics);

    expect(named('goal-0').position.x).toBeCloseTo(-140 * metersPerFoot, 5);
    expect(named('goal-1').position.x).toBeCloseTo(140 * metersPerFoot, 5);
    expect(named('ball-stand').position.x).toBeCloseTo(0, 5);
    scene.dispose();
    // A court without a ball start has only its goals
    const goalsOnly = await createReplayScene(sized(), replay, { ...court, ball: null }, colors, none, log(), graphics);
    expect(draw().scene.getObjectByName('ball-stand')).toBeUndefined();
    goalsOnly.dispose();
  });

  it('draws a court with no ends to tint when the film does not tell whose is which', async () => {
    const scene = await createReplayScene(sized(), { ...replay, lowEnd: null }, null, colors, none, log(), graphics);
    const plain = named('plain-court').children.length;
    scene.dispose();
    const tinted = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(named('plain-court').children).toHaveSize(plain + 2);
    tinted.dispose();
  });
});

describe('REPLAY_SCENE', () => {
  it('makes the scene with WebGL', async () => {
    if (!webgl) {
      pending('This browser has no WebGL 2');
      return;
    }
    await skipHeavyGraphics();
    const canvas = document.createElement('canvas');

    const scene = await TestBed.inject(REPLAY_SCENE)(canvas, readReplay(sampleReplayFile()), null, DEFAULT_HUD_COLORS, () => undefined);

    scene.show([], null);
    scene.dispose();
    expect(canvas.getContext('webgl2')!.isContextLost()).toBeTrue();
  });
});

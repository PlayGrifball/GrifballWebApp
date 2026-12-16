import { TestBed } from '@angular/core/testing';
import { AppLog } from '@core/telemetry/appLog';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { fakeGraphics, FakeGraphics, skipHeavyGraphics, triangle, triangleWith, webgl } from '@shared/testing/spartanModels';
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

  it('leaves a position under the floor there when it may be sunk', () => {
    expect(toScene(replay, 0, 0, replay.floor - 30, true)[1]).toBeCloseTo(-30 * metersPerFoot, 6);
    expect(toScene(replay, 0, 0, null, true)[1]).toBe(0);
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

describe('with the game\'s own clips', () => {
    const read = (url: string) => JSON.parse(atob(url.split(',')[1]));
    const address = (gltf: unknown) => 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
    type Weapon = 'hammer' | 'sword';
    /**
     * A Spartan: a hammer and a sword (known by the material of the blade in it), each scaled to nothing until a pose
     * shows it, a pelvis, and (unless left out) the bone things are held by, 1 m up and 2 m to its side. `poses` are
     * its own clips, by name, with the weapons each shows.
     */
    const spartan = (poses: Record<string, Weapon[]>, grip = true) => {
      const model = read(triangleWith('pose'));
      const roots = [{ mesh: 0, name: 'hammer', scale: [0, 0, 0] }, { name: 'sword', scale: [0, 0, 0], children: [grip ? 4 : 3] }, { name: 'b_pelvis' },
        ...(grip ? [{ name: 'b_r_grip', translation: [0, 1, 2] }] : [])];
      model.nodes = [...roots, { mesh: 1, name: 'blade' }];
      model.scenes[0].nodes = roots.map((_, index) => index);
      model.materials = [{ extensions: { PLAYGRIFBALL_energy_sword: { textures: {} } } }];
      model.meshes.push({ primitives: [{ attributes: { POSITION: 0 }, material: 0 }] });
      // Scales to give a part: nothing (the triangle's first corner) and something (its second)
      model.accessors.push({ bufferView: 0, byteOffset: 0, componentType: 5126, count: 1, type: 'VEC3' }, { bufferView: 0, byteOffset: 12, componentType: 5126, count: 1, type: 'VEC3' });
      const scaled = (shows: Weapon[], weapon: Weapon) => shows.includes(weapon) ? 1 : 0;
      model.animations = Object.entries(poses).map(([name, shows]) => ({
        name,
        samplers: [{ input: 1, output: 3 }, { input: 1, output: 4 }],
        // Each weapon is put in the hand (here, left where it is) and shown or not
        channels: [{ sampler: 0, target: { node: 0, path: 'translation' } },
          { sampler: scaled(shows, 'hammer'), target: { node: 0, path: 'scale' } }, { sampler: scaled(shows, 'sword'), target: { node: 1, path: 'scale' } }],
      }));
      if (model.animations.length === 0) delete model.animations;
      return address(model);
    };
    /** A weapon class's clips, each putting the pelvis 5 m along: an idle (the file says nothing of it), a run and a swing. */
    const clipsOf = (weapon: string) => {
      const clips = read(triangleWith(`combat:${weapon}:idle`));
      clips.nodes[0].name = 'b_pelvis';
      const [idle] = clips.animations;
      clips.animations = [idle, { ...idle, name: `combat:${weapon}:locomote_run_front`, extras: { speed: 6, layer: 'base' } },
        { ...idle, name: `combat:${weapon}:melee_lunge`, extras: { layer: 'replacement' } }];
      return address(clips);
    };
    /** Ana stands until tick 900 (swinging at 700), then runs 18 ft a second along +x, aiming that way; she has the ball 900 to 1100. */
    const acting = () => {
      const file = sampleReplayFile();
      file.lives[0] = { player: 0, t: [600, 300, 300], x: [0, 0, 1800], y: [0, 0, 0], yaw: [0, 0, 0] };
      file.actions.melee = [[700, 0]];
      return file;
    };
    const part = (name: string, player = 0) => named(`player-${player}`).getObjectByName(name)!;
    /** Which of its weapons a player's Spartan shows. */
    const inHands = (player = 0) => (['hammer', 'sword'] as const).filter(weapon => part(weapon, player).scale.x > 0);

    it('poses a Spartan with them once they are in, with its own weapon in its hands', async () => {
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(0, spartan({ stance: ['sword'], 'Any Pose': ['hammer'] }))).toBeTrue();

      // Until the clips are in, it stands as its model's stance has it
      scene.show(momentsAt(replay, 650), null);
      expect(part('b_pelvis').position.x).toBe(0);
      expect(inHands()).toEqual(['sword']);

      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      scene.show(momentsAt(replay, 650), null);
      expect(part('b_pelvis').position.x).toBeCloseTo(5, 5);
      expect(inHands()).toEqual(['hammer']);
      // Through a swing, running (with the ball: no clips of its own yet, so the hammer's), and back again: one pose each time
      for (const tick of [720, 1000, 1150, 650]) {
        scene.show(momentsAt(replay, tick), null);
        expect(part('b_pelvis').position.x).withContext(`tick ${tick}`).toBeCloseTo(5, 5);
      }
      // A carrier's hands hold no weapon, whichever class's clips move them
      scene.show(momentsAt(replay, 1000), null);
      expect(inHands()).toEqual([]);
      scene.dispose();
    });

    it('finds the pose that shows a weapon by what the pose shows, whatever it is called, or keeps the stance\'s', async () => {
      const file = acting();
      // Ana holds a sword from tick 800; Bo a hammer throughout
      file.weapons = [{ tick: 800, player: 0, weapon: 'Energy Sword' }];
      const replay = readReplay(file);
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(0, spartan({ neutral: [], 'Some Emote': [], 'Pose One': ['hammer'], 'Pose Two': ['sword', 'hammer'] }))).toBeTrue();
      // Bo's model has only a stance, which shows its sword: better that in his hands than nothing
      expect(await scene.spartan(1, spartan({ stance: ['sword'] }))).toBeTrue();

      scene.show(momentsAt(replay, 650), null);
      expect(inHands()).toEqual(['hammer']);
      expect(inHands(1)).toEqual(['sword']);
      // A pose that shows the blade is the sword's, whatever else it shows
      scene.show(momentsAt(replay, 850), null);
      expect(inHands()).toEqual(['hammer', 'sword']);
      scene.dispose();
    });

    it('leaves the hands of a model with no clip of its own empty', async () => {
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(0, spartan({}))).toBeTrue();

      scene.show(momentsAt(replay, 650), null);

      expect(part('b_pelvis').position.x).toBeCloseTo(5, 5);
      expect(inHands()).toEqual([]);
      scene.dispose();
    });

    it('makes one clip a weapon for a model, however often its player picks the ball up', async () => {
      const THREE = await import('three');
      const asked = spyOn(THREE.AnimationMixer.prototype, 'clipAction').and.callThrough();
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(0, spartan({ stance: ['sword'], 'Any Pose': ['hammer'] }))).toBeTrue();

      // With the ball, without it, twenty times over
      for (let i = 0; i < 20; i++) {
        scene.show(momentsAt(replay, 1000), null);
        scene.show(momentsAt(replay, 1150), null);
      }

      const held = new Set(asked.calls.allArgs().map(([clip]) => clip).filter(clip => typeof clip !== 'string' && clip.name.startsWith('held')));
      expect(held.size).toBe(1);
      scene.dispose();
    });

    it('poses a player with another weapon\'s clips until their own come, and keeps their own weapon in their hands', async () => {
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      // Only the ball's clips have come (the hammer's file failed, say): nothing is shown yet, so nothing to show again
      expect(await scene.animations('ball', clipsOf('ball'))).toBeTrue();
      expect(await scene.spartan(0, spartan({ stance: ['sword'], 'Any Pose': ['hammer'] }))).toBeTrue();

      // Ana with her hammer, then with the ball, then with her hammer again: posed by the ball's clips all along
      for (const tick of [650, 1000, 1150]) {
        scene.show(momentsAt(replay, tick), null);
        expect(part('b_pelvis').position.x).withContext(`tick ${tick}`).toBeCloseTo(5, 5);
      }
      expect(inHands()).toEqual(['hammer']);
      scene.dispose();
    });

    it('poses the players again as clips, a model or the court arrive, with the replay stopped', async () => {
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(0, spartan({ stance: ['sword'], 'Any Pose': ['hammer'] }))).toBeTrue();
      scene.show(momentsAt(replay, 650), null);
      expect(part('b_pelvis').position.x).toBe(0);

      // The clips come: posed at once, with no new moment to show
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(part('b_pelvis').position.x).toBeCloseTo(5, 5);
      expect(inHands()).toEqual(['hammer']);

      // A newer model of hers comes: it too is posed at once, not left in its stance
      expect(await scene.spartan(0, spartan({ stance: ['sword'], 'Any Pose': ['hammer'] }))).toBeTrue();
      expect(part('b_pelvis').position.x).toBeCloseTo(5, 5);
      expect(inHands()).toEqual(['hammer']);
      scene.dispose();
    });

    it('puts the ball in the hand of a carrier the clips pose, and ahead of one whose model has no such bone', async () => {
      const THREE = await import('three');
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(0, spartan({ stance: ['sword'] }))).toBeTrue();

      scene.show(momentsAt(replay, 1000), null);

      const hand = part('b_r_grip').getWorldPosition(new THREE.Vector3());
      const ana = named('player-0').position;
      expect(named('ball').position.distanceTo(hand)).toBeCloseTo(0, 5);
      // The bone is 1 m up and 2 m to the side of where she is
      expect([hand.x - ana.x, hand.y - ana.y, hand.z - ana.z].map(v => Math.round(v * 1000) / 1000)).toEqual([0, 1, 2]);

      expect(await scene.spartan(0, spartan({ stance: ['sword'] }, false))).toBeTrue();
      expect(named('ball').position.y).toBeCloseTo(1.25, 5);
      expect(named('ball').position.x - ana.x).toBeCloseTo(0.45, 5);
      scene.dispose();
    });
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

  it('stands a player in a pit on the plain floor, and down in the pit once the real court is in', async () => {
    const file = sampleReplayFile();
    // Ana on the floor at 500 ft, Bo 20 ft under it
    file.lives[0].z = [10000, 0];
    file.lives[1] = { ...file.lives[1], t: [600, 500], z: [9600, 0] };
    const pitted = readReplay(file);
    const scene = await createReplayScene(sized(), pitted, null, colors, none, log(), graphics);

    scene.show(momentsAt(pitted, 1000), null);
    expect([named('player-0').position.y, named('player-1').position.y]).toEqual([0, 0]);

    // The court comes with the replay stopped: everyone is put where they are at once
    expect(await scene.court(triangle)).toBeTrue();
    expect(named('player-0').position.y).toBe(0);
    expect(named('player-1').position.y).toBeCloseTo(-20 * metersPerFoot, 6);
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

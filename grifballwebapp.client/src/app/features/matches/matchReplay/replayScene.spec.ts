import { TestBed } from '@angular/core/testing';
import { AppLog } from '@core/telemetry/appLog';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { testDisplay } from './gameDisplay.testing';
import { model as explosionModel } from './gameGoalExplosion.testing';
import { AMBIENT_PATCH, GAME_SKY_REACH } from './gameAmbient';
import { AO_PATCH } from './gameAo';
import { WATER_FIELDS, WATER_PATCH, WATER_PICTURES } from './gameWater';
import { FAR_DEPTH } from './gameFar';
import { FOG_PATCH } from './gameFog';
import { DIFFUSE_GLSL, DIFFUSE_CHUNK, DIFFUSE_PATCH } from './gameDiffuse';
import { castMoving, HIDDEN_LAYER, SHADOW_BIAS_TEXELS, texelOf } from './gameShadowKeep';
import { joinShapes } from './gameWhole';
import { GAME_DISTANCE } from './gameLights';
import { ownLights } from './gameOwnLight';
import { GRAZING_GLSL, GRAZING_PATCH } from './gameReflections';
import { VOLUME_AFTER_FRAMES, VOLUME_CHUNK } from './gameReflectionVolume';
import { coatedTriangle, fakeAnisotropy, fakeGpu, fakeGraphics, FakeGraphics, skipHeavyGraphics, solidTriangle, triangle, triangleWith, webgl, texturedTriangle } from '@shared/testing/spartanModels';
import type { Camera, DirectionalLight, Material, Mesh, MeshStandardMaterial, Object3D, OrthographicCamera, PerspectiveCamera, Scene, Texture, Vector2, Vector3 } from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { ReplayFlight } from './replayFlight';
import { momentsAt, readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { aimOf, chaseShot, eyeFieldOfView, eyeHeight, eyeShot } from './replayCamera';
import { skeletonModel } from './replaySkeleton.testing';
import { testArms, testFirstPersonClips } from './replayArms.testing';
import { CASCADES_PATCH, createReplayScene, GAME_LIGHT_SCALE, GAME_SKY_REFLECTION, metersPerFoot, REPLAY_SCENE, SHADOW_CASCADES, SHADOW_MAP_SIZE, teamGlow, toScene } from './replayScene';
import { HEMISPHERE_INTENSITY } from './replaySky';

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
  const log = () => jasmine.createSpyObj<AppLog>('AppLog', ['warn', 'info']);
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
  /** The real court's own look: its first lit material. */
  const courtLook = () => {
    const looks: MeshStandardMaterial[] = [];
    named('real-court').traverse(part => { for (const look of [(part as Mesh).material ?? []].flat()) if ((look as MeshStandardMaterial).isMeshStandardMaterial) looks.push(look as MeshStandardMaterial); });
    return looks[0];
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

  it('has a loose ball where the film has it in the air, and tells of each picture it has drawn', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics), drawn = jasmine.createSpy('drawn');
    scene.show([], { x: 100, y: 20, z: replay.floor + 10, turn: [0, 0, 0, 1] }, 1500);
    const ball = named('ball');
    expect(ball.visible).toBeTrue();
    expect(ball.position.toArray().map(v => +v.toFixed(4))).toEqual([100, 10, -20].map(v => +(v * metersPerFoot).toFixed(4)));
    // The plain court has its floor
    scene.show([], { x: 100, y: 20, z: replay.floor - 10, turn: null }, 1510);
    expect(ball.position.y).toBeGreaterThan(0);

    scene.onDrawn(drawn);
    draw();
    draw();
    scene.onDrawn(null);
    draw();
    expect(drawn).toHaveBeenCalledTimes(2);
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

  it('rides behind the player it watches in third person, easing after them as they turn', async () => {
    const canvas = sized();
    const scene = await createReplayScene(canvas, replay, null, colors, none, log(), graphics);
    const behind = () => {
      const ana = named('player-0');
      return chaseShot([ana.position.x, ana.position.y, ana.position.z], ana.rotation.y, null).position;
    };

    scene.look('third', 0);
    scene.show(momentsAt(replay, 1000), null);
    const first = draw().camera.position.clone();
    // Straight to its place behind her
    expect(first.toArray().map(v => +v.toFixed(3))).toEqual(behind().map(v => +v.toFixed(3)));

    // She turns: a frame on the camera is on its way round, and soon there
    scene.show(momentsAt(replay, 1200), null);
    const [x, , z] = behind();
    const way = Math.hypot(x - first.x, z - first.z);
    expect(way).toBeGreaterThan(0.5);
    const soon = draw(16).camera.position;
    expect(Math.hypot(x - soon.x, z - soon.z)).toBeLessThan(way);
    expect(Math.hypot(x - soon.x, z - soon.z)).toBeGreaterThan(0.1);
    for (let i = 0; i < 40; i++) draw(50);
    expect(Math.hypot(x - draw().camera.position.x, z - draw().camera.position.z)).toBeLessThan(0.01);

    // The camera is hers, not the keys' or the wheel's
    canvas.dispatchEvent(new WheelEvent('wheel', { deltaY: -500 }));
    const flight = new ReplayFlight();
    scene.flight(flight);
    flight.press('KeyW', false);
    expect(Math.hypot(x - draw(100).camera.position.x, z - draw(100).camera.position.z)).toBeLessThan(0.01);

    // Bo is down at tick 1300: the camera asked onto him stays where it was
    scene.look('third', 1);
    scene.show(momentsAt(replay, 1300), null);
    expect(draw(100).camera.position.x).toBeCloseTo(x, 1);
    scene.dispose();
  });

  it('looks through the eyes of the player it watches in first person, who is not seen', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    scene.show(momentsAt(replay, 1200), null);

    scene.look('first', 0);
    const ana = named('player-0');
    // Hidden at once, before the next moment is shown (a paused replay)
    expect(ana.visible).toBeFalse();
    const { camera } = draw();
    expect(camera.position.x).toBeCloseTo(ana.position.x, 6);
    expect(camera.position.y).toBeCloseTo(ana.position.y + eyeHeight, 6);
    expect(camera.position.z).toBeCloseTo(ana.position.z, 6);
    // As wide across as the game's view: 78 degrees
    expect(camera.fov).toBeCloseTo(eyeFieldOfView(800 / 450), 6);
    // Nobody's arms have come: nothing drawn over the court
    expect(fake.depthCleared).toBe(0);
    // Looking the way she faces: her front, turned, is toward -z
    const ahead = camera.getWorldDirection(camera.position.clone());
    expect(ahead.x).toBeCloseTo(Math.cos(ana.rotation.y), 3);
    expect(ahead.z).toBeCloseTo(-Math.sin(ana.rotation.y), 3);
    scene.show(momentsAt(replay, 1200), null);
    expect(ana.visible).toBeFalse();

    // Back outside, she is seen again and the view is as wide as it was
    scene.look('orbit', 0);
    expect(ana.visible).toBeTrue();
    expect(draw().camera.fov).toBe(45);
    scene.dispose();
  });

  it('hangs a camera from the watched Spartan\'s head, in the visor or behind the helmet, their name out of its way', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const tag = () => named('player-0').getObjectByName('name-tag')!.visible;
    scene.show(momentsAt(replay, 1200), null);
    // A figure without a Spartan is looked through at its eyes, and seen from behind
    scene.look('visor', 0);
    expect(draw().camera.position.y).toBeCloseTo(eyeHeight, 6);
    scene.look('helmet', 0);
    expect(draw().camera.position.toArray().map(v => +v.toFixed(3))).toEqual(chaseShot([0, 0, 0], named('player-0').rotation.y, null).position.map(v => +v.toFixed(3)));

    expect(await scene.spartan(0, skeletonModel(triangle))).toBeTrue();
    scene.show(momentsAt(replay, 1200), null);
    const ana = named('player-0'), head = ana.getObjectByName('b_head')!;
    const ahead = () => {
      const { camera } = draw();
      const way = camera.position.clone().sub(head.getWorldPosition(camera.position.clone()));
      return way.x * Math.cos(ana.rotation.y) - way.z * Math.sin(ana.rotation.y);
    };
    expect(ahead()).toBeLessThan(-0.4);
    expect([ana.visible, tag()]).toEqual([true, false]);
    scene.look('visor', 0);
    expect(ahead()).toBeGreaterThan(0.1);
    expect(draw().camera.fov).toBeCloseTo(eyeFieldOfView(800 / 450), 6);
    scene.show(momentsAt(replay, 1200), null);
    expect(tag()).toBeFalse();
    scene.look('orbit', 0);
    expect(tag()).toBeTrue();
    scene.dispose();
  });

  it('gives a Spartan\'s handles where the picture has them, and holds the pose they are dragged to at its moment', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const hand = () => scene.handles(0).find(({ handle }) => handle === 'leftHand')!;
    scene.look('follow', 0);
    scene.show(momentsAt(replay, 1000), null, 1000);
    draw();
    // A figure has none
    expect(scene.handles(0)).toEqual([]);
    scene.bend(0, 'leftHand', 10, 10, false);
    expect(await scene.spartan(0, skeletonModel(triangle))).toBeTrue();
    scene.show(momentsAt(replay, 1000), null, 1000);
    draw();
    const before = hand();
    expect(scene.handles(0)).toHaveSize(11);
    expect(scene.posed(0)).toBeFalse();

    scene.bend(0, 'leftHand', 8, -12, false);
    expect(hand().x - before.x).toBeCloseTo(8 / 800, 4);
    expect(hand().y - before.y).toBeCloseTo(-12 / 450, 4);
    expect(scene.posed(0)).toBeTrue();
    // The film moved on: its own pose; back there, the one made
    const posed = hand();
    scene.show(momentsAt(replay, 1100), null, 1100);
    expect(scene.posed(0)).toBeFalse();
    scene.show(momentsAt(replay, 1000), null, 1000);
    draw();
    expect(hand().y).toBeCloseTo(posed.y, 4);
    scene.unpose(0);
    expect(hand().y).toBeCloseTo(before.y, 4);
    scene.bend(0, 'leftHand', 8, -12, false);
    scene.unpose();
    expect(scene.posed(0)).toBeFalse();
    expect(hand().y).toBeCloseTo(before.y, 4);
    // Bo is down
    scene.show(momentsAt(replay, 1300), null, 1300);
    expect(scene.handles(1)).toEqual([]);
    scene.dispose();
  });

  it('draws the watched player\'s own arms at their eyes in first person, posed as the film has them', async () => {
    const file = sampleReplayFile();
    // Ana stands with a hammer from tick 600, swings at 900 and carries the ball from 1000 to 1100
    file.lives[0] = { player: 0, t: [600, 1200], x: [0, 0], y: [0, 0], yaw: [0, 0] };
    file.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }];
    file.actions.melee = [[900, 0]];
    file.ball.carries = [[0, 1000, 1100]];
    const standing = readReplay(file);
    const scene = await createReplayScene(sized(), standing, null, colors, none, log(), graphics);
    expect(await scene.arms(0, testArms())).toBeTrue();
    expect(await scene.firstPersonAnimations('hammer', testFirstPersonClips())).toBeTrue();
    expect(await scene.arms(0, 'data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
    expect(await scene.firstPersonAnimations('sword', 'data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();

    scene.look('first', 0);
    scene.show(momentsAt(standing, 800), null);
    let { camera } = draw();
    // At her eyes, looking ahead, her arms drawn over the court
    const eye = eyeShot([0, 0, 0], 0, null).position;
    expect(camera.position.toArray().map(v => Math.round(v * 1e5) / 1e5)).toEqual(eye.map(v => Math.round(v * 1e5) / 1e5));
    camera.getWorldDirection(camera.position.clone()).toArray().forEach((v, i) => expect(v).toBeCloseTo(aimOf(0, 0)[i], 5));
    expect(fake.depthCleared).toBe(1);
    expect(stage.scene.name).toBe('first-person');
    expect(stage.scene.getObjectByName('weaponGravity_Hammer')!.visible).toBeTrue();

    // Mid swing the strike lifts the eye (the clip's camera motion), and the camera with it
    scene.show(momentsAt(standing, 945), null);
    ({ camera } = draw());
    expect(camera.position.y).toBeGreaterThan(eye[1] + 0.1);

    // With the ball: no weapon in the hands (the ball's clips not come yet, the hammer's hold stands in)
    scene.show(momentsAt(standing, 1050), null);
    draw();
    expect(stage.scene.getObjectByName('weaponGravity_Hammer')!.visible).toBeFalse();

    // Lit as the court is: on the real court, by its sun too
    const armsSunOf = () => stage.scene.children.find(child => (child as { isDirectionalLight?: boolean }).isDirectionalLight) as unknown as { intensity: number };
    expect(armsSunOf().intensity).toBe(0);
    expect(await scene.court(triangle)).toBeTrue();
    draw();
    expect(armsSunOf().intensity).toBeCloseTo(0.9, 6);

    // Another camera draws no arms
    scene.look('third', 0);
    draw();
    expect(fake.depthCleared).toBe(4);
    scene.dispose();
  });

  it('looks through the eyes of a player whose arms have not come, or whose hands are empty, as before', async () => {
    const file = sampleReplayFile();
    // A match of other weapons than Grifball's: there, what the film calls empty hands are
    file.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }, { tick: 1150, player: 0 }, ...[600, 700].map(tick => ({ tick, player: 1, weapon: 'BR75' }))];
    const empty = readReplay(file);
    const scene = await createReplayScene(sized(), empty, null, colors, none, log(), graphics);
    scene.look('first', 1);
    scene.show(momentsAt(empty, 700), null);
    draw();
    expect(fake.depthCleared).toBe(0);

    expect(await scene.arms(0, testArms())).toBeTrue();
    scene.look('first', 0);
    scene.show(momentsAt(empty, 1160), null);
    const { camera } = draw();
    expect(fake.depthCleared).toBe(0);
    expect(camera.position.y).toBeCloseTo(eyeHeight, 6);
    // Holding the hammer again: the arms, at rest without any clips
    scene.show(momentsAt(empty, 1100), null);
    draw();
    expect(fake.depthCleared).toBe(1);
    scene.dispose();
  });

  it('flies freely as its flight says, from where the camera was and looking as it looked', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const flight = new ReplayFlight(false);
    const from = draw().camera.position.clone();
    const looking = () => draw(0).camera.getWorldDirection(from.clone());
    const before = looking();

    // Free with nobody to fly it: it stands
    scene.look('free', null);
    expect(draw(100).camera.position.distanceTo(from)).toBeLessThan(0.001);
    scene.look('orbit', null);
    scene.flight(flight);
    scene.look('free', null);
    expect(draw(0).camera.position.distanceTo(from)).toBeLessThan(0.001);
    expect(looking().distanceTo(before)).toBeLessThan(0.001);

    flight.look(100, -200, 0.005);
    const turned = looking();
    expect(turned.y).toBeGreaterThan(before.y + 0.5);
    flight.press('KeyW', false);
    const flown = draw(100).camera.position.clone();
    expect(flown.distanceTo(from)).toBeCloseTo(1.4, 3);
    expect(flown.clone().sub(from).normalize().distanceTo(turned)).toBeLessThan(0.01);

    // Down for a long while: it stops above the floor
    flight.letGo();
    flight.press('KeyQ', true);
    for (let i = 0; i < 200; i++) draw(100);
    expect(draw(100).camera.position.y).toBe(0.5);
    scene.dispose();
  });

  it('leaves out the players\' names and rings when they are not wanted, a clip without them say', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const tags = () => { scene.show(momentsAt(replay, 1200), null); return [0, 1].map(id => named(`player-${id}`).getObjectByName('name-tag')!.visible); };
    expect(tags()).toContain(true);
    scene.names(false);
    expect(tags()).toEqual([false, false]);
    scene.dispose();
  });

  it('tells the steps a player shown has taken, and none for who is not there', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(scene.steps(0)).toBeNull();
    // Ana has walked 6.7 feet, of a stride's 9; Bo stands
    scene.show(momentsAt(replay, 1000), null, 1000);
    expect([scene.steps(0), scene.steps(1), scene.steps(9)]).toEqual([1, null, null]);
    expect(scene.down(0)).withContext('alive').toBeNull();
    scene.dispose();
  });

  it('has the camera where a clip wants it, whoever else would move it, and lets go of it there', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const flight = new ReplayFlight(false);
    scene.flight(flight);
    draw();
    flight.press('KeyW', false);
    // From the camera about the court, which it is no more
    scene.film({ position: [3, 4, 5], target: [3, 4, 9] });
    expect(draw(500).camera.position.toArray()).toEqual([3, 4, 5]);
    const { position, target } = scene.shot();
    expect(position).toEqual([3, 4, 5]);
    expect(target.map(v => Math.round(v * 1000) / 1000)).toEqual([3, 4, 6]);

    // As much in the picture as its point had, whatever the camera had since
    scene.film({ position: [3, 4, 5], target: [3, 4, 9], view: 77 });
    expect(draw(0).camera.fov).toBe(77);
    expect(scene.shot().view).toBe(77);

    // Its flight goes on from there, the way it looks
    scene.film(null);
    const flown = draw(100).camera.position;
    expect(flown.x).toBeCloseTo(3, 3);
    expect(flown.z).toBeCloseTo(6.4, 3);
    scene.dispose();
  });

  it('flies out of a player\'s eyes as wide as it saw, not seeing them until it is clear of their head', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const flight = new ReplayFlight(false);
    scene.flight(flight);
    scene.show(momentsAt(replay, 1200), null);
    scene.look('first', 0);
    const eyes = draw(16).camera.position.clone();
    const wide = draw(0).camera.fov;

    scene.look('free', 0);
    expect(draw(0).camera.position.distanceTo(eyes)).toBeLessThan(0.001);
    expect(draw(0).camera.fov).toBe(wide);
    scene.show(momentsAt(replay, 1201), null);
    expect(named('player-0').visible).toBeFalse();

    flight.press('KeyE', false);
    draw(100);
    expect(named('player-0').visible).toBeTrue();
    // Clear of them once, they stay in sight; and any other camera has its own width again
    scene.look('orbit', 0);
    expect(draw(0).camera.fov).toBe(45);

    // Out of the eyes of one who is down there is no head to clear: living again, they are seen at once
    flight.letGo();
    scene.look('first', 1);
    scene.show(momentsAt(replay, 1300), null);
    scene.look('free', 1);
    scene.show(momentsAt(replay, 1550), null);
    expect(named('player-1').visible).toBeTrue();
    scene.dispose();
  });

  it('outlines a Spartan in its team\'s color, and tints one in many pieces instead', async () => {
    const THREE = await import('three');
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.spartan(0, triangle)).toBeTrue();

    const glow = named('player-0').getObjectByName('team-glow') as InstanceType<typeof THREE.Mesh>;
    const look = glow.material as InstanceType<typeof THREE.MeshBasicMaterial>;
    // The armor again from behind, in the team's color, a little larger: its piece's child, so it moves with it
    expect(look.side).toBe(THREE.BackSide);
    expect(look.color.getHexString()).toBe(new THREE.Color(colors.blue).getHexString());
    expect((glow.parent as InstanceType<typeof THREE.Mesh>).geometry).toBe(glow.geometry);
    const shader = { vertexShader: 'void main() {\n#include <begin_vertex>\n#include <project_vertex>\n}' };
    look.onBeforeCompile(shader as never, null as never);
    // As wide on a weapon, whose model is a third the size and stands scaled up under its hand
    expect(shader.vertexShader).toContain('transformed += normalize(normal) * 0.0220 / grown * clamp(away / 20.0, 1.0, 2.0);');
    // Round its edge alone: the shell is as deep as if it stood a little behind, where the armor in front of it covers it
    expect(shader.vertexShader).toContain('#include <project_vertex>\n  vec4 behind = projectionMatrix * (mvPosition - vec4(0.0, 0.0, 0.15, 0.0));\n  gl_Position.z = behind.z / behind.w * gl_Position.w;');
    scene.dispose();

    // A skinned piece's outline is on the same bones
    const bone = new THREE.Bone();
    const skinned = new THREE.SkinnedMesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial());
    skinned.add(bone);
    skinned.bind(new THREE.Skeleton([bone]));
    const body = new THREE.Group().add(skinned);
    teamGlow(THREE, body, '#0000ff');
    const shell = skinned.getObjectByName('team-glow') as InstanceType<typeof THREE.SkinnedMesh>;
    expect(shell.isSkinnedMesh).toBeTrue();
    expect(shell.skeleton).toBe(skinned.skeleton);

    // What is seen through (the sword's blade) has none: from behind, it would show through as a solid sheet of the team's color
    const armed = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial()), new THREE.Mesh(new THREE.BufferGeometry(), new THREE.ShaderMaterial({ transparent: true })));
    teamGlow(THREE, armed, '#0000ff');
    expect(armed.children.map(piece => piece.children.length)).toEqual([1, 0]);

    // Parts drawn as one shape (gameWhole.ts) have one outline, of the shape
    const flat = new THREE.PlaneGeometry(), parts = [0, 1].map(() => new THREE.SkinnedMesh(flat.clone(), new THREE.MeshStandardMaterial()));
    for (const part of parts) {
      part.geometry.setAttribute('skinIndex', new THREE.Uint8BufferAttribute(new Uint8Array(16), 4)).setAttribute('skinWeight', new THREE.Float32BufferAttribute(new Float32Array(16), 4));
      part.bind(skinned.skeleton, new THREE.Matrix4());
    }
    const coated = new THREE.Group().add(...parts);
    castMoving(coated);
    expect(joinShapes(THREE, coated)).toBe(1);
    teamGlow(THREE, coated, '#0000ff');
    expect(coated.children.map(part => part.children.map(child => child.name))).toEqual([[], [], ['team-glow']]);

    // Many pieces: no outlines, a tint, but not over what glows by its own picture or cannot glow
    const many = new THREE.Group();
    for (let i = 0; i < 41; i++) many.add(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial()));
    const lit = new THREE.MeshStandardMaterial({ emissiveMap: new THREE.Texture() });
    many.add(new THREE.Mesh(new THREE.BufferGeometry(), [lit, new THREE.MeshBasicMaterial()]));
    teamGlow(THREE, many, '#0000ff');
    expect(many.getObjectByName('team-glow')).toBeUndefined();
    const tinted = (many.children[0] as InstanceType<typeof THREE.Mesh>).material as InstanceType<typeof THREE.MeshStandardMaterial>;
    expect(tinted.emissive.getHexString()).toBe('0000ff');
    expect(tinted.emissiveIntensity).toBeCloseTo(0.3, 6);
    expect(lit.emissive.getHexString()).toBe('000000');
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

  describe('with a player who dies', () => {
    /** Bo, with his own Spartan, is killed by Ana at tick 1200, from the middle of the court, and lives again at 1443. */
    const dying = async (tick: number, look: 'first' | 'follow' | 'orbit' = 'orbit') => {
      const file = sampleReplayFile();
      file.lives[2].t = [1443, 300];
      const film = readReplay(file);
      const scene = await createReplayScene(sized(), film, null, colors, none, log(), graphics);
      expect(await scene.spartan(1, skeletonModel(triangle))).toBeTrue();
      scene.show(momentsAt(film, 1190), null, 1190);
      scene.look(look, 1);
      const show = (at: number) => scene.show(momentsAt(film, at), null, at);
      show(tick);
      return { scene, show, bo: named('player-1') };
    };
    const head = (of: Object3D) => {
      of.updateMatrixWorld(true);
      return of.getObjectByName('b_head')!.matrixWorld.elements[13];
    };

    it('shows the body where the blow throws it until the tick they live again, without ring or name', async () => {
      const { scene, show, bo } = await dying(1300);

      expect(bo.visible).toBeTrue();
      expect(head(bo)).toBeLessThan(0.6);
      // Thrown away from Ana
      expect(bo.position.x).toBeGreaterThan(5 * metersPerFoot + 2);
      const marks = () => bo.children.filter(part => part.visible && (part as Mesh).geometry?.type === 'RingGeometry').length;
      expect(marks()).toBe(0);
      show(1442);
      expect(bo.visible).toBeTrue();
      show(1443);
      expect(bo.visible).toBeTrue();
      expect(marks()).toBe(1);
      expect(head(bo)).toBeGreaterThan(1.5);
      expect(bo.position.x).toBeCloseTo(40 * metersPerFoot, 3);
      scene.dispose();
    });

    it('shows the same body jumped to or scrubbed back to, and nobody before he was ever hit', async () => {
      const { scene, show, bo } = await dying(1230);
      const [height, x] = [head(bo), bo.position.x];
      show(1400);
      show(1230);
      expect([head(bo), bo.position.x]).toEqual([height, x]);
      show(1100);
      expect(head(bo)).toBeGreaterThan(1.5);
      show(1230);
      expect([head(bo), bo.position.x]).toEqual([height, x]);
      scene.dispose();
    });

    it('steps back from the eyes of a player who dies, to watch where they lie, and returns to them as they live again', async () => {
      const { scene, show, bo } = await dying(1199, 'first');
      expect(bo.visible).toBeFalse();
      const eyes = draw().camera.position.clone();
      show(1201);
      // Seen now, the camera on its way out of him rather than there at once
      expect(bo.visible).toBeTrue();
      expect(draw(16).camera.position.distanceTo(eyes)).toBeLessThan(2);
      show(1400);
      for (let i = 0; i < 60; i++) draw(50);
      const { camera } = draw();
      const from = Math.hypot(camera.position.x - bo.position.x, camera.position.z - bo.position.z);
      expect(from).toBeGreaterThan(1.5);
      expect(from).toBeLessThan(6);
      scene.look('first', 1);
      expect(bo.visible).toBeTrue();
      show(1500);
      expect(bo.visible).toBeFalse();
      scene.dispose();
    });

    it('follows a body from above too', async () => {
      const { scene, show, bo } = await dying(1201, 'follow');
      const apart = () => draw().camera.position.clone().sub(bo.position).setY(0).length();
      const near = apart();
      show(1350);
      expect(apart()).toBeCloseTo(near, 1);
      scene.dispose();
    });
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
    /** Ana stands until tick 900 (swinging at 700), then runs 18 ft a second along +x, aiming that way; she has the ball 900 to 1100, and a hammer in hand throughout. */
    const acting = () => {
      const file = sampleReplayFile();
      file.lives[0] = { player: 0, t: [600, 300, 300], x: [0, 0, 1800], y: [0, 0, 0], yaw: [0, 0, 0] };
      file.actions.melee = [[700, 0]];
      file.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }];
      return file;
    };
    const part = (name: string, player = 0) => named(`player-${player}`).getObjectByName(name)!;
    /** Which of its weapons a player's Spartan shows. */
    const inHands = (player = 0) => (['hammer', 'sword'] as const).filter(weapon => part(weapon, player).scale.x > 0);

    it('poses a Spartan with them once they are in, with its own weapon in its hands', async () => {
      const replay = readReplay(acting());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(0, spartan({ stance: ['sword'], 'Any Pose': ['hammer'] }))).toBeTrue();

      // Until the clips are in, it stands as its model's stance has it, with the hammer the film says is in its hands
      scene.show(momentsAt(replay, 650), null);
      expect(part('b_pelvis').position.x).toBe(0);
      expect(inHands()).toEqual(['hammer']);

      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      scene.show(momentsAt(replay, 650), null);
      expect(part('b_pelvis').position.x).toBeCloseTo(5, 5);
      expect(inHands()).toEqual(['hammer']);
      // Through a swing, running (with the ball: no clips of its own yet, so the hammer's), and back again: one pose each time
      for (const tick of [720, 1000, 1150, 650]) {
        scene.show(momentsAt(replay, tick), null);
        expect(part('b_pelvis').position.x).withContext(`tick ${tick}`).toBeCloseTo(5, 5);
      }
      // A foot a second is a shift of weight to the clips, not a step
      expect(scene.steps(0)).toBeNull();
      // A carrier's hands hold no weapon, whichever class's clips move them
      scene.show(momentsAt(replay, 1000), null);
      expect(inHands()).toEqual([]);
      scene.dispose();
    });

    it('lets the dead go the game\'s way once the clips every Spartan shares are in, and forgets how they fell before', async () => {
      const replay = readReplay(sampleReplayFile());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      const shared = read(clipsOf('any'));
      const [idle] = shared.animations;
      const body = { bone: 'b_pelvis', mass: 30, center: [0, 0, 0], inertia: [1, 1, 1], drag: [0, 0], balls: [[0, 0, 0, 0.2]] };
      shared.scenes[0].extras = { ragdoll: { bodies: [body], joints: [], hinges: [], pairs: [] } };
      shared.animations = [{ ...idle, name: 'death:soft:back:gut', extras: { ragdoll: 1, travels: true } }, { ...idle, name: 'lean:any', extras: { layer: 'overlay', aims: [[0, 0]] } }];
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(1, skeletonModel(triangle))).toBeTrue();
      const dead = () => { scene.show(momentsAt(replay, 1210), null, 1210); return part('b_pelvis', 1).getWorldPosition(new (part('b_pelvis', 1).position.constructor as typeof Vector3)()).toArray().map(v => v.toFixed(3)).join(); };
      const before = dead();

      expect(await scene.animations('shared', address(shared))).toBeTrue();
      expect(dead()).not.toBe(before);
      expect(named('player-1').visible).toBeTrue();
      scene.dispose();
    });

    it('takes the second weapon off the body as he dies, by the game\'s falls and without them, and gives it back when he lives again', async () => {
      const file = sampleReplayFile(), model = read(skeletonModel(triangle));
      file.lives[2].t = [1443, 300];
      const film = readReplay(file), bone = (name: string) => model.nodes.findIndex((node: { name: string }) => node.name === name);
      model.nodes.push({ name: 'weapon:Energy Sword', mesh: 0, scale: [0, 0, 0], extras: { weapon: 'Energy Sword' } }, { name: 'weapon:Gravity Hammer', mesh: 0, scale: [0, 0, 0], extras: { weapon: 'Gravity Hammer' } });
      const grip = model.nodes[bone('b_r_grip')];
      grip.children = [...grip.children ?? [], model.nodes.length - 2, model.nodes.length - 1];
      const scene = await createReplayScene(sized(), { ...film, grifball: true }, null, colors, none, log(), graphics);
      expect(await scene.spartan(1, address(model))).toBeTrue();
      const worn = (tick: number) => {
        scene.show(momentsAt(film, tick), null, tick);
        const seen: string[] = [];
        named('player-1').traverseVisible(part => { if (part.userData['stowed']) seen.push(part.userData['stowed'] as string); });
        return seen;
      };

      for (const shared of [false, true]) {
        if (shared) {
          const deaths = read(clipsOf('any')), [idle] = deaths.animations;
          deaths.scenes[0].extras = { ragdoll: { bodies: [{ bone: 'b_pelvis', mass: 30, center: [0, 0, 0], inertia: [1, 1, 1], drag: [0, 0], balls: [[0, 0, 0, 0.2]] }], joints: [], hinges: [], pairs: [] } };
          deaths.animations = [{ ...idle, name: 'death:soft:back:gut', extras: { ragdoll: 1, travels: true } }, { ...idle, name: 'lean:any', extras: { layer: 'overlay', aims: [[0, 0]] } }];
          expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
          expect(await scene.animations('shared', address(deaths))).toBeTrue();
        }
        expect(worn(1190).length).withContext('alive').toBe(1);
        for (const tick of [1201, 1300, 1230, 1442]) expect(worn(tick)).withContext(`dead, tick ${tick}, shared file: ${shared}`).toEqual([]);
        expect(worn(1443).length).withContext('again').toBe(1);
        expect(worn(1300)).withContext('jumped back to').toEqual([]);
      }
      scene.dispose();
    });

    it('finds the pose that shows a weapon by what the pose shows, whatever it is called, or the stance\'s', async () => {
      const file = acting();
      // Ana holds a sword from tick 800; Bo a sword throughout
      file.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }, { tick: 800, player: 0, weapon: 'Energy Sword' }, { tick: 600, player: 1, weapon: 'Energy Sword' }];
      const replay = readReplay(file);
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(0, spartan({ neutral: [], 'Some Emote': [], 'Pose One': ['hammer'], 'Pose Two': ['sword', 'hammer'] }))).toBeTrue();
      // Bo's model has only a stance, which shows its sword: that is the sword the film says he holds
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

      // One for the hammer, one for the ball's empty hands
      const held = new Set(asked.calls.allArgs().map(([clip]) => clip).filter(clip => typeof clip !== 'string' && clip.name.startsWith('held')));
      expect(held.size).toBe(2);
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

    /**
     * The light model of a Spartan whose owner picked one weapon: that weapon alone, at full size where the model rests
     * (a pose scales it, to full size in the stance), with a blade if it is a sword.
     */
    const lite = (weapon: string, blade = false) => {
      const model = read(triangleWith('stance'));
      model.nodes = [{ mesh: 0, name: weapon, scale: [1, 1, 1], ...(blade ? { children: [3] } : {}) }, { name: 'b_pelvis' }, { name: 'b_r_grip', translation: [0, 1, 2] }, { mesh: 1, name: 'blade' }];
      model.scenes[0].nodes = [0, 1, 2];
      model.materials = [{ extensions: { PLAYGRIFBALL_energy_sword: { textures: {} } } }];
      model.meshes.push({ primitives: [{ attributes: { POSITION: 0 }, material: 0 }] });
      model.accessors.push({ bufferView: 0, byteOffset: 0, componentType: 5126, count: 1, type: 'VEC3' }, { bufferView: 0, byteOffset: 12, componentType: 5126, count: 1, type: 'VEC3' });
      model.animations = [{ name: 'stance', samplers: [{ input: 1, output: 3 }, { input: 1, output: 4 }], channels: [{ sampler: 1, target: { node: 0, path: 'scale' } }] }];
      return address(model);
    };
    /** Ana carries the ball (7256 to 9295) and Bo holds what a Spartan of the film's match did: a hammer, the sword, nothing after a swing, a rifle. Real ticks. */
    const realMoments = () => {
      const file = sampleReplayFile({
        film: { tick_rate: 60, end: 10200, match_start: 7000 },
        players: [{ id: 0, xuid: '1', name: 'Ana', team: 0 }, { id: 1, xuid: '2', name: 'Bo', team: 1 }],
        lives: [{ player: 0, t: [7000, 3200], x: [0, 600], y: [0, 0], yaw: [0, 0] }, { player: 1, t: [7000, 3200], x: [100, 600], y: [100, 0], yaw: [0, 0] }],
        kills: [],
        actions: { jump: [], melee: [[8472, 0], [9293, 0], [7523, 1], [7820, 1], [7897, 1], [8458, 1]], thrust: [], sprint: [] },
        ball: { carries: [[0, 7256, 9295]], loose: [] },
        score: { teams: [], rounds: [] },
      });
      const change = (player: number, ...changes: [number, string?][]) => changes.map(([tick, weapon]) => ({ tick, player, ...(weapon ? { weapon } : {}) }));
      file.weapons = [
        ...change(0, [7000, 'Gravity Hammer'], [7256, 'Generic Ball'], [9296], [9537, 'Gravity Hammer']),
        ...change(1, [7141], [7382, 'Gravity Hammer'], [7388, 'Energy Sword'], [7427, 'Gravity Hammer'], [7561, 'Energy Sword'], [7606, 'Gravity Hammer'],
          [7911], [7944, 'MA40 Assault Rifle'], [8152, 'Gravity Hammer'], [8480], [8721, 'Gravity Hammer']),
      ].sort((a, b) => a.tick - b.tick);
      return file;
    };
    const ticks = [7100, 7390, 7570, 7700, 7930, 8000, 8300, 8473, 8600, 9100, 9300, 9400, 9600];

    it('never shows a weapon the film did not name: a light model\'s own pick (a skewer) stays out of the hands', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(1, lite('skewer'))).toBeTrue();

      // Every moment of the film's, with the clips in: held out neither with the hammer, the sword, the rifle or empty hands
      for (const tick of ticks) {
        scene.show(momentsAt(replay, tick), null);
        expect(part('skewer', 1).scale.x).withContext(`tick ${tick}`).toBeCloseTo(0, 6);
      }
      scene.dispose();
    });

    it('does the same before the clips have come (the legs swung), and for the stance the model stands in', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(1, lite('sniper'))).toBeTrue();

      for (const tick of ticks) {
        scene.show(momentsAt(replay, tick), null);
        expect(part('sniper', 1).scale.x).withContext(`tick ${tick}`).toBeCloseTo(0, 6);
      }
      scene.dispose();
    });

    it('holds nothing but the ball while carrying it, and never a sword the film does not name, even where the model shows a sword at rest', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.animations('ball', clipsOf('ball'))).toBeTrue();
      expect(await scene.spartan(0, lite('sword', true))).toBeTrue();

      // Carrying (7256 to 9295, a swing at 8472 in it), hands empty after (9296), and a hammer in hand again from 9537: the model has no hammer
      for (const tick of [7300, 8000, 8473, 9100, 9300, 9400, 9600]) {
        scene.show(momentsAt(replay, tick), null);
        expect(part('sword').scale.x).withContext(`tick ${tick}`).toBeCloseTo(0, 6);
      }
      scene.dispose();
    });

    it('shows a light model\'s sword when the film says sword, and its hammer when it says hammer, never the other', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.spartan(0, lite('sword', true))).toBeTrue();
      expect(await scene.spartan(1, lite('hammer'))).toBeTrue();

      // Bo has the sword 7388 to 7427 and 7561 to 7606; the hammer 7606 to 7911
      scene.show(momentsAt(replay, 7400), null);
      expect([part('sword').scale.x, part('hammer', 1).scale.x].map(x => Math.abs(x) < 1e-6)).toEqual([true, true]);
      scene.show(momentsAt(replay, 7580), null);
      expect([part('sword').scale.x, part('hammer', 1).scale.x].map(x => Math.abs(x) < 1e-6)).toEqual([true, true]);
      scene.show(momentsAt(replay, 7700), null);
      expect(part('hammer', 1).scale.x).toBeGreaterThan(0);
      scene.show(momentsAt(replay, 7930), null);
      expect(part('hammer', 1).scale.x).withContext('where the film says empty hands, then a rifle').toBeGreaterThan(0);
      scene.dispose();
    });

    it('shows the sword of a model that has one at the moments the film says sword', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(await scene.animations('sword', clipsOf('sword'))).toBeTrue();
      expect(await scene.spartan(1, lite('sword', true))).toBeTrue();

      scene.show(momentsAt(replay, 7400), null);
      expect(part('sword', 1).scale.x).toBeGreaterThan(0);
      // The hammer is back in the film's hands, which this model has no hammer for
      scene.show(momentsAt(replay, 7700), null);
      expect(part('sword', 1).scale.x).toBeCloseTo(0, 6);
      scene.dispose();
    });

    it('draws a sword\'s blade as strong as the game does in the court\'s own light, held down in any other, and flowing', async () => {
      spyOnProperty(window, 'innerWidth').and.returnValue(1600);
      const scene = await createReplayScene(sized(), readReplay(realMoments()), null, colors, none, log(), targets());
      const model = read(texturedTriangle(4));
      model.nodes[0].name = 'triangle';
      const textures = Object.fromEntries(['AlphaMap', 'EnergyLayer1', 'EnergyLayer2', 'Flowmap', 'FlowmapOffset', 'Palette', 'RevealGradient', 'UvDistort'].map(slot => [slot, 0]));
      model.materials = [{ alphaMode: 'BLEND', extensions: { PLAYGRIFBALL_energy_sword: { textures, values: { emissive_strength: 30, noon_exposure: -1.25, midnight_exposure: 1, noon_exposure_mult: 1, midnight_exposure_mult: 0.4 } } } }];
      expect(await scene.spartan(1, address(model))).toBeTrue();
      const blade = part('triangle', 1) as Mesh, { uniforms } = blade.material as unknown as { uniforms: Record<string, { value: number }> };
      const seen = () => { blade.onBeforeRender(null as never, null as never, null as never, null as never, null as never, null as never); return uniforms['emissive'].value; };

      expect(seen()).toBeCloseTo(3, 10);
      expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
      now += 2000;
      expect(seen()).toBeCloseTo(30 * (1 - 0.6 / 9), 10);
      expect(uniforms['time'].value).toBeCloseTo(now / 1000, 10);
      expect(await scene.court(triangle)).toBeTrue();
      expect(seen()).toBeCloseTo(3, 10);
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

    /**
     * A light model made to the render service's contract: each weapon one node under the grip bone, marked
     * `extras.weapon` with its catalog name and resting at scale 0, the node's own name as a loader rewrites it. The stance
     * weapon (the first of `weapons` when `stanceHolds`) is scaled to full size by the `stance` clip, as the file does.
     */
    const marked = (weapons: string[], stanceHolds = true) => {
      const model = read(triangleWith('stance'));
      const nodes = weapons.map(weapon => ({ mesh: 0, name: `weapon:${weapon}`, extras: { weapon }, scale: [0, 0, 0] }));
      model.nodes = [{ name: 'b_pelvis' }, { name: 'b_r_grip', translation: [0, 1, 2], children: weapons.map((_, i) => i + 2) }, ...nodes];
      model.scenes[0].nodes = [0, 1];
      model.accessors.push({ bufferView: 0, byteOffset: 0, componentType: 5126, count: 1, type: 'VEC3' }, { bufferView: 0, byteOffset: 12, componentType: 5126, count: 1, type: 'VEC3' });
      model.animations = [{ name: 'stance', samplers: [{ input: 1, output: 3 }, { input: 1, output: 4 }], channels: stanceHolds ? [{ sampler: 1, target: { node: 2, path: 'scale' } }] : [] }];
      if (!stanceHolds) delete model.animations;
      return address(model);
    };
    /** The catalog names of the weapons a player's Spartan shows now: seen and with size. */
    const shownWeapons = (player = 0) => {
      const names: string[] = [];
      named(`player-${player}`).traverse(o => {
        if (typeof o.userData['weapon'] === 'string' && o.visible && o.scale.x > 0) names.push(o.userData['weapon']);
      });
      return names;
    };

    it('shows the weapon the film says by the mark on the weapon\'s node, and never the stance\'s or another', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      // The stance holds a skewer (shown by the stance clip): the model carries the hammer and the sword besides
      expect(await scene.spartan(0, marked(['Skewer', 'Gravity Hammer', 'Energy Sword']))).toBeTrue();
      expect(await scene.spartan(1, marked(['Skewer', 'Gravity Hammer', 'Energy Sword']))).toBeTrue();

      // Before any moment is shown: nothing, not even the stance's weapon
      expect(shownWeapons(1)).toEqual([]);
      // Bo: the sword 7388 to 7427, the hammer 7606 to 7911, then what the film calls empty hands (7930) and a rifle (8000): the hammer still. Ana carries the ball from 7256
      const seen = new Map<number, string[]>();
      for (const tick of [7400, 7700, 7930, 8000, 8300, 8600]) {
        scene.show(momentsAt(replay, tick), null);
        seen.set(tick, shownWeapons(1));
        expect(shownWeapons(0)).withContext(`Ana, tick ${tick}`).toEqual([]);
      }
      expect([...seen]).toEqual([[7400, ['Energy Sword']], [7700, ['Gravity Hammer']], [7930, ['Gravity Hammer']], [8000, ['Gravity Hammer']], [8300, ['Gravity Hammer']], [8600, ['Gravity Hammer']]]);
      scene.dispose();
    });

    it('shows nothing, rather than another weapon, when the model does not carry the one the film names', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(1, marked(['Skewer', 'Gravity Hammer']))).toBeTrue();

      scene.show(momentsAt(replay, 7400), null);
      expect(shownWeapons(1)).toEqual([]);
      scene.show(momentsAt(replay, 7700), null);
      expect(shownWeapons(1)).toEqual(['Gravity Hammer']);
      scene.dispose();
    });

    it('sizes the weapon it shows to full, whatever size the file rests it at', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(1, marked(['Gravity Hammer'], false))).toBeTrue();

      scene.show(momentsAt(replay, 7700), null);

      const hammer = named('player-1');
      let scale = -1;
      hammer.traverse(o => { if (o.userData['weapon'] === 'Gravity Hammer') scale = o.scale.y; });
      expect(scale).toBe(1);
      scene.dispose();
    });

    it('poses a model with the weapons\' marks the same before the clips have come and after', async () => {
      const replay = readReplay(realMoments());
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.spartan(1, marked(['Skewer', 'Gravity Hammer']))).toBeTrue();

      scene.show(momentsAt(replay, 7700), null);
      expect(shownWeapons(1)).toEqual(['Gravity Hammer']);
      expect(await scene.animations('hammer', clipsOf('hammer'))).toBeTrue();
      expect(shownWeapons(1)).toEqual(['Gravity Hammer']);
      scene.dispose();
    });
  });

  describe('with the game\'s own ball model', () => {
    const read = (url: string) => JSON.parse(atob(url.split(',')[1]));
    /** The model as the render service makes it: a `court` node (the game's unit, 3.048, and a turn) with the one node `ball` in it. */
    const ballModel = () => {
      const model = read(triangle);
      model.nodes = [{ name: 'court', scale: [3.048, 3.048, 3.048], rotation: [0, 0.38268343, 0, 0.92387953], children: [1] }, { name: 'ball', mesh: 0, translation: [10, 0, 0] }];
      return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(model));
    };
    /** The size across of what a node draws, and where its middle is, in the scene's meters. */
    const extent = async (node: Object3D) => {
      const THREE = await import('three');
      node.updateWorldMatrix(true, true);
      const box = new THREE.Box3().setFromObject(node);
      return { size: Math.max(...box.getSize(new THREE.Vector3()).toArray()), middle: box.getCenter(new THREE.Vector3()) };
    };

    it('hangs the Thruster on the Spartans that come once its file is read, and leaves them without when it cannot be', async () => {
      const spartan = () => {
        const model = read(triangle);
        model.nodes = [{ name: 'b_pelvis', children: [1] }, { mesh: 0 }];
        return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(model));
      };
      const file = read(triangle);
      file.nodes = [{ name: 'court', children: [1] }, { name: 'thruster', mesh: 0 }];
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.thruster('data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
      expect(await scene.thruster(triangle)).toBeFalse();
      expect(await scene.spartan(0, spartan())).toBeTrue();
      expect(named('player-0').getObjectByName('thruster')).toBeUndefined();

      expect(await scene.thruster('data:model/gltf+json;base64,' + btoa(JSON.stringify(file)))).toBeTrue();
      expect(await scene.spartan(1, spartan())).toBeTrue();
      expect(named('player-1').getObjectByName('thruster')!.parent!.name).toBe('b_pelvis');
      scene.dispose();
    });

    it('draws the gold sphere until the model comes, then the model in its place, about 0.30 m across, carried and lying', async () => {
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      scene.show(momentsAt(replay, 1000), null);
      expect(named('ball-sphere').visible).toBeTrue();

      expect(await scene.ballModel(ballModel())).toBeTrue();

      expect(named('ball-sphere').visible).toBeFalse();
      const ball = named('ball');
      // Carried: its middle is where the sphere's was, ahead of the carrier and up
      const carried = await extent(named('ball-model'));
      expect(carried.size).toBeCloseTo(0.3, 5);
      expect(carried.middle.distanceTo(ball.position)).toBeCloseTo(0, 5);
      expect(ball.position.y).toBeGreaterThan(1);
      // Lying: its underside on the floor
      scene.show(momentsAt(replay, 1500), { x: 100, y: 0 });
      const lying = await extent(named('ball-model'));
      expect(lying.middle.y).toBeCloseTo(0.15, 5);
      expect(lying.middle.x).toBeCloseTo(100 * metersPerFoot, 5);
      scene.dispose();
    });

    it('puts the ball on the court\'s stand while it lies there, with the game\'s marks round it', async () => {
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      const court = read(triangle);
      court.nodes = [{ name: 'Ball_Stand_1', mesh: 0, translation: [30, replay.floor * metersPerFoot + 0.02, 0] }];
      expect(named('ball-marks').visible).toBeFalse();
      expect(await scene.ballModel(ballModel())).toBeTrue();
      expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(court)))).toBeTrue();

      scene.show(momentsAt(replay, 1500), { x: 30 / metersPerFoot, y: 0 });
      expect(named('ball-marks').visible).toBeTrue();
      expect(named('ball-ring').visible).toBeTrue();
      expect(named('ball').position.y).toBeCloseTo(0.215, 5);
      // Rolled off it: on the floor
      scene.show(momentsAt(replay, 1500), { x: 32 / metersPerFoot, y: 0 });
      expect(named('ball').position.y).toBeCloseTo(0.15, 5);
      // Picked up
      scene.show(momentsAt(replay, 1000), null);
      expect(named('ball-ring').visible).toBeFalse();
      scene.dispose();
    });

    it('keeps the gold sphere when the file cannot be read or has no ball in it, and says so', async () => {
      const warned = log();
      const scene = await createReplayScene(sized(), replay, null, colors, none, warned, graphics);

      expect(await scene.ballModel('data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
      expect(await scene.ballModel(triangle)).toBeFalse();

      scene.show(momentsAt(replay, 1500), { x: 100, y: 0 });
      expect(named('ball-sphere').visible).toBeTrue();
      expect(named('ball').position.y).toBeCloseTo(0.24, 5);
      expect(warned.warn).toHaveBeenCalledTimes(2);
      scene.dispose();
    });

    it('gives way to a newer model, and lets go of the ball with the scene, or when it arrives after the scene has gone', async () => {
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
      expect(await scene.ballModel(ballModel())).toBeTrue();
      expect(await scene.ballModel(ballModel())).toBeTrue();

      expect(draw(0).scene.getObjectByName('ball')!.children.filter(c => c.name === 'ball-pivot')).toHaveSize(1);
      scene.dispose();
      expect(await scene.ballModel(ballModel())).toBeFalse();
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

  it('shows the score of the moment on the real court\'s own scoreboard, whichever way the replay is moved', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    // Asked before the court is there: the court comes showing it
    scene.score([1, 0]);
    const gltf = JSON.parse(atob(withEnvironment({ scoreboard: { teams: [{ team: 0, segments: [5], scores: { 1: [5] } }] } }).split(',')[1]));
    gltf.nodes[0].name = 'Lamp @5';
    // Farther from the camera than the game still draws a segment (101 m): the score is to be read from anywhere
    gltf.nodes[0].translation = [0, replay.floor * metersPerFoot, -300];
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();
    const lamp = (): Object3D => {
      const found: Object3D[] = [];
      named('real-court').traverse(part => { if (part.userData['name'] === 'Lamp @5') found.push(part); });
      return found[0];
    };

    const from = draw(0).camera.position, at = lamp().matrixWorld.elements;
    expect(Math.hypot(at[12] - from.x, at[13] - from.y, at[14] - from.z)).toBeGreaterThan(101);
    expect(lamp().visible).toBeTrue();
    scene.score([0, 0]);
    expect(lamp().visible).withContext('a score the board has no segment for').toBeFalse();
    scene.score([1, 3]);
    expect(lamp().visible).toBeTrue();
    // A court whose file has no board is left as it is, and so is the plain court
    expect(await scene.court(triangle)).toBeTrue();
    scene.score([0, 0]);
    scene.plainCourt();
    scene.score([2, 2]);
    expect(named('plain-court').visible).toBeTrue();
    scene.dispose();
  });

  it('puts the plain court back, with its look, when asked, and lets go of the real one', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const hemisphere = () => hemisphereOf().color.getHex();
    const before = [hemisphere(), hemisphereOf().groundColor.getHex()];
    // Nothing to put back before a court came
    scene.plainCourt();
    expect(named('plain-court').visible).toBeTrue();
    expect(await scene.court(withEnvironment(probe))).toBeTrue();
    expect(draw(0).scene.background).not.toBeNull();

    scene.plainCourt();

    expect(draw(0).scene.getObjectByName('real-court')).toBeUndefined();
    expect(named('plain-court').visible).toBeTrue();
    expect(draw(0).scene.background).toBeNull();
    expect([hemisphere(), hemisphereOf().groundColor.getHex()]).toEqual(before);
    scene.dispose();
  });

  it('lets a court still on its way go when the plain one was asked for meanwhile', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const coming = scene.court(triangle);
    scene.plainCourt();

    expect(await coming).toBeFalse();

    expect(draw(0).scene.getObjectByName('real-court')).toBeUndefined();
    expect(named('plain-court').visible).toBeTrue();
    // Asked for again, it comes
    expect(await scene.court(triangle)).toBeTrue();
    expect(named('plain-court').visible).toBeFalse();
    scene.dispose();
  });

  it('stands the players on the plain floor again once the real court has gone, and the marks back at its height', async () => {
    const withGoals = { goals: [{ team: 0, x: 0, y: 0, z: 0, radius: 5 }], ball: null, spawns: [] };
    const scene = await createReplayScene(sized(), replay, withGoals, colors, none, log(), graphics);
    expect(await scene.court(triangle)).toBeTrue();
    scene.plainCourt();

    expect(named('goal-0').position.y).toBeCloseTo(0.05, 6);
    scene.dispose();
  });

  it('draws the Spartans together once none has come for a moment, and one by one while another comes', async () => {
    // A card that can copy between pictures: what the Spartans share theirs by
    const copying: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await graphics(THREE, canvas);
      return { ...made, renderer: { ...made.renderer, copyTextureToTexture: () => undefined, initTexture: () => undefined, getContext: () => ({ getParameter: () => 256 }) } as typeof made.renderer };
    };
    const until = async (done: () => boolean) => { for (let i = 0; i < 400 && !done(); i++) await new Promise(resolve => { setTimeout(resolve, 10); }); };
    const crowd = () => draw(0).scene.getObjectByName('crowd');
    const outlined = () => !!named('player-0').getObjectByName('team-glow');
    const warned = log(), scene = await createReplayScene(sized(), replay, null, colors, none, warned, copying);
    scene.show(momentsAt(replay, 1000), null);
    await scene.spartan(0, solidTriangle());
    expect([outlined(), crowd()]).toEqual([true, undefined]);

    await until(() => !!crowd());
    expect(crowd()!.children.map(part => part.name)).toContain('team-glow');
    expect(outlined()).toBeFalse();
    scene.outlines(false);
    expect(crowd()!.getObjectByName('team-glow')!.visible).toBeFalse();

    // A newer render of theirs is drawn by itself, and what is left of the old one is gone with it, until all are put together again
    const first = crowd();
    await scene.spartan(0, solidTriangle());
    expect(outlined()).toBeTrue();
    expect(crowd()).toBe(first);
    await until(() => !!crowd() && crowd() !== first);
    expect(crowd()!.getObjectByName('team-glow')!.visible).toBeFalse();
    expect(warned.warn).not.toHaveBeenCalled();
    scene.dispose();
  });

  it('shows and hides the team outlines of every Spartan, those that load later too, and gives the tint back', async () => {
    const THREE = await import('three');
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.spartan(0, triangle)).toBeTrue();
    const glows = () => [0, 1].flatMap(id => named(`player-${id}`).getObjectByName('team-glow') ? [named(`player-${id}`).getObjectByName('team-glow')!.visible] : []);
    expect(glows()).toEqual([true]);

    scene.outlines(false);
    expect(await scene.spartan(1, triangle)).toBeTrue();
    // Hidden for the one that was there, and for the one that came after the choice
    expect(glows()).toEqual([false, false]);
    scene.outlines(true);
    expect(glows()).toEqual([true, true]);
    scene.dispose();

    // The tint of a Spartan in many pieces: given back as it was, not left in the team's color
    const many = new THREE.Group();
    const material = new THREE.MeshStandardMaterial({ emissive: '#102030' });
    material.emissiveIntensity = 0.7;
    for (let i = 0; i < 41; i++) many.add(new THREE.Mesh(new THREE.BufferGeometry(), material));
    const glow = teamGlow(THREE, many, '#0000ff');
    expect([material.emissive.getHexString(), material.emissiveIntensity]).toEqual(['0000ff', jasmine.any(Number) as unknown as number]);
    expect(material.emissiveIntensity).toBeCloseTo(0.3, 6);
    glow.show(false);
    expect([material.emissive.getHexString(), material.emissiveIntensity]).toEqual(['102030', jasmine.any(Number) as unknown as number]);
    expect(material.emissiveIntensity).toBeCloseTo(0.7, 6);
    glow.show(true);
    expect(material.emissive.getHexString()).toBe('0000ff');
  });

  /** The triangle court with an `environment` in its scene's extras, as the render service writes it. */
  const withEnvironment = (environment: unknown): string => {
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.scenes[0].extras = { environment };
    return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
  };
  const probe = {
    sky: { zenith: [0.05, 0.1, 0.4], horizon: [0.9, 0.5, 0.2] },
    sun: { direction: [0, 0, 1], color: [1, 0.5, 0.25], intensity: 50 },
    ambient: [0.2, 0.2, 0.4],
    source: 'level-template-probe',
  };
  const sunOf = () => named('real-court').children.find(child => (child as { isDirectionalLight?: boolean }).isDirectionalLight) as unknown as
    { color: { r: number, g: number, b: number }, intensity: number, position: { x: number, y: number, z: number } };
  const hemisphereOf = () => draw(0).scene.children.find(child => (child as { isHemisphereLight?: boolean }).isHemisphereLight) as unknown as
    { color: { getHex(): number }, groundColor: { getHex(): number } };

  it('shows the court\'s own sky, sun and light when its file has them: the sun from where the file says, bounded', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const before = [hemisphereOf().color.getHex(), hemisphereOf().groundColor.getHex()];
    expect(draw(0).scene.background).toBeNull();

    expect(await scene.court(withEnvironment(probe))).toBeTrue();

    expect(draw(0).scene.background).toEqual(jasmine.objectContaining({ isTexture: true }));
    const sun = sunOf();
    expect(sun.color.r).toBeCloseTo(1, 6);
    expect(sun.color.g).toBeCloseTo(0.5, 6);
    expect(sun.color.b).toBeCloseTo(0.25, 6);
    // A probe's 50 is bounded; the light is a span from the court's middle toward the sun (its low height lifted)
    expect(sun.intensity).toBeCloseTo(1.6, 6);
    expect(sun.position.y).toBeGreaterThan(0);
    expect(sun.position.z).toBeGreaterThan(sun.position.x);
    expect([hemisphereOf().color.getHex(), hemisphereOf().groundColor.getHex()]).not.toEqual(before);
    scene.dispose();
  });

  it('takes a sun\'s missing color and strength from the court\'s old light, and a sky with no ambient leaves the ground as it was', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const ground = hemisphereOf().groundColor.getHex();

    expect(await scene.court(withEnvironment({ sky: { horizon: [0.5, 0.5, 0.5] }, sun: { direction: [1, 1, 0] } }))).toBeTrue();

    const sun = sunOf();
    expect([sun.color.r, sun.color.g, sun.color.b, sun.intensity]).toEqual([1, 1, 1, 0.9]);
    expect(hemisphereOf().groundColor.getHex()).toBe(ground);
    expect(draw(0).scene.background).not.toBeNull();
    scene.dispose();
  });

  it('ignores a file\'s environment that is not usable, and shows what the court always had without one', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const hemisphere = [hemisphereOf().color.getHex(), hemisphereOf().groundColor.getHex()];

    for (const environment of [undefined, 'dusk', { sky: { zenith: [1, 2] }, sun: { direction: [0, 0, 0] }, ambient: 'dark' }]) {
      expect(await scene.court(withEnvironment(environment))).toBeTrue();

      expect(draw(0).scene.background).toBeNull();
      const sun = sunOf();
      expect([sun.color.r, sun.color.g, sun.color.b, sun.intensity]).toEqual([1, 1, 1, 0.9]);
      expect([hemisphereOf().color.getHex(), hemisphereOf().groundColor.getHex()]).toEqual(hemisphere);
    }
    scene.dispose();
  });

  it('puts the plain look back when a court without an environment replaces one with it, freeing the sky it had', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    const hemisphere = [hemisphereOf().color.getHex(), hemisphereOf().groundColor.getHex()];
    expect(await scene.court(withEnvironment(probe))).toBeTrue();
    const sky = draw(0).scene.background as Texture;
    const freed = jasmine.createSpy('dispose');
    sky.addEventListener('dispose', freed);

    expect(await scene.court(triangle)).toBeTrue();

    expect(freed).toHaveBeenCalledTimes(1);
    expect(draw(0).scene.background).toBeNull();
    expect([hemisphereOf().color.getHex(), hemisphereOf().groundColor.getHex()]).toEqual(hemisphere);
    scene.dispose();
  });

  it('frees the sky with the scene', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.court(withEnvironment(probe))).toBeTrue();
    const freed = jasmine.createSpy('dispose');
    (draw(0).scene.background as Texture).addEventListener('dispose', freed);

    scene.dispose();

    expect(freed).toHaveBeenCalledTimes(1);
  });

  /** Where the frames were drawn: the scene's target (null: the screen), and the game's display pass's, as drawn. */
  let frames: { scene: unknown, display: unknown }[] = [];
  /** The sky lights the graphics made: what lit each (the names of the scene's children), and whether it was freed. */
  let skyLights: { texture: Texture, lit: string[], hidden: string[], view: unknown, shadows: unknown, disc: unknown, dispose: jasmine.Spy }[] = [];
  /** The size of the sun's disc in the sky a scene shows, as its shader has it now. */
  const discOf = (lit: Object3D) => ((lit.getObjectByName('game-sky') as Mesh | undefined)?.material as { uniforms?: Record<string, { value: unknown }> } | undefined)?.uniforms?.['sunDiskSize']?.value;
  /** Whether the graphics can draw a court's surroundings from a place in it (a reflection volume's). */
  let mirrors = true;
  /** The renderer's shadow maps, as the graphics made last have them. */
  let shadowMaps: { enabled: boolean, type: number, autoUpdate: boolean, needsUpdate: boolean } | null = null;
  /**
   * Graphics whose renderer can draw into targets, as WebGL's can: the game's sky and display transform are built on it
   * (`fails`: it cannot). What the scene draws stays what the specs look at; the display pass's draws are kept apart.
   */
  const targets = (fails = false): FakeGraphics['graphics'] => async (THREE, canvas) => {
    const made = await graphics(THREE, canvas);
    let current: unknown = null;
    frames = [];
    skyLights = [];
    const shadowMap = { enabled: false, type: 0, autoUpdate: true, needsUpdate: false };
    shadowMaps = shadowMap;
    return {
      ...made,
      environmentOf: (lit: Object3D, view?: unknown) => {
        if (view && !mirrors) throw new Error('no cube targets');
        // What it draws: what shows of the scene, the lights aside
        const shown = lit.children.filter(child => child.visible && !(child as { isLight?: boolean }).isLight).map(child => child.name);
        const hidden: string[] = [];
        lit.traverse(part => { if (part.layers.mask === 1 << HIDDEN_LAYER) hidden.push(part.name); });
        skyLights.push({ texture: new THREE.Texture(), lit: shown, hidden, view, shadows: shadowMap.autoUpdate, disc: discOf(lit), dispose: jasmine.createSpy('dispose') });
        return skyLights[skyLights.length - 1];
      },
      renderer: {
        ...made.renderer,
        getRenderTarget: () => current,
        setRenderTarget: (target: unknown) => {
          if (fails && target) throw new Error('no float targets');
          current = target;
        },
        getDrawingBufferSize: <T extends { set(x: number, y: number): T }>(size: T) => size.set(800, 450),
        shadowMap,
        render: (drawn: Object3D, camera: Camera) => {
          if (drawn.name === 'game-display') {
            const last = frames.at(-1);
            if (last) last.display = current;
            return;
          }
          if (drawn instanceof THREE.Scene && drawn.children.length > 1) frames.push({ scene: current, display: undefined });
          made.renderer.render(drawn, camera);
        },
      },
    };
  };
  /** The level's dws, map lighting and the game's grade table, as the render service writes them beside the probe. */
  const gameSkyEnvironment = {
    ...probe,
    dws: { atmosphere: { sunDiskSize: 1.5, aerosolDensity: 10000, rayleighScale: 22 } },
    mapLighting: { sunDirection: { yaw: 210, pitch: 35 } },
    display: testDisplay(),
  };
  const gameSkyOf = () => draw(0).scene.getObjectByName('game-sky');

  it('draws the game\'s own sky on a desktop when the court\'s file has the level\'s dws, the sun light turned to its sun', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());

    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    expect(gameSkyOf()).toBeDefined();
    expect(draw(0).scene.background).toBeNull();
    // The game's sun for the map's yaw 210 and pitch 35 is 55 degrees up: above the court
    const sun = sunOf();
    expect(sun.position.y).toBeGreaterThan(0);
    // It casts the game's shadows in cascades over the view: so many shadowed lights the sun's way, in its color and
    // strength, the sun itself standing in for them; from the court's solid pieces onto all of them
    const drawn = draw(0).scene;
    const cascades: { castShadow: boolean, intensity: number, color: { r: number }, shadow: { bias: number, mapSize: { x: number }, camera: OrthographicCamera } }[] = [];
    drawn.traverse(o => { if ((o as { isDirectionalLight?: boolean }).isDirectionalLight && o.parent?.type === 'Scene') cascades.push(o as never); });
    expect(cascades).toHaveSize(SHADOW_CASCADES);
    expect(cascades.every(l => l.shadow.camera.layers.isEnabled(HIDDEN_LAYER))).withContext('a piece hidden from the camera keeps its shadow').toBeTrue();
    expect(cascades.every(l => l.castShadow && l.shadow.mapSize.x === SHADOW_MAP_SIZE && l.intensity === sun.intensity && l.color.r === sun.color.r)).toBeTrue();
    // A caster shades from as many of its map's texels away in each, not from one length that only the farthest needs
    for (const { shadow } of cascades) expect(-shadow.bias * (shadow.camera.far - shadow.camera.near) / texelOf(shadow)).toBeCloseTo(SHADOW_BIAS_TEXELS, 9);
    expect((sun as unknown as { visible: boolean }).visible).toBeFalse();
    const meshes: Mesh[] = [];
    named('real-court').traverse(o => { if ((o as Mesh).isMesh) meshes.push(o as Mesh); });
    expect(meshes.length).toBeGreaterThan(0);
    expect(meshes.every(m => m.castShadow && m.receiveShadow)).toBeTrue();
    const material = meshes[0].material as { defines?: Record<string, unknown> };
    expect(material.defines?.['USE_CSM']).toBe(1);
    // Gone with the game's sky
    expect(await scene.court(triangle)).toBeTrue();
    const after: unknown[] = [];
    draw(0).scene.traverse(o => { if ((o as { isDirectionalLight?: boolean }).isDirectionalLight && o.parent?.type === 'Scene') after.push(o); });
    expect(after).toEqual([]);
    scene.dispose();
  });

  it('casts the sun\'s shadows with the shadow meshes of the court\'s file, or with its pieces when they cannot be read', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const base64 = (values: Uint16Array | Float32Array) => btoa(String.fromCodePoint(...new Uint8Array(values.buffer)));
    const mesh = {
      positions: base64(new Uint16Array([0, 0, 0, 65535, 0, 0, 0, 65535, 0])), indices: base64(new Uint16Array([0, 1, 2])), min: [0, 0, 0], max: [1, 1, 0],
      at: base64(new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0])),
    };
    for (const [at, casts, warnings] of [[mesh.at, ['shadow mesh'], 0], ['', ['seen'], 1]] as const) {
      const gltf = JSON.parse(atob(withEnvironment({ ...gameSkyEnvironment, shadowMeshes: [{ ...mesh, at }] }).split(',')[1]));
      gltf.meshes[0].extras = { shadowMesh: true };
      const warned = log();
      const scene = await createReplayScene(sized(), replay, null, colors, none, warned, targets());

      expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

      const casting: string[] = [];
      named('real-court').traverse(part => { if ((part as Mesh).isMesh && part.castShadow) casting.push(part.name === 'shadow mesh' ? part.name : 'seen'); });
      expect(casting).toEqual([...casts]);
      const said = warned.warn.calls.allArgs().filter(([text]) => String(text).includes('shadow meshes'));
      expect(said).toHaveSize(warnings);
      scene.dispose();
    }
  });

  /** The triangle wearing a baked material that glows 13 times its picture (KHR_materials_emissive_strength), as the render service writes a floor line. */
  const glowing = (environment?: unknown): string => {
    const gltf = JSON.parse(atob((environment ? withEnvironment(environment) : triangle).split(',')[1]));
    gltf.extensionsUsed = [...(gltf.extensionsUsed ?? []), 'KHR_materials_emissive_strength'];
    gltf.materials = [{ emissiveFactor: [1, 1, 1], extensions: { KHR_materials_emissive_strength: { emissiveStrength: 13 } } }];
    gltf.meshes[0].primitives[0].material = 0;
    return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
  };
  const glowOf = (): number => {
    const strengths: number[] = [];
    named('real-court').traverse(o => { if ((o as Mesh).isMesh) strengths.push(((o as Mesh).material as unknown as { emissiveIntensity: number }).emissiveIntensity); });
    return Math.max(...strengths);
  };

  it('draws the court\'s glow at the game\'s emissive amounts through the game\'s display, and holds it to its own color without it', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());

    expect(await scene.court(glowing(gameSkyEnvironment))).toBeTrue();
    expect(glowOf()).toBe(13);

    // A court file without the game's grade table is lit by the room's own lights
    expect(await scene.court(glowing())).toBeTrue();
    expect(glowOf()).toBe(1);
    scene.dispose();
  });

  it('holds the court\'s glow to its own color on a phone that cannot carry the game\'s display', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(400);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());

    expect(await scene.court(glowing(gameSkyEnvironment))).toBeTrue();

    expect(glowOf()).toBe(1);
    scene.dispose();
  });

  it('centers the sun\'s shadows on the court where it stands, not where the map file has it (its floor high above the file\'s 0)', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
    expect(replay.floor).not.toBe(0);

    const sun = sunOf() as unknown as DirectionalLight;
    const target = sun.target.getWorldPosition(sun.target.position.clone());
    const from = sun.getWorldPosition(sun.position.clone());

    // The court's middle at the floor's height (0 in the scene): what the shadow camera is centered on
    const { minX, minY, maxX, maxY } = replay.bounds;
    expect(target.x).toBeCloseTo((minX + maxX) / 2 * metersPerFoot, 3);
    expect(target.y).toBeCloseTo(0, 3);
    expect(target.z).toBeCloseTo(-(minY + maxY) / 2 * metersPerFoot, 3);
    expect(from.y).toBeGreaterThan(0);
    scene.dispose();
  });

  /** A phone whose graphics can draw the game's light (32-bit float pictures), or as `has` says. */
  const phoneTargets = (has: readonly string[] = ['EXT_color_buffer_float']): FakeGraphics['graphics'] => async (THREE, canvas) => {
    const made = await targets()(THREE, canvas);
    (made.renderer as unknown as { extensions: unknown }).extensions = { has: (name: string) => has.includes(name) };
    return made;
  };

  it('lights the court as the game does on a phone too: its display, sky and glow, and the sun\'s shadows in one map drawn once', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(390);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), phoneTargets());

    expect(await scene.court(glowing(gameSkyEnvironment))).toBeTrue();

    // Not while it was being made, with nothing of the court in the scene yet
    expect(shadowMaps?.needsUpdate).toBeFalse();
    draw(0);
    expect(shadowMaps?.needsUpdate).withContext('drawn with the court\'s first frame').toBeTrue();
    shadowMaps!.needsUpdate = false;
    draw(0);
    expect(shadowMaps?.needsUpdate).withContext('and no other').toBeFalse();
    expect(gameSkyOf()).toBeDefined();
    expect(glowOf()).toBe(13);
    expect(frames.at(-1)?.scene).withContext('the frame is drawn into the display\'s picture').not.toBeNull();
    const suns: DirectionalLight[] = [];
    draw(0).scene.traverse(o => { if ((o as { isDirectionalLight?: boolean }).isDirectionalLight && o.visible) suns.push(o as DirectionalLight); });
    expect(suns.map(l => [l.castShadow, l.shadow.mapSize.x])).toEqual([[true, SHADOW_MAP_SIZE]]);
    expect([shadowMaps?.enabled, shadowMaps?.autoUpdate]).toEqual([true, false]);
    const meshes: Mesh[] = [];
    named('real-court').traverse(o => { if ((o as Mesh).isMesh) meshes.push(o as Mesh); });
    expect(meshes.every(m => m.castShadow && m.receiveShadow)).toBeTrue();
    // A Spartan who comes later is lit so too
    expect(await scene.spartan(0, triangle)).toBeTrue();
    // (and casts nothing: the map would keep the shadow where they were)
    named('player-0').traverse(o => expect(o.castShadow).toBeFalse());
    const worn: string[] = [];
    named('player-0').traverse(o => { if ((o as Mesh).isMesh && ((o as Mesh).material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) worn.push(((o as Mesh).material as Material).customProgramCacheKey()); });
    expect(worn.some(key => key.includes('game-diffuse'))).toBeTrue();

    scene.plainCourt();
    expect(gameSkyOf()).toBeUndefined();
    expect(shadowMaps?.autoUpdate).toBeTrue();
    scene.dispose();
  });

  for (const { why, has, memory } of [{ why: 'whose graphics cannot draw into 32-bit floats', has: ['EXT_color_buffer_half_float'], memory: undefined }, { why: 'with 2 GB of memory', has: ['EXT_color_buffer_float'], memory: 2 }])
    it(`keeps the court's own light on a phone ${why}`, async () => {
      spyOnProperty(window, 'innerWidth').and.returnValue(390);
      const own = Object.getOwnPropertyDescriptor(navigator, 'deviceMemory');
      Object.defineProperty(navigator, 'deviceMemory', { value: memory, configurable: true });
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), phoneTargets(has));

      expect(await scene.court(glowing(gameSkyEnvironment))).toBeTrue();

      expect(gameSkyOf()).toBeUndefined();
      expect(glowOf()).toBe(1);
      expect(sunOf()).toBeDefined();
      scene.dispose();
      if (own) Object.defineProperty(navigator, 'deviceMemory', own);
      else delete (navigator as { deviceMemory?: number }).deviceMemory;
    });

  for (const { screen, width, has, shown } of [
    { screen: 'a phone in the game\'s light', width: 390, has: ['EXT_color_buffer_float'], shown: 'lightBeam' },
    { screen: 'a phone in the plain look', width: 390, has: [], shown: undefined },
    { screen: 'a desktop', width: 1600, has: null, shown: 'lightBeam' },
  ]) it(`draws the light bridges on ${screen} ${shown ? 'as the game does' : 'in their flat color'}`, async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(width);
    const gltf = JSON.parse(atob(texturedTriangle(64).split(',')[1]));
    gltf.scenes[0].extras = { environment: gameSkyEnvironment };
    gltf.extensionsUsed = ['PLAYGRIFBALL_hard_light'];
    gltf.materials[0].extensions = { PLAYGRIFBALL_hard_light: { shader: 'lightBeam', texCoord: 0, texCoord1: 0, scaleTexCoord: 0, values: {}, textures: { diffuse1: 0, diffuse2: 0, mask: 0, alpha: 0, uvd: 0 } } };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), has ? phoneTargets(has) : targets());

    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    const looks: unknown[] = [];
    named('real-court').traverse(o => { if ((o as Mesh).isMesh) looks.push(((o as Mesh).material as Material).userData['hardLight']); });
    expect(looks).toContain(shown);
    scene.dispose();
  });

  /** The uniforms of the reflection volume, as the court's first standard material's shader takes them. */
  const volumeOf = (court: Object3D) => {
    let found: Record<string, { value: unknown }> | null = null;
    court.traverse(part => {
      const material = (part as Mesh).material as Material | undefined;
      if (found || !material || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) return;
      const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: `#include <${VOLUME_CHUNK}>`, vertexShader: '' };
      material.onBeforeCompile(shader as never, null as never);
      found = shader.uniforms;
    });
    return found as Record<string, { value: unknown }> | null;
  };
  const slab = { position: [1, 2, 3], min: [-10, 1, -10], max: [10, 4, 10] };

  it('mirrors the reflection volume\'s cubemap outside its box too on a phone, not the level\'s sky; a desktop keeps that sky there', async () => {
    const width = spyOnProperty(window, 'innerWidth').and.returnValue(390);
    mirrors = true;
    for (const [side, everywhere] of [[390, 1], [1600, 0]]) {
      width.and.returnValue(side);
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), side < 700 ? phoneTargets() : targets());
      expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }))).toBeTrue();

      expect(volumeOf(named('real-court'))?.['gameVolumeAll'].value).toBe(everywhere);
      scene.dispose();
    }
  });

  it('draws the reflection volume\'s cubemap a step a frame, the scene as it was after each, and mirrors it once it is whole', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    let left = 3;
    const seen: [string[], boolean | undefined][] = [];
    const stepping: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await targets()(THREE, canvas), { environmentOf } = made as unknown as { environmentOf(lit: Object3D, view?: unknown): { texture: Texture, dispose(): void } };
      return { ...made, environmentOf: (lit: Object3D, view?: unknown) => {
        const given = environmentOf(lit, view);
        return view ? { ...given, step: () => {
          seen.push([lit.children.filter(child => child.visible && !(child as { isLight?: boolean }).isLight).map(child => child.name), shadowMaps?.autoUpdate]);
          return --left > 0;
        } } : given;
      } };
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), stepping);
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }))).toBeTrue();
    const court = draw(0).scene.getObjectByName('real-court')!, uniforms = volumeOf(court)!, showing = court.parent!.children.map(child => child.visible);
    const frames: [number, unknown][] = [];

    for (let frame = 0; frame < 8 && left > 0; frame++) {
      draw();
      frames.push([left, uniforms['gameVolumeOn'].value]);
      expect(court.parent!.children.map(child => child.visible)).toEqual(showing);
      expect(shadowMaps?.autoUpdate).toBeTrue();
    }

    expect(frames.filter(([more]) => more < 3)).toEqual([[2, 0], [1, 0], [0, 1]]);
    expect(seen).toEqual(new Array(3).fill([['game-sky', 'real-court'], false]));
    draw();
    expect(seen).toHaveSize(3);
    scene.dispose();
  });

  it('mirrors the map\'s reflection volume where the court lies in its box: its cubemap drawn once from the volume\'s place after the court was drawn, the sky kept for the rest', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const room = draw(0).scene.environment;
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }))).toBeTrue();
    const court = draw(0).scene.getObjectByName('real-court')!;
    const uniforms = volumeOf(court)!;
    expect(uniforms['gameVolumeOn'].value).toBe(0);

    // Nothing drawn while the court has not been drawn VOLUME_AFTER_FRAMES times
    for (let frame = 0; frame < VOLUME_AFTER_FRAMES - 2; frame++) draw();
    const showing = draw(0).scene.children.map(child => child.visible);
    expect(skyLights).toHaveSize(1);
    const drawn = draw();

    // Then the court and its sky, without what moves, from the volume's place in the scene, as far as the camera sees
    expect(skyLights).toHaveSize(2);
    expect(skyLights[1].lit).toEqual(['game-sky', 'real-court']);
    expect(skyLights[1].view).toEqual({ position: [1, 2 + court.position.y, 3], near: drawn.camera.near, far: drawn.camera.far, drawnBy: jasmine.any(Function) as never });
    // The sun's shadow maps are not drawn again for it, and are for the frames after
    expect(skyLights[1].shadows).toBeFalse();
    expect(shadowMaps?.autoUpdate).toBeTrue();
    // The sky in it has its sun
    expect(skyLights[1].disc).toBe(1.5);
    // The scene's own surroundings stay the sky: the volume's cubemap is read by the materials, with its box in the scene's axes
    expect(drawn.scene.environment).toBe(skyLights[0].texture);
    expect(uniforms['gameVolumeMap'].value).toBe(skyLights[1].texture);
    expect(uniforms['gameVolumeOn'].value).toBe(1);
    expect((uniforms['gameVolumeMin'].value as Vector3).toArray()).toEqual([-10, 1 + court.position.y, -10]);
    expect((uniforms['gameVolumeMax'].value as Vector3).toArray()).toEqual([10, 4 + court.position.y, 10]);
    expect((uniforms['gameVolumeAt'].value as Vector3).toArray()).toEqual([1, 2 + court.position.y, 3]);
    // What moves shows again
    expect(drawn.scene.children.map(child => child.visible)).toEqual(showing);
    // Once: the frames after draw none
    draw();
    draw();
    expect(skyLights).toHaveSize(2);

    // Another court: the cubemap is freed and no longer read
    expect(await scene.court(triangle)).toBeTrue();
    expect(skyLights.map(light => light.dispose.calls.count())).toEqual([1, 1]);
    expect(uniforms['gameVolumeOn'].value).toBe(0);
    expect(uniforms['gameVolumeMap'].value).toBeNull();
    expect(draw(0).scene.environment).toBe(room);
    scene.dispose();
  });

  it('lights the court by the visitor\'s own light, the next court too, its cubemap drawn again once the light is left alone', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const file = withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] });
    expect(await scene.court(file)).toBeTrue();
    for (let frame = 0; frame <= VOLUME_AFTER_FRAMES; frame++) draw();
    expect(skyLights).toHaveSize(2);
    const height = () => { const { x, y, z } = sunOf().position; return y / Math.hypot(x, y, z); };
    const [game, bright] = [height(), sunOf().intensity];

    scene.light({ ...ownLights.sunset, sun: 0.5 });
    expect(height()).toBeLessThan(game - 0.2);
    expect(sunOf().intensity).toBeCloseTo(bright / 2, 6);
    for (let frame = 0; frame < 10; frame++) draw();
    expect(skyLights).toHaveSize(2);
    for (let frame = 0; frame < 15; frame++) draw();
    expect(skyLights).toHaveSize(3);
    expect([skyLights[1].dispose.calls.count(), skyLights[2].dispose.calls.count()]).toEqual([1, 0]);

    expect(await scene.court(file)).toBeTrue();
    expect(sunOf().intensity).toBeCloseTo(bright / 2, 6);
    scene.light(null);
    expect(height()).toBeCloseTo(game, 6);
    expect(sunOf().intensity).toBeCloseTo(bright, 6);
    // A court without the game's sky keeps its own light
    expect(await scene.court(triangle)).toBeTrue();
    scene.light(ownLights.night);
    expect(sunOf().intensity).toBeCloseTo(0.9, 6);
    scene.dispose();
  });

  it('leaves the map out of the picture when asked, and draws it again after', async () => {
    let drawn: string[] = [];
    const listing: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await graphics(THREE, canvas);
      return { ...made, renderer: { ...made.renderer, render: (shown, camera) => { drawn = (shown as Object3D).children.map(child => child.name); made.renderer.render(shown, camera); } } };
    };
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.nodes[0] = { ...gltf.nodes[0], name: 'wall', translation: [0, replay.floor * metersPerFoot, 0] };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), listing);
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();
    draw();
    expect(drawn).toContain('wall');
    scene.hideMap(true);
    draw();
    expect(drawn).not.toContain('wall');
    scene.hideMap(false);
    draw();
    expect(drawn).toContain('wall');
    scene.dispose();
  });

  it('mirrors what is hidden to clear the camera\'s view: it stands there', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const gltf = JSON.parse(atob(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }).split(',')[1]));
    gltf.nodes[0] = { ...gltf.nodes[0], name: 'wall', translation: [-0.5, replay.floor * metersPerFoot, 2], scale: [1, 3, 1] };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();
    const seen = () => {
      const { scene: drawn, camera } = draw();
      return drawn.getObjectByName('wall')!.layers.test(camera.layers);
    };
    expect(seen()).toBeFalse();

    for (let frame = 0; frame < VOLUME_AFTER_FRAMES + 1; frame++) draw();

    expect(skyLights).toHaveSize(2);
    expect(skyLights[1].hidden).toEqual([]);
    // From the camera it is hidden as before
    expect(seen()).toBeFalse();
    scene.dispose();
  });

  it('mirrors the sky alone on a court whose file carries no reflection volume, and when the volume\'s cubemap cannot be drawn', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const warned = log();
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, targets());
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
    for (let frame = 0; frame < VOLUME_AFTER_FRAMES + 3; frame++) draw();
    expect(skyLights).toHaveSize(1);
    expect(volumeOf(draw(0).scene.getObjectByName('real-court')!)?.['gameVolumeOn']).toBeUndefined();

    mirrors = false;
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }))).toBeTrue();
    const showing = draw(0).scene.children.map(child => child.visible);
    for (let frame = 0; frame < VOLUME_AFTER_FRAMES + 3; frame++) draw();
    // The second court's sky light, and no cubemap
    expect(skyLights).toHaveSize(2);
    expect(volumeOf(draw(0).scene.getObjectByName('real-court')!)!['gameVolumeOn'].value).toBe(0);
    expect(draw(0).scene.children.map(child => child.visible)).toEqual(showing);
    expect(shadowMaps?.autoUpdate).toBeTrue();
    expect(warned.warn).toHaveBeenCalledWith('The court\'s reflection volume could not be drawn: it mirrors the sky alone', jasmine.any(Error));
    mirrors = true;
    scene.dispose();
  });

  // One pixel a face (top: the color's bytes, bottom: its power of two), and a gray picture for the clouds and the nebula
  const cubePicture = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAYAAAACCAIAAAD0PzoJAAAAEUlEQVR4nGP43+CAhhgaMAAAhMQTe720JPsAAAAASUVORK5CYII=';
  const grayPicture = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAADklEQVR4nGM4AQYMEAoAQa4JYQOnncMAAAAASUVORK5CYII=';
  /** The level's global cubemap, cloud shadows and nebula, as the render service writes them. */
  const skyExtras = {
    globalCubemap: { size: 1, faces: ['+x', '-x', '+y', '-y', '+z', '-z'], encoding: 'rgb / 255 * 2^(exponent - 128)', picture: cubePicture, tint: [1, 1, 1], skyVisibilityFactor: 1 },
    cloudShadows: {
      minimumStrength: 0, gradient: 0, maximumStrength: 1, contrastFactor: 1, contrastThreshold: 0.5, opacity: 1, scalar: 1, tilt: 0,
      cascades: [{ scale: 1200, rangeStart: 0, rangeEnd: 3750, offsetX: 500, offsetY: 50, picture: 'clouds' }], pictures: { clouds: grayPicture },
    },
    nebula: {
      tint: [1, 1, 1], colorIntensity: 1, emissiveColor: [0, 0, 0], emissiveIntensity: 1, skyColorPosZ: [1, 1, 1], skyIntensity: 1, primarySunColor: [1, 1, 1],
      staticTint: [1, 1, 1], staticTintIntensity: 0, nebulaIntensity: 1, picture: grayPicture,
      band: { center: [0, 0, 0], axis: [0, 0, 1], zero: [1, 0, 0], side: [0, 1, 0], uOffset: 0, rings: [[-10, 1], [50, 1]] },
    },
  };

  it('mirrors the level\'s global cubemap in place of its sky once the cubemap\'s picture has loaded, with the cloud shadows and the nebula the file carries', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const room = draw(0).scene.environment;
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, ...skyExtras }))).toBeTrue();

    // The court is there once its cubemap is, which took the place of the level's own sky
    const drawn = draw(0).scene;
    expect(drawn.getObjectByName('game-nebula')).toBeDefined();
    expect(skyLights).toHaveSize(2);
    expect(skyLights[1].lit).toEqual(['game-global-cubemap']);
    expect(drawn.environment).toBe(skyLights[1].texture);
    expect(skyLights[0].dispose).toHaveBeenCalled();
    expect(skyLights[1].dispose).not.toHaveBeenCalled();

    // Without the game's sky: the room's light back, the cubemap's picture freed, the nebula gone
    expect(await scene.court(triangle)).toBeTrue();
    expect(skyLights[1].dispose).toHaveBeenCalled();
    expect(draw(0).scene.environment).toBe(room);
    expect(draw(0).scene.getObjectByName('game-nebula')).toBeUndefined();
    scene.dispose();
  });

  /** The uniforms a court's lit material reads for what it mirrors of its surroundings (the global cubemap's sky visibility). */
  const cubeOf = (court: Object3D) => {
    let found: Record<string, { value: unknown }> | null = null;
    court.traverse(part => {
      const material = (part as Mesh).material as Material | undefined;
      if (found || !material || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) return;
      const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: 'void main() {\n#include <lights_fragment_maps>\n}', vertexShader: '' };
      material.onBeforeCompile(shader as never, null as never);
      found = shader.uniforms;
    });
    return found as Record<string, { value: unknown }> | null;
  };
  /** Until `done`, or two seconds. */
  const until = async (done: () => boolean) => {
    for (let waited = 0; !done() && waited < 100; waited++) await new Promise(resolve => setTimeout(resolve, 20));
  };

  it('keeps the map\'s reflection volume out of the global cubemap\'s sky visibility, and fogs the nebula as the stars', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const THREE = await import('three');
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, mapLighting: wholeLook.mapLighting, ...skyExtras, reflectionVolumes: [slab] }))).toBeTrue();

    const court = draw(0).scene.getObjectByName('real-court')!;
    const uniforms = cubeOf(court)!;
    // The court is there once the cubemap's picture has loaded and its surroundings picture is drawn
    expect(skyLights.some(light => light.lit[0] === 'game-global-cubemap')).toBeTrue();
    expect(uniforms['gameCubeReach'].value).toBe(GAME_SKY_REACH);
    // The volume's box, in the scene: the court stands lowered
    const box = [uniforms['gameCubeBoxMin'].value, uniforms['gameCubeBoxMax'].value] as InstanceType<typeof THREE.Vector3>[];
    [-10, -10, 10, 10].forEach((edge, i) => expect([box[0].x, box[0].z, box[1].x, box[1].z][i]).toBeCloseTo(edge, 6));
    expect(box[1].y - box[0].y).toBeCloseTo(3, 6);
    // The fog's part is in the nebula's shader, as in the stars'
    const band = draw(0).scene.getObjectByName('game-nebula') as InstanceType<typeof THREE.Mesh>;
    expect((band.material as InstanceType<typeof THREE.ShaderMaterial>).fragmentShader).toContain('starsThrough');
    scene.dispose();
  });

  it('frees the global cubemap\'s surroundings picture when the court went before its picture loaded', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const THREE = await import('three');
    const loading: { loaded?: (picture: never) => void } = {};
    spyOn(THREE.TextureLoader.prototype, 'loadAsync').and.returnValue(new Promise<never>(resolve => { loading.loaded = resolve; }));
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const room = draw(0).scene.environment;
    // The court waits for its cubemap's picture, and goes before it has come
    const first = scene.court(withEnvironment({ ...gameSkyEnvironment, ...skyExtras }));
    await until(() => loading.loaded !== undefined && skyLights.length === 1);
    expect(await scene.court(triangle)).toBeTrue();

    loading.loaded?.(new THREE.Texture() as never);
    expect(await first).toBeFalse();
    await until(() => skyLights.length === 2);

    expect(skyLights).toHaveSize(2);
    await until(() => skyLights[1].dispose.calls.count() > 0);
    expect(skyLights[1].dispose).toHaveBeenCalled();
    expect(draw(0).scene.environment).toBe(room);
    scene.dispose();
  });

  it('keeps the level\'s sky mirrored when the global cubemap cannot be drawn, or the graphics make no picture of it', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    for (const outcome of ['throws', 'none'] as const) {
      const warned = log();
      const without: FakeGraphics['graphics'] = async (THREE, canvas) => {
        const made = await targets()(THREE, canvas);
        const draws = (made as unknown as { environmentOf(lit: Object3D, view?: unknown): unknown }).environmentOf;
        return {
          ...made,
          environmentOf: (lit: Object3D, view?: unknown) => {
            if (lit.children[0]?.name !== 'game-global-cubemap') return draws(lit, view) as never;
            if (outcome === 'throws') throw new Error('no cube targets');
            return undefined as never;
          },
        };
      };
      const scene = await createReplayScene(sized(), replay, null, colors, none, warned, without);
      expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, ...skyExtras }))).toBeTrue();

      if (outcome === 'throws') await until(() => warned.warn.calls.count() > 0);
      else await new Promise(resolve => setTimeout(resolve, 200));

      expect(skyLights).toHaveSize(1);
      expect(draw(0).scene.environment).toBe(skyLights[0].texture);
      expect(skyLights[0].dispose).not.toHaveBeenCalled();
      if (outcome === 'throws') expect(warned.warn).toHaveBeenCalledWith('The level\'s global cubemap could not be drawn: the court mirrors the level\'s sky', jasmine.any(Error));
      else expect(warned.warn).not.toHaveBeenCalled();
      scene.dispose();
    }
  });

  it('draws a court whose cubemap, cloud shadows or nebula are not as the render service writes them without them', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const broken = {
      globalCubemap: { ...skyExtras.globalCubemap, encoding: 'rgbm' }, cloudShadows: { ...skyExtras.cloudShadows, cascades: 'none' },
      nebula: { ...skyExtras.nebula, band: null },
    };
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, ...broken }))).toBeTrue();

    await new Promise(resolve => setTimeout(resolve, 100));
    expect(skyLights).toHaveSize(1);
    expect(draw(0).scene.getObjectByName('game-nebula')).toBeUndefined();
    expect(cubeOf(draw(0).scene.getObjectByName('real-court')!)?.['gameCubeReach']).toBeUndefined();
    scene.dispose();
  });

  it('gives what comes into the scene after the court its reflection volume too', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const THREE = await import('three');
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }))).toBeTrue();
    const court = draw(0).scene.getObjectByName('real-court')!;
    // A lit piece that was not there when the court was lit: its shader reads no volume yet
    const late = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshStandardMaterial());
    draw(0).scene.add(late);
    expect(volumeOf(late)!['gameVolumeOn']).toBeUndefined();

    // Within sixty drawn frames it joins: the same uniforms as the court's pieces, so the one cubemap shows on both
    for (let frames = 0; frames < 60; frames++) draw();
    expect(volumeOf(late)!['gameVolumeOn']).toBe(volumeOf(court)!['gameVolumeOn']);
    expect(volumeOf(late)!['gameVolumeMap']).toBe(volumeOf(court)!['gameVolumeMap']);
    scene.dispose();
  });

  it('keeps the room\'s reflections, and mirrors no volume, when the graphics cannot draw surroundings', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const plain: FakeGraphics['graphics'] = async (three, canvas) => ({ ...await targets()(three, canvas), environmentOf: undefined });
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), plain);
    const room = draw(0).scene.environment;

    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, reflectionVolumes: [slab] }))).toBeTrue();

    // The game's sky is drawn and back in the scene; no picture of it was made, so the reflections stay the room's
    expect(gameSkyOf()).toBeDefined();
    expect(skyLights).toEqual([]);
    expect(draw(0).scene.environment).toBe(room);
    expect(draw(0).scene.environmentIntensity).toBe(GAME_SKY_REFLECTION);
    // And the file's reflection volume is left alone: no cubemap to draw it with
    for (let frame = 0; frame < VOLUME_AFTER_FRAMES + 3; frame++) draw();
    expect(skyLights).toEqual([]);
    expect(volumeOf(draw(0).scene.getObjectByName('real-court')!)?.['gameVolumeOn']).toBeUndefined();
    scene.dispose();
  });

  it('lights the court as the game does behind its sky: the sky\'s picture for the reflections, no white hemisphere, the map\'s sun in the game\'s units; the room\'s light back without it', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const room = draw(0).scene.environment;
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    const drawn = draw(0).scene;
    expect(skyLights).toHaveSize(1);
    expect(skyLights[0].lit).toEqual(['game-sky']);
    expect(drawn.environment).toBe(skyLights[0].texture);
    expect(drawn.environmentIntensity).toBe(GAME_SKY_REFLECTION);
    expect(gameSkyOf()).toBeDefined(); // back in the scene once it lit the sky light
    const sun = sunOf();
    // The file's sun in the game's units (no dws sun: white x 5), as a three.js light pi times it
    expect([sun.color.r, sun.color.g, sun.color.b]).toEqual([5, 5, 5]);
    expect(sun.intensity).toBe(GAME_LIGHT_SCALE);
    expect(GAME_LIGHT_SCALE).toBe(Math.PI);
    expect((hemisphereOf() as unknown as { intensity: number }).intensity).toBe(0);

    expect(await scene.court(triangle)).toBeTrue();
    const plain = draw(0).scene;
    expect(skyLights[0].dispose).toHaveBeenCalled();
    expect(plain.environment).toBe(room);
    expect(plain.environmentIntensity).toBe(1);
    expect((hemisphereOf() as unknown as { intensity: number }).intensity).toBe(HEMISPHERE_INTENSITY);
    scene.dispose();
  });

  it('draws the frame through the game\'s display transform with its sky: into the pass\'s target, then that to the screen', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    draw(0);

    const last = frames[frames.length - 1];
    expect(last.scene).toEqual(jasmine.objectContaining({ isWebGLRenderTarget: true, width: 800, height: 450 }));
    expect(last.display).toBeNull();
    // A court without them is drawn straight to the screen again
    expect(await scene.court(triangle)).toBeTrue();
    draw(0);
    expect(frames[frames.length - 1]).toEqual({ scene: null, display: undefined });
    scene.dispose();
  });

  it('draws the court smaller where the graphics card cannot keep up, the names still on the canvas itself, and not while it is sought through', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const query = {}, tags: unknown[] = [];
    const gl = {
      getExtension: () => ({}), createQuery: () => query, beginQuery: () => undefined, endQuery: () => undefined, deleteQuery: jasmine.createSpy('deleteQuery'),
      QUERY_RESULT_AVAILABLE: 1, QUERY_RESULT: 2, getParameter: () => false, getQueryParameter: (_: object, what: number) => (what === 1 ? true : 33e6),
    };
    let shownOn: { name: string, width: number | null }[] = [];
    const slow: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await targets()(THREE, canvas);
      const renderer = made.renderer as typeof made.renderer & { getRenderTarget(): { width: number } | null };
      return { ...made, renderer: {
        ...renderer, extensions: { has: () => true }, getContext: () => gl,
        render: (drawn: Object3D, camera: Camera) => {
          shownOn.push({ name: drawn.name, width: renderer.getRenderTarget()?.width ?? null });
          if (drawn.name === 'name-tag') tags.push(renderer.getRenderTarget());
          if (!['game-bloom', 'game-temporal', 'name-tag'].includes(drawn.name)) renderer.render(drawn, camera);
        },
      } };
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), slow);
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
    /** The widths the frame is smoothed at over `seconds` of 25 frames each, the film going on by `step` ticks a frame. */
    const play = (seconds: number, step: number) => {
      const widths = new Set<number | null>();
      for (let i = 0; i < seconds * 25; i++) {
        shownOn = [];
        scene.show(momentsAt(replay, 1200 + (i % 2) * step), null, 1200 + (i % 2) * step);
        draw(40);
        for (const { name, width } of shownOn) if (name === 'game-temporal') widths.add(width);
      }
      return [...widths];
    };

    expect(play(10, 70)).toEqual([800]);
    // Nor while a file of it is still coming
    const coming = scene.ballModel(triangle);
    expect(play(10, 1)).toEqual([800]);
    await coming;
    expect(play(10, 1)).toEqual([800, 680]);
    expect(tags.length).toBeGreaterThan(0);
    expect(tags.every(target => target === null)).toBeTrue();
    scene.dispose();
    expect(gl.deleteQuery).toHaveBeenCalledOnceWith(query);
  });

  it('smooths the court\'s frames over time where the renderer can keep them, the names drawn over the finished picture', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const passes: string[] = [];
    let looked: PerspectiveCamera | null = null;
    const smooth: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await targets()(THREE, canvas);
      return { ...made, renderer: {
        ...made.renderer, extensions: { has: () => true },
        render: (drawn: Object3D, camera: Camera) => {
          passes.push(drawn.name);
          if (drawn.name === 'name-tag') looked = camera as PerspectiveCamera;
          if (!['game-bloom', 'game-temporal', 'name-tag'].includes(drawn.name)) made.renderer.render(drawn, camera);
        },
      } };
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), smooth);
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
    scene.show(momentsAt(replay, 1200), null);

    passes.length = 0;
    draw(0);

    const shown = passes.filter(name => ['game-display', 'game-temporal', 'name-tag'].includes(name));
    // Graded, smoothed, shown, then the names of who is alive
    expect(shown.slice(0, 3)).toEqual(['game-display', 'game-temporal', 'game-display']);
    expect(shown.slice(3)).toEqual(momentsAt(replay, 1200).map(() => 'name-tag'));
    // Bo is dead at tick 1300: no name for who is not there
    scene.show(momentsAt(replay, 1300), null);
    passes.length = 0;
    draw(0);
    expect(passes.filter(name => name === 'name-tag')).toHaveSize(momentsAt(replay, 1300).length);
    expect(momentsAt(replay, 1300).length).toBeLessThan(replay.players.length);
    // Straight again: only the frame is drawn a part of a pixel aside
    expect(looked!.projectionMatrix.elements.slice(8, 10)).toEqual([0, 0]);
    const tag = stage.scene.getObjectByName('name-tag')!;
    expect(tag.layers.mask).not.toBe(1);
    // A court without the game's display: the names are the scene's own again
    expect(await scene.court(triangle)).toBeTrue();
    passes.length = 0;
    draw(0);
    expect(passes).not.toContain('game-temporal');
    expect(tag.layers.mask).toBe(1);
    scene.dispose();
  });

  /** Graphics that can make shaders ahead, whose card is done with them when the spec says so: what was drawn, and asked to be made, for which target. */
  const compiling = () => {
    const said = { drawn: [] as { name: string, target: unknown }[], made: [] as { name: string, target: unknown }[], done: false, program: undefined as object | undefined };
    const ahead: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await targets()(THREE, canvas), renderer = made.renderer as typeof made.renderer & { getRenderTarget(): unknown };
      return { ...made, renderer: {
        ...renderer, extensions: { has: () => true },
        render: (drawn: Object3D, camera: Camera) => {
          said.drawn.push({ name: drawn.name, target: renderer.getRenderTarget() });
          if (!['game-bloom', 'game-temporal', 'name-tag'].includes(drawn.name)) renderer.render(drawn, camera);
        },
        // Asked part by part or at once, it is one model's
        compile: (part: Object3D) => {
          let root = part;
          while (root.parent && !(root.parent as Scene).isScene) root = root.parent;
          const target = renderer.getRenderTarget(), last = said.made.at(-1);
          if (last?.name !== root.name || last.target !== target) said.made.push({ name: root.name, target });
        }, initTexture: () => undefined, properties: { get: () => ({ currentProgram: said.program }) },
        getContext: () => ({
          SIGNALED: 1,
          fenceSync: () => ({}), flush: () => undefined, deleteSync: () => undefined, getSyncParameter: () => (said.done ? 1 : 0),
        }),
      } };
    };
    return { said, ahead };
  };

  /** The same with a card that can copy between pictures, for the Spartans to be joined; `refuse` has it throw at the joined ones' shaders. */
  const joining = (refuse = false) => {
    const { said, ahead } = compiling();
    const copying: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await ahead(THREE, canvas), renderer = made.renderer as unknown as { getContext(): object, compile(root: Object3D): void };
      const compile = (root: Object3D) => {
        if (refuse && (root.name === 'crowd' || root.parent?.name === 'crowd')) throw new Error('no shaders');
        renderer.compile(root);
      };
      return { ...made, renderer: { ...renderer, compile, copyTextureToTexture: () => undefined, getContext: () => ({ ...renderer.getContext(), getParameter: () => 256 }) } as unknown as typeof made.renderer };
    };
    return { said, copying };
  };

  it('goes on drawing each Spartan by itself while the shaders of the joined ones are made', async () => {
    const { said, copying } = joining();
    said.done = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), copying);
    scene.show(momentsAt(replay, 1000), null);
    expect(await scene.spartan(0, solidTriangle())).toBeTrue();
    // The card is at the joined ones' for as long as the spec says
    said.done = false;
    await until(() => said.made.some(({ name }) => name === 'crowd'));
    said.drawn.length = 0;

    draw();

    expect(said.drawn).not.toEqual([]);
    expect(named('player-0').getObjectByName('team-glow')).toBeDefined();
    expect(stage.scene.getObjectByName('crowd')).toBeUndefined();
    said.done = true;
    await until(() => !!draw(0).scene.getObjectByName('crowd'));
    expect(named('player-0').getObjectByName('team-glow')).toBeUndefined();
    scene.dispose();
  });

  it('goes on drawing while an arriving Spartan\'s shaders are made: the plain figure in its place, then the older model', async () => {
    const { said, ahead } = compiling();
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), ahead);
    scene.show(momentsAt(replay, 1000), null);
    const drawnAgain = () => { said.drawn.length = 0; draw(); return said.drawn.length > 0; };
    const modelOf = () => named('player-0').getObjectByName('team-glow');
    for (const before of [false, true]) {
      said.done = false;
      said.made.length = 0;
      const older = modelOf(), coming = scene.spartan(0, triangle);
      await until(() => said.made.length > 0);

      expect(drawnAgain()).withContext(before ? 'the older model' : 'the figure').toBeTrue();
      expect(named('player-0').getObjectByName('figure')!.visible).toBe(!before);
      expect(modelOf()).toBe(older);

      said.done = true;
      expect(await coming).toBeTrue();
      expect(modelOf()).not.toBe(older);
    }
    expect(named('player-0').getObjectByName('figure')!.visible).toBeFalse();
    scene.dispose();
  });

  it('leaves off joining the Spartans when another comes meanwhile, and begins again after', async () => {
    const { said, copying } = joining();
    said.done = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), copying);
    scene.show(momentsAt(replay, 1000), null);
    await scene.spartan(0, solidTriangle());
    said.done = false;
    await until(() => said.made.some(({ name }) => name === 'crowd'));
    const coming = scene.spartan(1, solidTriangle());
    said.done = true;

    expect(await coming).toBeTrue();
    expect([0, 1].map(id => !!named(`player-${id}`).getObjectByName('team-glow'))).toEqual([true, true]);
    await until(() => !!draw(0).scene.getObjectByName('crowd'));
    expect([0, 1].map(id => !!named(`player-${id}`).getObjectByName('team-glow'))).toEqual([false, false]);
    expect(said.made.filter(({ name }) => name === 'crowd')).toHaveSize(2);
    scene.dispose();
  });

  it('draws each Spartan by itself when they cannot be joined, and says so', async () => {
    const { said, copying } = joining(true), warned = log();
    said.done = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, copying);
    scene.show(momentsAt(replay, 1000), null);
    await scene.spartan(0, solidTriangle());
    await until(() => warned.warn.calls.count() > 0);
    expect(warned.warn).toHaveBeenCalledOnceWith('The Spartans could not be drawn together: each is by itself', { error: 'Error: no shaders' });
    expect(named('player-0').getObjectByName('team-glow')).toBeDefined();
    expect(draw().scene.getObjectByName('crowd')).toBeUndefined();
    scene.dispose();
  });

  it('makes the court\'s shaders before it is drawn: the plain court plays on meanwhile, and nothing of the rehearsal reaches the canvas', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const { said, ahead } = compiling();
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), ahead);
    draw();
    said.drawn.length = 0;

    const coming = scene.court(withEnvironment(gameSkyEnvironment));
    await until(() => said.made.length > 0);

    // The passes over the whole picture drawn once, out of sight, and the last one made for the canvas
    expect(said.drawn.map(({ name }) => name)).toEqual(jasmine.arrayContaining(['game-display', 'game-temporal']));
    expect(said.drawn.filter(({ target }) => target === null)).toEqual([]);
    expect(said.made[0]).toEqual({ name: 'game-display', target: null });
    said.drawn.length = 0;
    draw();
    expect(said.drawn).withContext('while they are made: the scene, straight on the canvas').toEqual([{ name: '', target: null }]);

    said.done = true;
    expect(await coming).toBeTrue();
    // The scene's own for the display pass's target, which they are drawn into
    const own = said.made.slice(1);
    expect(own.map(({ name }) => name)).toContain('real-court');
    for (const { target } of own) expect(target).toEqual(jasmine.objectContaining({ isWebGLRenderTarget: true, width: 800, height: 450 }));
    draw();
    expect(said.drawn[said.drawn.length - 1]).toEqual({ name: 'game-display', target: null });

    // Another in its place: there is no plain court to play on, and its last picture stands
    said.done = false;
    said.made.length = 0;
    const other = scene.court(triangle);
    await until(() => said.made.length > 0);
    said.drawn.length = 0;
    draw();
    expect(said.drawn).toEqual([]);
    said.done = true;
    expect(await other).toBeTrue();
    scene.dispose();
  });

  /** What each drawing of the scene itself had in it: the pieces that show, by name, and what they are lit by. */
  const watched = (made: FakeGraphics['graphics']) => {
    const pictures: { shown: string[], white: number | undefined, shadows: boolean, environment: unknown }[] = [];
    const watching: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const drawing = await made(THREE, canvas), { render } = drawing.renderer;
      return { ...drawing, renderer: { ...drawing.renderer, render: (drawn: Object3D, camera: Camera) => {
        const shown: string[] = [];
        drawn.traverseVisible(part => { if ((part as Mesh).isMesh || (part as { isSprite?: boolean }).isSprite) shown.push(part.name); });
        if (drawn instanceof THREE.Scene && drawn.name === '') pictures.push({
          shown,
          white: (drawn.children.find(child => (child as { isHemisphereLight?: boolean }).isHemisphereLight) as { intensity?: number } | undefined)?.intensity,
          shadows: !!shadowMaps?.enabled, environment: drawn.environment,
        });
        render(drawn as Parameters<typeof render>[0], camera);
      } } };
    };
    return { pictures, watching };
  };

  it('plays the match on the plain court, in its own light, for as long as the full one is made, and changes in one frame', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const { said, ahead } = compiling(), { pictures, watching } = watched(ahead);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), watching);
    scene.show(momentsAt(replay, 1000), null);
    draw();
    const plain = pictures.at(-1)!, carrier = named('player-0').getObjectByName('carrier')!;
    expect(plain).toEqual(jasmine.objectContaining({ white: HEMISPHERE_INTENSITY, shadows: false }));
    expect(plain.shown).toEqual(jasmine.arrayContaining(['figure', 'carrier', 'name-tag', 'ball-sphere']));

    const coming = scene.court(withEnvironment(gameSkyEnvironment));
    await until(() => said.made.length > 0);
    // The match goes on, whichever camera it is watched by
    scene.look('third', 0);
    scene.show(momentsAt(replay, 1200), null);
    const before = draw().camera.position.clone();
    scene.flight(new ReplayFlight());
    scene.look('free', null);
    draw();
    scene.look('orbit', null);
    scene.show(momentsAt(replay, 1000), null);
    draw();
    expect(pictures.at(-1)).toEqual(plain);
    expect(draw().camera.position.distanceTo(before)).toBeGreaterThan(1);
    expect(carrier.position.y).withContext('on the plain floor').toBeCloseTo(0.04, 6);

    said.done = true;
    expect(await coming).toBeTrue();
    pictures.length = 0;
    draw();
    expect(named('plain-court').visible).toBeFalse();
    expect(shadowMaps!.enabled).toBeTrue();
    expect(pictures.map(({ white }) => white).filter(white => white === HEMISPHERE_INTENSITY)).toEqual([]);
    expect(carrier.position.y).withContext('on the full court\'s').toBeGreaterThan(0.04);
    scene.dispose();
  });

  it('draws the watched player\'s arms on the plain court too while the full one is made', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const file = sampleReplayFile();
    file.lives[0] = { player: 0, t: [600, 1200], x: [0, 0], y: [0, 0], yaw: [0, 0] };
    file.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }];
    const standing = readReplay(file), { said, ahead } = compiling();
    said.done = true;
    const scene = await createReplayScene(sized(), standing, null, colors, none, log(), ahead);
    expect(await scene.arms(0, testArms())).toBeTrue();
    expect(await scene.firstPersonAnimations('hammer', testFirstPersonClips())).toBeTrue();
    scene.look('first', 0);
    scene.show(momentsAt(standing, 800), null);
    said.done = false;
    said.made.length = 0;

    const coming = scene.court(withEnvironment(gameSkyEnvironment));
    await until(() => said.made.length > 0);
    said.drawn.length = 0;
    draw();

    expect(said.drawn).toEqual([{ name: '', target: null }, { name: 'first-person', target: null }]);
    said.done = true;
    expect(await coming).toBeTrue();
    scene.dispose();
  });

  it('lets go of the court being made when the plain one is chosen, or the page left, without a word, and makes it again when asked', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const { said, ahead } = compiling(), warned = log();
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, ahead);
    // With a Spartan on it: some of what one is drawn with (the outline) had nothing joined to it before
    said.done = true;
    expect(await scene.spartan(0, triangle)).toBeTrue();
    const making = async () => {
      said.done = false;
      said.made.length = 0;
      const coming = scene.court(withEnvironment(gameSkyEnvironment));
      await until(() => said.made.length > 0);
      draw();
      return { coming };
    };
    const environment = draw().scene.environment, figure = () => (named('player-0').getObjectByName('figure') as Mesh).material as Material;
    const own = figure().customProgramCacheKey();

    const first = await making();
    expect(figure().customProgramCacheKey()).withContext('joined to the court being made').not.toBe(own);
    scene.plainCourt();
    // Those it was to have are not made: drawn with them, the picture would stand until they were
    expect(figure().customProgramCacheKey()).toBe(own);
    draw();
    expect(await first.coming).toBeFalse();
    const { scene: left } = draw();
    expect(left.getObjectByName('real-court')).toBeUndefined();
    expect(left.getObjectByName('game-sky')).toBeUndefined();
    expect(named('plain-court').visible).toBeTrue();
    expect(left.environment).toBe(environment);
    expect((hemisphereOf() as unknown as { intensity: number }).intensity).toBe(HEMISPHERE_INTENSITY);

    const again = await making();
    said.done = true;
    expect(await again.coming).toBeTrue();
    expect(named('plain-court').visible).toBeFalse();
    scene.plainCourt();

    const last = await making();
    scene.dispose();
    expect(await last.coming).toBeFalse();
    expect(warned.warn).not.toHaveBeenCalled();
  });

  it('goes on with the plain court, and says so, when the full one fails while it is made', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const THREE = await import('three');
    const { said, ahead } = compiling(), warned = log();
    let refuse = true;
    const failing: FakeGraphics['graphics'] = async (three, canvas) => {
      const made = await ahead(three, canvas), renderer = made.renderer as unknown as { compile(root: Object3D): void };
      const compile = (root: Object3D) => {
        if (refuse && said.made.length > 0) throw new Error('no shaders');
        renderer.compile(root);
      };
      return { ...made, renderer: { ...renderer, compile } as unknown as typeof made.renderer };
    };
    said.done = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, warned, failing);
    const plainAgain = (error: string) => {
      const { scene: left } = draw();
      expect(left.getObjectByName('real-court')).toBeUndefined();
      expect(left.getObjectByName('game-sky')).toBeUndefined();
      expect(named('plain-court').visible).toBeTrue();
      expect(warned.warn).toHaveBeenCalledOnceWith('A court could not be shown in the replay', { url: jasmine.any(String) as unknown as string, error });
      warned.warn.calls.reset();
    };

    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeFalse();
    plainAgain('Error: no shaders');
    refuse = false;
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    // One that fails before it took the place of another: that one's light is gone, and so is it
    const boxes = spyOn(THREE.Box3.prototype, 'setFromObject').and.throwError('no box');
    expect(await scene.court(triangle)).toBeFalse();
    boxes.and.callThrough();
    plainAgain('Error: no box');
    scene.dispose();
  });

  it('joins the Spartans once the full court is there, not while the plain one plays on', async () => {
    const { said, copying } = joining();
    said.done = true;
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), copying);
    scene.show(momentsAt(replay, 1000), null);
    expect(await scene.spartan(0, solidTriangle())).toBeTrue();
    said.done = false;
    said.made.length = 0;
    const coming = scene.court(triangle);
    await until(() => said.made.length > 0);

    // Past the moment they are joined after
    await new Promise(resolve => { setTimeout(resolve, 1600); });
    expect(draw().scene.getObjectByName('crowd')).toBeUndefined();
    expect(named('player-0').getObjectByName('team-glow')).toBeDefined();

    said.done = true;
    expect(await coming).toBeTrue();
    await until(() => !!draw(0).scene.getObjectByName('crowd'));
    expect(named('player-0').getObjectByName('team-glow')).toBeUndefined();
    scene.dispose();
  });

  it('asks for the court\'s file before the page\'s other files, and says when it is here: before the court shows', async () => {
    const asked = spyOn(window, 'fetch').and.callThrough(), said: string[] = [];
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    const showing = scene.court(triangle, () => said.push('here')).then(shown => said.push(`shown ${shown}`));
    await showing;
    expect(said).toEqual(['here', 'shown true']);
    await scene.spartan(0, triangle);
    expect(asked.calls.allArgs().filter(([url]) => url === triangle).map(([, how]) => how)).toEqual([{ priority: 'high' }, undefined]);

    // One the server has not is never here
    said.length = 0;
    asked.and.resolveTo(new Response('Not Found', { status: 404 }));
    expect(await scene.court('/api/maps/a/b/court-model', () => said.push('here'))).toBeFalse();
    expect(said).toEqual([]);
    scene.dispose();
  });

  it('draws each new shader once out of sight before the court is shown, the sun\'s maps left alone, and never again', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const { said, ahead } = compiling();
    said.done = true;
    said.program = { isReady: () => true, getUniforms: () => undefined };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), ahead);
    /** What was drawn as a frame's scene is, into a picture of one pixel. */
    const unseen = () => said.drawn.filter(({ target }) => (target as { width?: number } | null)?.width === 1 && (target as { texture?: { name: string } }).texture !== undefined);
    draw();
    said.drawn.length = 0;

    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    expect(unseen().filter(({ name }) => name === '')).not.toEqual([]);
    expect(shadowMaps?.autoUpdate).toBeTrue();
    // A Spartan with the same shader: drawn with before
    said.drawn.length = 0;
    expect(await scene.spartan(0, triangle)).toBeTrue();
    expect(unseen()).toEqual([]);
    scene.dispose();
  });

  it('makes the ball model\'s shaders before it takes the sphere\'s place, and lets go of one whose scene went meanwhile', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const { said, ahead } = compiling(), model = JSON.parse(atob(triangle.split(',')[1]));
    model.nodes = [{ name: 'ball', mesh: 0 }];
    model.scenes[0].nodes = [0];
    const url = 'data:model/gltf+json;base64,' + btoa(JSON.stringify(model));
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), ahead);

    const coming = scene.ballModel(url);
    await until(() => said.made.length > 0);
    expect(said.made.map(({ name }) => name)).toEqual(['ball-pivot']);
    said.done = true;
    draw();
    expect(await coming).toBeTrue();
    expect(named('ball-sphere').visible).toBeFalse();
    expect(named('ball-pivot').getObjectByName('ball-model')).toBeDefined();

    said.done = false;
    said.made.length = 0;
    const late = scene.ballModel(url);
    await until(() => said.made.length > 0);
    scene.dispose();
    said.done = true;
    expect(await late).toBeFalse();
  });

  it('lets go of a Spartan whose shaders were being made as the scene went', async () => {
    const { said, ahead } = compiling();
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), ahead);

    const coming = scene.spartan(0, triangle);
    await until(() => said.made.length > 0);
    expect(said.made).toHaveSize(1);
    scene.dispose();

    expect(await coming).toBeFalse();
  });

  it('has the sun\'s cascades reach as far with the depth turned round (far is 0) as without', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const reach = async (reversedDepthBuffer: boolean) => {
      const turned: FakeGraphics['graphics'] = async (THREE, canvas) => {
        const made = await targets()(THREE, canvas);
        return { ...made, renderer: { ...made.renderer, capabilities: { reversedDepthBuffer } } };
      };
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), turned);
      expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
      const { scene: drawn, camera } = draw(0);
      const widths = drawn.children.filter(child => (child as DirectionalLight).isDirectionalLight && child.visible).map(child => ((child as DirectionalLight).shadow.camera as OrthographicCamera).right);
      const depth = camera.projectionMatrix.elements[10];
      scene.dispose();
      return { widths, depth };
    };

    const [usual, reversed] = [await reach(false), await reach(true)];

    expect(reversed.depth).not.toBeCloseTo(usual.depth, 3);
    expect(usual.widths).toHaveSize(SHADOW_CASCADES);
    reversed.widths.forEach((width, i) => expect(width).toBeCloseTo(usual.widths[i], 1));
  });

  /** The triangle as a lake, its material named as the file's water names it, in a court of this environment. */
  const lakeWith = (environment: object) => {
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.materials = [{ name: 'lake' }];
    gltf.meshes[0].primitives[0].material = 0;
    const values = Object.fromEntries(Object.entries(WATER_FIELDS).map(([field, count]) => [field, new Array(count).fill(0.5)]));
    const water = { unitMeters: 3.048, curves: { noise: 'srgb' }, surfaces: [{ material: 'lake', values, pictures: Object.fromEntries(WATER_PICTURES.map(name => [name, 'data:image/png;base64,iVBORw0KGgo='])) }] };
    gltf.scenes[0].extras = { environment: { ...environment, water } };
    return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
  };

  it('draws a court whose file carries its water in the water\'s two steps, its contact shading without the water', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(lakeWith(gameSkyEnvironment))).toBeTrue();
    const lake = named('real-court').getObjectByProperty('isMesh', true) as unknown as { layers: { mask: number }, material: { customProgramCacheKey(): string } };
    expect(lake.material.customProgramCacheKey()).toContain(WATER_PATCH);
    // Never joined to the contact shading: its depth is drawn without the water
    expect(lake.material.customProgramCacheKey()).not.toContain(AO_PATCH);

    const before = frames.length;
    draw(0);

    // The two steps into the display pass's target, which is then shown (the contact shading's depth is a drawing of its own pieces)
    const drawn = frames.slice(before);
    expect(drawn).toHaveSize(2);
    expect(drawn[0].scene).toBe(drawn[1].scene);
    expect(drawn[1].scene).toEqual(jasmine.objectContaining({ isWebGLRenderTarget: true, width: 800, height: 450 }));
    expect(lake.layers.mask).toBe(1);
    // The court gone, the frame is drawn in one step again
    expect(await scene.court(triangle)).toBeTrue();
    const after = frames.length;
    draw(0);
    expect(frames.length - after).toBe(1);
    scene.dispose();
  });

  it('leaves the lake out of the contact shading its cubemaps\' faces get too: it would show the shade of its bed', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    mirrors = true;
    const packed = new Uint8Array(await new Response(new Blob([new Uint8Array(8 * (36 * 5 + 196 * 2))]).stream().pipeThrough(new CompressionStream('deflate'))).arrayBuffer());
    const lightProbes = { min: [-20, -20, 40], max: [20, 20, 80], count: [2, 2, 2], fade: [0.5, 0.5], farthest: 36, widest: 18, data: btoa(Array.from(packed, b => String.fromCharCode(b)).join('')) };
    const THREE = await import('three');
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(lakeWith({ ...wholeLook, lightProbes }))).toBeTrue();
    for (let frame = 0; frame < VOLUME_AFTER_FRAMES + 1; frame++) draw();

    const faces = skyLights.flatMap(light => (light.view ? [light.view as { beforeFace?: (camera: unknown, side: number) => void }] : []));
    expect(faces.length).toBeGreaterThan(0);
    const lake = named('real-court').getObjectByProperty('isMesh', true) as unknown as { visible: boolean, material: { customProgramCacheKey(): string } };
    for (const { beforeFace } of faces) beforeFace!(new THREE.PerspectiveCamera(-90, 1, 0.2, 500), 128);

    expect(lake.material.customProgramCacheKey()).toContain(WATER_PATCH);
    expect(lake.material.customProgramCacheKey()).not.toContain(AO_PATCH);
    expect(lake.visible).toBeTrue();
    scene.dispose();
  });

  for (const { screen, width } of [{ screen: 'a desktop', width: 1600 }, { screen: 'a phone', width: 390 }]) it(`draws the game's sky without shadows on ${screen} whose renderer has no shadow map`, async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(width);
    const withMap = width < 700 ? phoneTargets() : targets();
    const noShadowMap: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await withMap(THREE, canvas);
      const renderer: typeof made.renderer & { shadowMap?: unknown } = { ...made.renderer };
      delete renderer.shadowMap;
      return { ...made, renderer };
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), noShadowMap);

    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    expect(gameSkyOf()).toBeDefined();
    expect((sunOf() as unknown as { castShadow: boolean }).castShadow).toBeFalse();
    scene.dispose();
  });

  it('hangs the map\'s team banners on the court when its file has them, and takes them away with the court', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const uri = 'data:image/png;base64,iVBORw0KGgo=';
    const sprite = { size: [0.2, 0.4], tint: 'white', stripes: [1, 1], levels: null, intensity: [1, 2], whitePoint: [1, 1], cameraRange: [0, 1], paletteRate: 0 };
    const withBanners = {
      ...gameSkyEnvironment,
      teamBanner: { unitMeters: 3.048, sizeScale: 1, brightness: 0.5, panel: sprite, emblem: sprite, teamColors: {}, pictures: { panel: { uri }, stripes: { uri }, palette: { uri }, emblems: { uri, columns: 1, rows: 1, neutral: 0 } } },
      teamBanners: [{ place: 1, team: 0, position: [0, 5, 0], up: [0, 1, 0], forward: [0, 0, 1] }],
    };

    expect(await scene.court(withEnvironment(withBanners))).toBeTrue();

    expect(named('real-court').getObjectByName('game-banner-1')).toBeDefined();
    expect(await scene.court(triangle)).toBeTrue();
    expect(draw(0).scene.getObjectByName('game-banners')).toBeUndefined();
    scene.dispose();
  });

  it('plays the Forge beacons\' effect on the court when its file has it, and takes it away with the court', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const still = (value: number) => ({ min: value, max: value, of: 'age', segments: [[1, 0, 0, 0, 0]] });
    const withBeams = {
      ...gameSkyEnvironment,
      beacons: [{ position: [0, 10, 0], up: [0, 1, 0] }],
      beam: {
        unitMeters: 3.048, rise: 80, loop: { main: 4, delay: 4 }, colors: { override1: [0.4, 0.7, 0.8] }, pictures: { haze: 'data:image/png;base64,iVBORw0KGgo=' },
        systems: [{ name: 'haze', space: 'local', path: [0, 80], emitters: [{ color: 'override1', count: 1 }], lifespan: still(4),
          size: still(16), model: 'sphere', intensity: still(1), alpha: still(0.2), pixel: { base: 'haze', exposed: true } }],
      },
    };

    expect(await scene.court(withEnvironment(withBeams))).toBeTrue();

    expect(named('real-court').getObjectByName('game-beams')).toBeDefined();
    expect(await scene.court(triangle)).toBeTrue();
    expect(draw(0).scene.getObjectByName('game-beams')).toBeUndefined();
    scene.dispose();
  });

  /** The sky dome's stars, the map's lights and its energy stream, as the render service writes them into a court's file. */
  const picture = 'data:image/png;base64,iVBORw0KGgo=';
  const level = (value: number) => ({ min: value, max: value, of: 'random', segments: [[1, 0, 0, 0, 0]] });
  const words = (values: number[]) => btoa(values.map(v => String.fromCharCode(v & 255, v >> 8)).join(''));
  const streamLayer = {
    color: 'primary', offset: [0, 0, -7], scaleX: 0.75, scaleY: 1, alpha: 1, pictures: [11, 12, 13, 14, 15],
    intensity: { min: 1, max: 1, of: 'age', clamp: false, segments: [[1, 0, 0, 0, 0]] }, alpha2: { min: 1, max: 1, of: 'age', clamp: false, segments: [[1, 0, 0, 0, 0]] },
    scroll: [{ picture: 0, v: -1 }],
    material: {
      transforms: [[1, 1, 0, 0], [1, 1, 0.5, 0], [2, 1.5, 0, 0], [4, 2, 0, 0], [1, -0.7, 0, 0]],
      constants: {
        distortTex01: true, distortTex02: true, distortAlpha01: false, tex01DistMultiplier: 0.1, tex02DistMultiplier: 0.1, alpha01DistMultiplier: 1,
        tex01Pow: 0.15, tex01Mult: 0.4, tex02Pow: 1, tex02Mult: 1, texAlphaPow: 1, texAlphaMult: 1, texAlpha02Pow: 1, texAlpha02Mult: 1,
        distortionXStrength: 0.025, yDistortionPower: 0.08, uvCenterU: 0.5, uvCenterV: 0.5, multiplyTexs: false, premultipliedAlpha: false,
      },
    },
  };
  const wholeLook = {
    ...gameSkyEnvironment,
    mapLighting: {
      ...gameSkyEnvironment.mapLighting,
      atmosphericFog: { offset: 5, nearFalloff: 300, intensity: 1, depthScale: 1500, falloffUp: 5, falloffDown: 5, skyFogIntensity: 120, inscattering: 0.5 },
    },
    dws: {
      ...gameSkyEnvironment.dws,
      sky: { skyTint: [1, 1, 1], intensity: 1, colorPositiveZ: [1, 1, 1], colorPositiveX: [1, 1, 1], colorNegativeX: [1, 1, 1], colorPositiveY: [1, 1, 1], colorNegativeY: [1, 1, 1] },
    },
    stars: {
      tint: [1, 1, 1], colorIntensity: 5, tiling: [8, 8], emissiveColor: [1, 1, 1], emissiveIntensity: 0.86275, emissiveTiling: [8, 8],
      skyColorPosZ: [1, 1, 1], skyIntensity: 1, primarySunColor: [1, 0.5, 0.25], staticTint: [1, 1, 1], staticTintIntensity: 0, blend: 'additive',
      dome: {
        split: 0.0512,
        upper: { center: [0.713813, 0.301376], matrix: [[0.176438, 0.242769], [0.242769, -0.176438]] },
        lower: { center: [0.294825, 0.705723], matrix: [[-0.164458, 0.226283], [-0.226285, -0.164459]] },
      },
      curves: { color: 'srgb', twinkle: 'linear' }, pictures: { color: picture, twinkle: picture },
    },
    lights: [{ type: 0, position: [0, 1, 0], color: [1, 0.5, 0.25], brightness: 5, range: 10 }],
    effects: {
      unitMeters: 3.048, gravity: 3.2174, pictures: { steam: { uri: picture, columns: 4, rows: 4 } },
      systems: {
        steamFalling: {
          color: 'secondary', emitters: [{ shape: 'sprayer', radius: level(0), angle: 0, rate: 2 }], lifespan: level(2), speed: level(1), gravity: 0.2, drag: level(0),
          size: level(5), scale: level(1), intensity: 3, alpha: level(1), alpha2: 0.5, tint: { a: [1, 1, 1], b: [0.5, 0.5, 0.5] },
          fades: { nearCutoff: 0, nearRange: 0, farRange: 15, farCutoff: 20 }, lodDropDistance: 20, picture: 'steam', frames: 15, frameIndex: 0, animationRate: 0.4, blend: 'alpha',
        },
      },
      models: {
        energyStream: {
          mesh: {
            vertices: 3, positions: words([0, 0, 0, 65535, 0, 0, 65535, 65535, 65535]), uvs: words([0, 0, 65535, 0, 65535, 65535]), indices: words([0, 1, 2]),
            bounds: { min: [-1, 0, -2], max: [1, 8, 2] }, uvBounds: { min: [0, 0.5], max: [1, 1] },
          },
          layers: [streamLayer], cameraRange: [0, 200], lodDropDistance: 200, fades: { nearCutoff: 0, nearRange: 0.0001, farRange: 160, farCutoff: 200 },
        },
      },
      modelPictures: { 11: picture, 12: picture, 13: picture, 14: picture, 15: picture },
    },
    placedEffects: [
      { effect: 'energyStream', position: [1, 2, 3], up: [1, 0, 0], forward: [0, 0, 1], fxScale: 5, primary: [0.07, 0.07, 0.07], secondary: [0, 0, 0] },
      { effect: 'steamFalling', position: [1, 2, 3], up: [0, 1, 0], forward: [1, 0, 0], fxScale: 2, primary: [1, 1, 1], secondary: [0.4, 0.7, 0.8] },
    ],
  };

  it('plays a map\'s birds by the film: gone back to a moment, the same birds are where they were', async () => {
    const flat = (value: number) => ({ min: value, max: value, of: 'random', segments: [[1, 0, 0, 0, 0]] });
    const birds = {
      color: 'primary', bursts: { wait: [0, 2.5], emit: [1, 2], rest: { skip: 0.25, wait: [3, 8], last: [7.5, 15] } },
      emitters: [{ shape: 'cube', radius: flat(2), angle: 0, rate: 6.5, leastRate: 3 }],
      lifespan: flat(30), speed: flat(3), gravity: 0, drag: flat(0), size: flat(1), billboard: 'velocity', intensity: 1, alpha: flat(1),
      fades: { nearCutoff: 0, nearRange: 0, farRange: 1e6, farCutoff: 1e6 }, lodDropDistance: 1e6, picture: 'birds', frames: 16, frameIndex: 0, animationRate: 1, blend: 'alpha',
    };
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    await scene.court(withEnvironment({
      ...wholeLook,
      effects: { unitMeters: 3.048, systems: { birds }, pictures: { birds: { uri: picture, columns: 4, rows: 4 } } },
      placedEffects: [{ effect: 'birds', position: [0, 0, 0], up: [0, 1, 0], forward: [1, 0, 0], fxScale: 1, primary: [1, 1, 1], secondary: [1, 1, 1] }],
    }));
    const flock = named('real-court').getObjectByName('game-effects')!.children[0] as Mesh;
    const at = (tick: number) => {
      scene.show(momentsAt(replay, tick), null);
      const camera = draw(0).camera;
      flock.onBeforeRender(null as never, null as never, camera as never, null as never, null as never, null as never);
      const centers = flock.geometry.getAttribute('center').array as Float32Array;
      return [...centers.slice(0, (flock.geometry as unknown as { instanceCount: number }).instanceCount * 3)];
    };

    const first = at(replay.start), later = at(replay.start + 2 * replay.tickRate);

    expect(first.length).withContext('birds in the air when the film begins').toBeGreaterThan(0);
    expect(later).not.toEqual(first);
    expect(at(replay.start)).toEqual(first);
    // Nobody alive says what time it is: the birds stay as they were
    scene.show([], null);
    const camera = draw(0).camera;
    flock.onBeforeRender(null as never, null as never, camera as never, null as never, null as never, null as never);
    expect([...(flock.geometry.getAttribute('center').array as Float32Array).slice(0, first.length)]).toEqual(first);
  });

  it('sets off the mode\'s explosion on the plate of the team that was scored on, and kicks the camera with it while the match plays', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    // Ana (team 0) carries it in at 800, and the score says so 24 ticks on
    const scored = readReplay(sampleReplayFile({ ball: { carries: [[0, 700, 800]], loose: [] }, score: { teams: [[824, 0, 1]], rounds: [] } }));
    const plates = { goals: [{ team: 0, x: -20, y: 0, z: scored.floor, radius: 5 }, { team: 1, x: 20, y: 0, z: scored.floor, radius: 5 }], ball: null, spawns: [] };
    const scene = await createReplayScene(sized(), scored, plates, colors, none, log(), targets());
    const look = { ...wholeLook, effects: { ...wholeLook.effects, models: { goalExplosion: explosionModel }, modelPictures: Object.fromEntries([1, 2, 3, 4, 5].map(id => [id, picture])) }, placedEffects: [] };
    expect(await scene.court(withEnvironment(look))).toBeTrue();
    const stood = named('real-court').parent!;
    const fire = () => (stood.getObjectByName('goal-fire') as Mesh).geometry as unknown as { instanceCount: number, getAttribute(name: string): { array: Float32Array } };
    const showAt = (tick: number) => scene.show(momentsAt(scored, tick), null, tick);
    showAt(790);
    const { camera } = draw(0), still = camera.position.clone();
    expect(fire().instanceCount).toBe(0);

    showAt(803);
    draw();

    expect(fire().instanceCount).toBe(2);
    expect(fire().getAttribute('center').array[0]).toBeCloseTo(toScene(scored, 20, 0, scored.floor)[0], 1);
    // The kick is the frame's alone
    expect(camera.position.distanceTo(still)).toBeLessThan(1e-6);

    showAt(800 + 2 * scored.tickRate);

    expect(fire().instanceCount).toBe(0);
    scene.plainCourt();
    expect(stood.getObjectByName('goal-explosion')).toBeUndefined();
    scene.dispose();
  });

  it('shows the sky dome\'s stars, the map\'s lights and its energy stream when the court\'s file has them, and takes them away with the court', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const THREE = await import('three');
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());

    expect(await scene.court(withEnvironment(wholeLook))).toBeTrue();

    // The stars with the sky, in the scene; the stream and the lights in the court's own axes
    expect(draw(0).scene.children.map(child => child.name)).toContain('game-stars');
    // Behind the fog, as the sky is: the fog's transmittance in their shader, with the fog's own uniforms
    const starMaterial = (draw(0).scene.getObjectByName('game-stars') as InstanceType<typeof THREE.Mesh>).material as InstanceType<typeof THREE.ShaderMaterial>;
    expect(starMaterial.fragmentShader).toContain('gl_FragColor = vec4(rgb * starsThrough, 1.0);');
    expect(starMaterial.uniforms['gameFogB'].value.x).toBe(1);
    expect(named('real-court').getObjectByName('game-stream')).toBeDefined();
    expect(named('real-court').getObjectByName('game-effects')).toBeDefined();
    const lights = named('real-court').getObjectByName('forge-lights')!;
    expect(lights.children.map(light => (light as { isPointLight?: boolean }).isPointLight)).toEqual([true]);
    // Made after the sun's cascades, which put three.js's own light shader back: the game's falloff is in it
    expect(THREE.ShaderChunk.lights_pars_begin).toContain(GAME_DISTANCE);
    // What was in the scene before the court (the ball, the goals) has the fog and the sky light as soon as the court is
    // there, joined after its cascades: its shaders are made ready with the court's. three.js shares a program between
    // materials with one program cache key, and one that names not all the patches it draws with leaves the fog's samplers
    // on texture units it gives to others: each kind has a key of its own
    draw();
    const keysOf = (root: Object3D) => {
      const keys = new Set<string>();
      root.traverse(part => {
        const material = (part as Mesh).material as unknown as { isShaderMaterial?: boolean, isMeshStandardMaterial?: boolean, customProgramCacheKey(): string } | undefined;
        if ((part as Mesh).isMesh && material?.isMeshStandardMaterial) keys.add(material.customProgramCacheKey());
      });
      return keys;
    };
    const courtKeys = keysOf(named('real-court')), sceneKeys = keysOf(draw(0).scene);
    const others = [...sceneKeys].filter(key => !courtKeys.has(key));
    expect(courtKeys.size).toBeGreaterThan(0);
    expect([...courtKeys].every(key => key.endsWith(`|${FOG_PATCH}|${AMBIENT_PATCH}|${CASCADES_PATCH}|${AO_PATCH}`) || key.endsWith(`|${FOG_PATCH}|${AMBIENT_PATCH}|${CASCADES_PATCH}`))).toBeTrue();
    // The court's pieces mirror their surroundings at a grazing angle as the game does, joined before the fog
    expect([...courtKeys].every(key => key.includes(`|${GRAZING_PATCH}|${FOG_PATCH}|`))).toBeTrue();
    // And the game's diffuse light from its sun and lights: the terms in three.js's chunk, each court material reading them
    expect([...courtKeys].every(key => key.includes(`|${DIFFUSE_PATCH}|${GRAZING_PATCH}|`))).toBeTrue();
    expect(THREE.ShaderChunk[DIFFUSE_CHUNK]).toContain(DIFFUSE_GLSL);
    expect(others.length).toBeGreaterThan(0);
    expect(others.every(key => key.includes(`|${CASCADES_PATCH}|${FOG_PATCH}|`))).withContext([...others].join('\n')).toBeTrue();
    // A lit piece's shader takes them all, whatever joined it first: the sky's light goes into the light the contact
    // shading then takes its share of, and the map's lights' loops are the ones written out
    for (let frames = 0; frames < 60; frames++) draw();
    const pieces: Mesh[] = [];
    named('real-court').traverse(part => { if ((part as Mesh).isMesh && !((part as Mesh).material as { isShaderMaterial?: boolean }).isShaderMaterial) pieces.push(part as Mesh); });
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    (pieces[0].material as unknown as { onBeforeCompile(shader: unknown, renderer: unknown): void }).onBeforeCompile(shader, null);
    expect(Object.keys(shader.uniforms)).toEqual(jasmine.arrayContaining(['gameSkyReach', 'gameAoMap', 'CSM_cascades', 'gameFogB']));
    const sky = shader.fragmentShader.indexOf('irradiance += gameKept( material, geometryNormal, geometryViewDir ) * PI * gameAmbient('), shaded = shader.fragmentShader.indexOf('reflectedLight.indirectDiffuse *= min( gameAoBoth, gameAoGrain / gameAoOwn );');
    expect(sky).toBeGreaterThan(0);
    expect(shaded).toBeGreaterThan(sky);
    expect(shader.fragmentShader).toContain('float gameSurfaceRoughness = material.roughness;');
    expect(shader.uniforms['gameGrazing'].value).toBe(1);
    // The game's specular terms: the grazing value set before any light, the highlights' geometry term round three.js's
    const grazed = shader.fragmentShader.indexOf(GRAZING_GLSL);
    expect(grazed).toBeGreaterThan(0);
    expect(grazed).toBeLessThan(sky);
    expect(shader.fragmentShader).toContain('RE_Direct_PhysicalOfThree( directLight,');
    // The fog once, after all the light
    expect(shader.fragmentShader.split('gl_FragColor.rgb * vGameFogThrough')).toHaveSize(2);
    expect(await scene.court(triangle)).toBeTrue();
    expect(['game-stars', 'game-stream', 'forge-lights'].map(name => draw(0).scene.getObjectByName(name))).toEqual([undefined, undefined, undefined]);
    scene.dispose();
  });

  it('lights the court by its map\'s light probes when its file carries them, and keeps the sky\'s light without them when they cannot be read', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const deflated = async (length: number) => {
      const packed = new Uint8Array(await new Response(new Blob([new Uint8Array(length)]).stream().pipeThrough(new CompressionStream('deflate'))).arrayBuffer());
      return btoa(Array.from(packed, b => String.fromCharCode(b)).join(''));
    };
    // Eight probes: 36 texels of light and sky, five bytes each, and 196 of distances, two bytes each
    const whole = 8 * (36 * 5 + 196 * 2);
    const lightProbes = { min: [-20, -20, 40], max: [20, 20, 80], count: [2, 2, 2], fade: [0.5, 0.5], farthest: 36, widest: 18, data: await deflated(whole) };
    const said = log(), shadesOf = () => courtLook() as unknown as { onBeforeCompile(shader: unknown, renderer: unknown): void };
    const warnings = () => said.warn.calls.allArgs().map(args => String(args[0])).filter(text => text.includes('light probes'));
    const warned = async (times: number) => { for (let i = 0; i < 200 && warnings().length < times; i++) await new Promise(done => setTimeout(done, 5)); };
    const scene = await createReplayScene(sized(), replay, null, colors, none, said, targets());

    expect(await scene.court(withEnvironment({ ...wholeLook, lightProbes }))).toBeTrue();
    draw();
    const THREE = await import('three');
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    shadesOf().onBeforeCompile(shader, null);
    expect(shader.fragmentShader).toContain('gameProbeLight = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 1.0 ) );');
    await warned(1);
    expect(warnings()).toEqual([]);
    for (let frames = 0; frames < 3; frames++) draw();

    // Such a court mirrors its map's own cubemaps: one from its volume's place, one from 100 game units over the map's origin
    const taken = shader.uniforms as Record<string, { value: unknown }>, places = skyLights.flatMap(light => (light.view ? [light.view as { position: number[] }] : []));
    expect(places.map(view => Math.round(view.position[1] - named('real-court').position.y - 0.0))).toContain(305);
    expect(skyLights.map(light => light.texture)).toContain(taken['gameMapMap'].value as never);
    // Drawn once the probes are unpacked, each face with their light and the contact shading worked out for it
    const lights = skyLights.flatMap(light => (light.view ? [light.view as { beforeFace?: (camera: unknown, side: number) => void }] : []));
    expect(lights.length).toBeGreaterThan(0);
    for (const { beforeFace } of lights) {
      expect(beforeFace).toBeDefined();
      beforeFace!(new THREE.PerspectiveCamera(-90, 1, 0.2, 500), 128);
      expect((taken['gameAoTexel'].value as Vector2).toArray()).toEqual([1 / 128, 1 / 128]);
    }
    // Nothing mirrors anything in them, and everything does again after
    expect(draw(0).scene.environmentIntensity).toBe(1);

    // Shorter than its count says, then no deflated bytes at all: the court is shown either way
    expect(await scene.court(withEnvironment({ ...wholeLook, lightProbes: { ...lightProbes, data: await deflated(whole - 1) } }))).toBeTrue();
    await warned(1);
    expect(warnings()).toEqual(['The map\'s light probes are not as long as their count says: the court keeps the sky\'s light without them']);
    expect(await scene.court(withEnvironment({ ...wholeLook, lightProbes: { ...lightProbes, data: btoa('nothing deflated') } }))).toBeTrue();
    await warned(2);
    expect(warnings()[1]).toBe('The map\'s light probes could not be read: the court keeps the sky\'s light without them');
    // The first court's cubemaps are freed
    expect(taken['gameMapMap'].value).toBeNull();
    scene.dispose();
  });

  it('has one shader for the court\'s plain pieces: each a set, if only of one, and white for a picture it has not', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(withEnvironment(wholeLook))).toBeTrue();

    const look = courtLook(), pieces: { isInstancedMesh?: boolean, count?: number }[] = [];
    named('real-court').traverse(part => { if ((part as Mesh).material === look) pieces.push(part as never); });
    expect(pieces.map(({ isInstancedMesh, count }) => [isInstancedMesh, count])).toEqual([[true, 1]]);
    expect([look.map, look.emissiveMap, look.roughnessMap, look.metalnessMap, look.aoMap].map(picture => picture?.name)).toEqual(new Array(5).fill('white'));
    scene.dispose();
  });

  it('draws the depth of a piece that became a set of one first, as it did the piece\'s, and makes sets of the see-through ones too', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const gltf = JSON.parse(atob(withEnvironment(wholeLook).split(',')[1])), at = (x: number) => [x, replay.floor * metersPerFoot, 0];
    gltf.materials = [{ name: 'wall', doubleSided: true }, { name: 'glass', alphaMode: 'BLEND' }];
    gltf.meshes = gltf.materials.map((_: unknown, material: number) => ({ primitives: [{ ...gltf.meshes[0].primitives[0], material }] }));
    gltf.nodes = [{ name: 'wall', mesh: 0, translation: at(-3) }, { name: 'glass', mesh: 1, translation: at(3) }];
    gltf.scenes[0].nodes = [0, 1];
    const depths: [string, boolean][] = [];
    const watching: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await targets()(THREE, canvas), render = made.renderer.render.bind(made.renderer);
      made.renderer.render = (drawn: Object3D, camera: Camera) => {
        if (drawn.name === 'depth-first') depths.push(...drawn.children.map(part => [part.name, !!(part as { isInstancedMesh?: boolean }).isInstancedMesh] as [string, boolean]));
        render(drawn, camera);
      };
      return made;
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), watching);
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();
    depths.length = 0;

    draw(0);

    // The wall alone: what is see-through hides nothing
    expect(depths).toEqual([['wall', true]]);
    const glass = named('real-court').getObjectByName('glass') as unknown as { isInstancedMesh: boolean, count: number };
    expect([glass.isInstancedMesh, glass.count]).toEqual([true, 1]);
    scene.dispose();
  });

  it('draws a court\'s plain pieces as one batch in their place, in the contact shading\'s depth too, a segment of its scoreboard while the score lights it', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const THREE = await import('three');
    // Corners as the render service keeps them: 16-bit places, turns of 8 bits, both in whole words, and the triangle
    const bytes = new Uint8Array(44);
    bytes.set(new Uint8Array(new Int16Array([0, 0, 0, 0, 32767, 0, 0, 0, 0, 32767, 0, 0]).buffer), 0);
    bytes.set(new Uint8Array(new Int8Array([0, 0, 127, 0, 0, 0, 127, 0, 0, 0, 127, 0]).buffer), 24);
    bytes.set(new Uint8Array(new Uint16Array([0, 1, 2]).buffer), 36);
    const scoreboard = { teams: [{ team: 0, segments: [1, 2], scores: { 0: [1], 1: [2] } }] };
    const gltf = JSON.parse(atob(withEnvironment({ ...wholeLook, scoreboard }).split(',')[1])), names = ['one @1', 'two @2', 'three', 'four'];
    const [buffer, view, accessor] = [gltf.buffers.length, gltf.bufferViews.length, gltf.accessors.length];
    gltf.buffers.push({ byteLength: 44, uri: 'data:application/octet-stream;base64,' + btoa(String.fromCharCode(...bytes)) });
    gltf.bufferViews.push({ buffer, byteOffset: 0, byteLength: 24, byteStride: 8 }, { buffer, byteOffset: 24, byteLength: 12, byteStride: 4 }, { buffer, byteOffset: 36, byteLength: 6 });
    gltf.accessors.push({ bufferView: view, componentType: 5122, normalized: true, count: 3, type: 'VEC3', min: [0, 0, 0], max: [32767, 32767, 0] },
      { bufferView: view + 1, componentType: 5120, normalized: true, count: 3, type: 'VEC3' }, { bufferView: view + 2, componentType: 5123, count: 3, type: 'SCALAR' });
    gltf.extensionsUsed = gltf.extensionsRequired = ['KHR_mesh_quantization'];
    gltf.materials = names.map((name, n) => ({ name, doubleSided: true, pbrMetallicRoughness: { baseColorFactor: [n / 4, 0, 0, 1] } }));
    gltf.meshes = names.map((_, material) => ({ primitives: [{ attributes: { POSITION: accessor, NORMAL: accessor + 1 }, indices: accessor + 2, material }] }));
    gltf.nodes = names.map((name, mesh) => ({ name, mesh, translation: [mesh, replay.floor * metersPerFoot, 0] }));
    gltf.scenes[0].nodes = [0, 1, 2, 3];
    const shaded: Object3D[] = [];
    const watching: FakeGraphics['graphics'] = async (three, canvas) => {
      const made = await targets()(three, canvas), render = made.renderer.render.bind(made.renderer);
      return { ...made, renderer: { ...made.renderer, extensions: { has: () => true }, copyTextureToTexture: () => undefined, clear: () => undefined, render: (drawn: Object3D, camera: Camera) => {
        if ((drawn as Object3D & { overrideMaterial?: { isMeshNormalMaterial?: boolean } | null }).overrideMaterial?.isMeshNormalMaterial) shaded.push(...drawn.children);
        render(drawn, camera);
      } } };
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), watching);

    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();
    shaded.length = 0;
    draw(0);

    const batches = shaded.filter(part => part instanceof THREE.BatchedMesh);
    expect(batches.map(({ instanceCount }) => instanceCount)).toEqual([4]);
    const court = batches[0].parent!;
    expect(court.name).toBe('real-court');
    expect(names.filter(name => court.children.some(piece => piece.userData['name'] === name || piece.name === name))).toEqual([]);
    const drawn = () => [0, 1, 2, 3].filter(piece => batches[0].getVisibleAt(piece));
    expect(drawn()).toEqual([0, 2, 3]);
    scene.score([1]);
    draw();
    expect(drawn()).toEqual([1, 2, 3]);
    scene.dispose();
  });

  it('frees light probes that are unpacked only after their court has gone', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const THREE = await import('three');
    const packed = new Uint8Array(await new Response(new Blob([new Uint8Array(8 * (36 * 5 + 196 * 2))]).stream().pipeThrough(new CompressionStream('deflate'))).arrayBuffer());
    const lightProbes = { min: [-20, -20, 40], max: [20, 20, 80], count: [2, 2, 2], fade: [0.5, 0.5], farthest: 36, widest: 18, data: btoa(Array.from(packed, b => String.fromCharCode(b)).join('')) };
    // Unpacking ends when the spec says so
    let unpacked = () => undefined as void;
    const held = new Promise<void>(done => { unpacked = done; });
    const Real = window.DecompressionStream;
    const unpacking = spyOn(window, 'DecompressionStream').and.callFake((function(format: CompressionFormat) {
      const { readable, writable } = new Real(format);
      return { writable, readable: readable.pipeThrough(new TransformStream({ flush: () => held })) };
    }) as never);
    const freed = spyOn(THREE.Data3DTexture.prototype, 'dispose').and.callThrough();
    // The probes' pictures: two slices deep, and wide enough for two probes (the display's small table is as deep, not as wide)
    const probesFreed = () => freed.calls.all().map(call => (call.object as InstanceType<typeof THREE.Data3DTexture>).image).filter(({ width, depth }) => depth === 2 && width >= 16).length;
    const said = log(), scene = await createReplayScene(sized(), replay, null, colors, none, said, targets());

    // Its court waits for them, and another comes meanwhile
    const waiting = scene.court(withEnvironment({ ...wholeLook, lightProbes }));
    for (let i = 0; i < 200 && unpacking.calls.count() === 0; i++) await new Promise(done => setTimeout(done, 5));
    expect(unpacking).toHaveBeenCalledTimes(1);
    expect(await scene.court(triangle)).toBeTrue();
    expect(probesFreed()).toBe(0);
    unpacked();
    expect(await waiting).withContext('the court that went').toBeFalse();
    for (let i = 0; i < 200 && probesFreed() < 3; i++) await new Promise(done => setTimeout(done, 5));

    expect(probesFreed()).toBe(3);
    expect(said.warn.calls.allArgs().filter(args => String(args[0]).includes('light probes'))).toEqual([]);
    scene.dispose();
  });

  it('shows none of them for a court whose file has only the sky, or on a phone that cannot carry the game\'s light', async () => {
    const width = spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    const shown = () => ['game-stars', 'game-stream', 'forge-lights'].map(name => draw(0).scene.getObjectByName(name));

    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    expect(gameSkyOf()).toBeDefined();
    expect(shown()).toEqual([undefined, undefined, undefined]);
    width.and.returnValue(390);
    expect(await scene.court(withEnvironment(wholeLook))).toBeTrue();
    expect(gameSkyOf()).toBeUndefined();
    expect(shown()).toEqual([undefined, undefined, undefined]);
    scene.dispose();
  });

  it('keeps what the map builds beyond the camera\'s far plane in the picture, with the game\'s sky: its own material, the far depth last', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    const height = replay.floor * metersPerFoot;
    gltf.nodes = [{ mesh: 0, name: 'near', translation: [3, height, 3] }, { mesh: 0, name: 'ring', translation: [0, height + 100000, 0] }];
    gltf.scenes[0].nodes = [0, 1];
    const far = (environment: unknown) => {
      gltf.scenes[0].extras = { environment };
      return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
    };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());

    expect(await scene.court(far({ ...gameSkyEnvironment, mapLighting: wholeLook.mapLighting }))).toBeTrue();

    const { camera } = draw(0);
    const near = named('real-court').getObjectByName('near') as Mesh, ring = named('real-court').getObjectByName('ring') as Mesh;
    const made = ring.material as unknown as { defines?: Record<string, unknown>, onBeforeCompile(shader: unknown, renderer: unknown): void };
    expect(ring.material).not.toBe(near.material);
    expect([ring.frustumCulled, ring.castShadow, near.frustumCulled, near.castShadow]).toEqual([false, false, true, true]);
    // The copy takes the sun's cascades like the rest, and sets its depth after all else its shader does
    expect(made.defines?.['USE_CSM']).toBe(1);
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: 'void main() {\n}', fragmentShader: '' };
    made.onBeforeCompile(shader, null);
    expect(shader.uniforms['farBias'].value).toBe(camera.near);
    expect(shader.vertexShader).toContain(FAR_DEPTH);
    // The fog's look over the scene, a second or so on, leaves the copy as it is: fogged once, with the first
    const fogged = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: '#include <worldpos_vertex>\nvoid main() {\n}', fragmentShader: '' };
    for (let frames = 0; frames < 60; frames++) draw();
    made.onBeforeCompile(fogged, null);
    expect(fogged.vertexShader.split('vGameFog = gameFog(')).toHaveSize(2);
    // Without the game's sky (a court with none) the far piece is a piece like the near one: they are drawn as one set
    expect(await scene.court(far(undefined))).toBeTrue();
    const plain = named('real-court').getObjectByName('near-near') as Mesh & { instanceMatrix: { count: number } };
    expect([plain.frustumCulled, plain.instanceMatrix.count, named('real-court').getObjectByName('ring')]).toEqual([true, 2, undefined]);
    scene.dispose();
  });

  it('lights the frame over the contact shading\'s depth where the renderer can copy it, what is beyond the far plane left out of it', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const gltf = JSON.parse(atob(triangle.split(',')[1])), height = replay.floor * metersPerFoot;
    gltf.nodes = [{ mesh: 0, name: 'near', translation: [3, height, 3] }, { mesh: 0, name: 'ring', translation: [0, height + 100000, 0] }];
    gltf.scenes[0].nodes = [0, 1];
    gltf.scenes[0].extras = { environment: { ...gameSkyEnvironment, mapLighting: wholeLook.mapLighting } };
    const { said, ahead } = compiling();
    said.done = true;
    let steps: string[] = [];
    const copying: FakeGraphics['graphics'] = async (THREE, canvas) => {
      const made = await ahead(THREE, canvas), own = made.renderer.render;
      return { ...made, renderer: { ...made.renderer, clear: () => undefined, copyTextureToTexture: () => { steps.push('copy'); }, render: (drawn: Object3D, camera: Camera) => {
        const names = drawn.children.map(part => part.name);
        if (names.includes('ring') || names.includes('near')) steps.push(names.filter(name => ['game-sky', 'near', 'ring'].includes(name)).join());
        own(drawn, camera);
      } } };
    };
    const told = log(), scene = await createReplayScene(sized(), replay, null, colors, none, told, copying);
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    expect(told.warn.calls.allArgs().map(args => (args[1] as { error?: string }).error)).toEqual([]);
    steps = [];
    draw();

    // The contact shading's near piece alone (what is far has none), its depth taken; then the frame, all of it
    expect(steps).toEqual(['near', 'copy', 'game-sky,near,ring']);
    scene.dispose();
  });

  it('keeps three.js\'s own sky and look for a file with the level\'s dws but not the game\'s grade table', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());

    expect(await scene.court(withEnvironment({ ...gameSkyEnvironment, display: undefined }))).toBeTrue();

    expect(gameSkyOf()).toBeUndefined();
    expect(draw(0).scene.background).toEqual(jasmine.objectContaining({ isTexture: true }));
    expect(frames[frames.length - 1]).toEqual({ scene: null, display: undefined });
    scene.dispose();
  });

  it('takes the game\'s sky away with the court it came with, and with the scene', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), targets());
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
    const material = (gameSkyOf() as unknown as { material: Texture }).material;
    const freed = jasmine.createSpy('dispose');
    material.addEventListener('dispose', freed);

    expect(await scene.court(triangle)).toBeTrue();

    expect(gameSkyOf()).toBeUndefined();
    expect(freed).toHaveBeenCalledTimes(1);
    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();
    const drawn = draw(0).scene;
    const again = jasmine.createSpy('dispose');
    (gameSkyOf() as unknown as { material: Texture }).material.addEventListener('dispose', again);
    scene.dispose();
    expect(drawn.getObjectByName('game-sky')).toBeUndefined();
    expect(again).toHaveBeenCalledTimes(1);
  });

  it('keeps the court\'s own sky, and says so, when the game\'s cannot be built', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const said = log();
    const scene = await createReplayScene(sized(), replay, null, colors, none, said, targets(true));

    expect(await scene.court(withEnvironment(gameSkyEnvironment))).toBeTrue();

    expect(gameSkyOf()).toBeUndefined();
    expect(draw(0).scene.background).toEqual(jasmine.objectContaining({ isTexture: true }));
    expect(said.warn).toHaveBeenCalledWith(jasmine.stringContaining('sky could not be built'), jasmine.any(Error));
    scene.dispose();
  });

  it('shows no sky in a scene made on the plain court, as after a lost context', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(draw(0).scene.background).toBeNull();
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

  for (const { screen, width, kept } of [
    { screen: 'a desktop', width: 1200, kept: 1024 },
    { screen: 'a phone', width: 390, kept: 256 },
  ]) {
    it(`scales the real court\'s pictures down to ${kept} on ${screen}: a whole map has hundreds of them`, async () => {
      spyOnProperty(window, 'innerWidth').and.returnValue(width);
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

      expect(await scene.court(texturedTriangle(2048))).toBeTrue();

      const mesh = named('real-court').children[0] as unknown as { material: { map: { image: { width: number } } } };
      expect(mesh.material.map.image.width).toBe(kept);
      scene.dispose();
    });
  }

  /** The first picture drawn on a mesh under `root`. */
  const firstPicture = (root: Object3D) => {
    let found: { image: { width: number }, anisotropy: number } | undefined;
    root.traverse(object => {
      if ((object as unknown as { isSprite?: boolean }).isSprite) return;
      const map = (object as unknown as { material?: { map?: { image: { width: number }, anisotropy: number } } }).material?.map;
      found ??= map ?? undefined;
    });
    return found!;
  };

  for (const { screen, width, kept } of [
    { screen: 'a desktop', width: 1200, kept: 2048 },
    { screen: 'a phone', width: 390, kept: 128 },
  ]) {
    it(`keeps a Spartan's pictures at most ${kept} on ${screen}: a desktop shows the light model's whole atlas`, async () => {
      spyOnProperty(window, 'innerWidth').and.returnValue(width);
      const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

      expect(await scene.spartan(0, texturedTriangle(4096))).toBeTrue();

      expect(firstPicture(named('player-0')).image.width).toBe(kept);
      scene.dispose();
    });
  }

  /** testArms with a picture `size` a side on every mesh. */
  const texturedArms = (size: number): string => {
    const gltf = JSON.parse(atob(testArms().split(',')[1]));
    const picture = document.createElement('canvas');
    picture.width = picture.height = size;
    gltf.images = [{ uri: picture.toDataURL('image/png') }];
    gltf.textures = [{ source: 0 }];
    gltf.materials = [{ pbrMetallicRoughness: { baseColorTexture: { index: 0 } } }];
    for (const mesh of gltf.meshes) for (const primitive of mesh.primitives) primitive.material = 0;
    return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
  };

  for (const { screen, width, kept } of [
    { screen: 'a desktop', width: 1200, kept: 4096 },
    { screen: 'a phone', width: 390, kept: 2048 },
  ]) {
    it(`keeps the first-person arms\' pictures at most ${kept} on ${screen}, as sharp at a slant as the GPU allows`, async () => {
      spyOnProperty(window, 'innerWidth').and.returnValue(width);
      const file = sampleReplayFile();
      file.lives[0] = { player: 0, t: [600, 1200], x: [0, 0], y: [0, 0], yaw: [0, 0] };
      // The arms are drawn while a weapon is in hand
      file.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }];
      const standing = readReplay(file);
      const scene = await createReplayScene(sized(), standing, null, colors, none, log(), graphics);
      expect(await scene.arms(0, texturedArms(4096))).toBeTrue();

      scene.look('first', 0);
      scene.show(momentsAt(standing, 800), null);
      const picture = firstPicture(draw().scene.getObjectByName('arms-0')!);

      expect(picture.image.width).toBe(kept);
      expect(picture.anisotropy).toBe(fakeAnisotropy);
      scene.dispose();
    });
  }

  it('keeps a Spartan\'s 2048 atlas on a desktop exactly as it came: not scaled again', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1200);
    const scale = spyOn(window, 'createImageBitmap').and.callThrough();
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.spartan(0, texturedTriangle(2048))).toBeTrue();

    expect(firstPicture(named('player-0')).image.width).toBe(2048);
    // The loader decodes it; nothing resizes it
    expect(scale.calls.all().some(call => (call.args[1] as ImageBitmapOptions | undefined)?.resizeWidth !== undefined)).toBeFalse();
    scene.dispose();
  });

  it('keeps a Spartan\'s pictures at 1024 on a desktop that says it has little memory: eight 2048 atlases would not fit', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1200);
    spyOnProperty(navigator as Navigator & { deviceMemory: number }, 'deviceMemory').and.returnValue(4);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.spartan(0, texturedTriangle(4096))).toBeTrue();

    expect(firstPicture(named('player-0')).image.width).toBe(1024);
    scene.dispose();
  });

  it('keeps a Spartan\'s pictures at 1024 on a desktop whose GPU takes no picture over 2048', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1200);
    const small: FakeGraphics['graphics'] = async (THREE, canvas) => ({ ...await graphics(THREE, canvas), gpu: { name: 'small', maxTextureSize: 2048 } });
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), small);

    expect(await scene.spartan(0, texturedTriangle(4096))).toBeTrue();

    expect(firstPicture(named('player-0')).image.width).toBe(1024);
    scene.dispose();
  });

  it('draws the Spartans\' and the real court\'s pictures as sharp at a slant as the GPU allows', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.spartan(0, texturedTriangle(64))).toBeTrue();
    expect(await scene.court(texturedTriangle(64))).toBeTrue();

    expect(firstPicture(named('player-0')).anisotropy).toBe(fakeAnisotropy);
    expect(firstPicture(named('real-court')).anisotropy).toBe(fakeAnisotropy);
    scene.dispose();
  });

  it('draws the real court\'s coatings on a desktop: the floor\'s tiles, which its baked picture is too small to hold', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1600);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.court(coatedTriangle(64))).toBeTrue();

    const court = named('real-court').children[0] as unknown as { material: { name: string, userData: Record<string, unknown> } };
    expect([court.material.name, court.material.userData['coated']]).toEqual(['floor|coating:0', true]);
    scene.dispose();
  });

  it('leaves a phone\'s real court baked, coatings or not', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(390);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.court(coatedTriangle(64))).toBeTrue();

    const court = named('real-court').children[0] as unknown as { material: { userData: Record<string, unknown> } };
    expect(court.material.userData['coated']).toBeUndefined();
    scene.dispose();
  });

  it('treats a touch screen as a phone whatever its width: a phone held sideways or a tablet keeps the small pictures', async () => {
    // An iPhone on its side is about 844 px wide, past the phone width, and its main pointer is a finger
    spyOnProperty(window, 'innerWidth').and.returnValue(844);
    spyOn(window, 'matchMedia').and.callFake(query => ({ matches: query === '(pointer: coarse)' }) as MediaQueryList);
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.court(texturedTriangle(2048))).toBeTrue();
    expect(await scene.spartan(0, texturedTriangle(2048))).toBeTrue();

    const court = named('real-court').children[0] as unknown as { material: { map: { image: { width: number } } } };
    expect(court.material.map.image.width).toBe(256);
    let spartan = 0;
    named('player-0').traverse(object => {
      const map = (object as unknown as { isSprite?: boolean, material?: { map?: { image: { width: number } } } });
      if (!map.isSprite && map.material?.map) spartan ||= map.material.map.image.width;
    });
    expect(spartan).toBe(128);
    scene.dispose();
  });

  it('logs once that the real court is shown, with the GPU and what the theater holds, to compare with the GPUs that lose it', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(390);
    const logged = log();
    // A browser that names no GPU
    const unnamed: FakeGraphics['graphics'] = async (THREE, canvas) => ({ ...await graphics(THREE, canvas), gpu: { name: null, maxTextureSize: 2048 } });
    const scene = await createReplayScene(sized(), replay, null, colors, none, logged, unnamed);

    expect(await scene.court(texturedTriangle(2048))).toBeTrue();
    // Another court later is not logged again
    expect(await scene.court(texturedTriangle(64))).toBeTrue();

    expect(logged.info).toHaveBeenCalledOnceWith('The theater shows the real court', undefined, jasmine.objectContaining({
      'gpu.name': 'unknown', 'gpu.max_texture_size': 2048, 'theater.phone_caps': true, 'theater.real_court': true, 'theater.spartans': 0,
    }));
    // The court's 2048 px picture kept at the phone's 256: 256 x 256 x 4 bytes and its mipmaps, a third more, to a tenth of a MB
    expect(logged.info.calls.mostRecent().args[2]!['theater.texture_mb']).toBe(Math.round(256 * 256 * 4 * 4 / 3 / 1048576 * 10) / 10);
    scene.dispose();
  });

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

  /** The triangle court with a rock the file itself places three times far off (EXT_mesh_gpu_instancing), and two old-format ones. */
  const instancedCourt = () => {
    const height = replay.floor * metersPerFoot;
    const bytes = new Uint8Array(new Float32Array([0, 0, 0, 1, 0, 0, 0, 1, 0, 400, height, 0, -400, height, 0, 0, height, 400]).buffer);
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.extensionsUsed = ['EXT_mesh_gpu_instancing'];
    gltf.accessors.push({ bufferView: 0, byteOffset: 36, componentType: 5126, count: 3, type: 'VEC3' });
    gltf.bufferViews = [{ buffer: 0, byteLength: 72 }];
    gltf.buffers = [{ byteLength: 72, uri: `data:application/octet-stream;base64,${btoa(String.fromCodePoint(...bytes))}` }];
    gltf.nodes = [
      { mesh: 0, name: 'placed', extensions: { EXT_mesh_gpu_instancing: { attributes: { TRANSLATION: 1 } } } },
      { mesh: 0, name: 'old', translation: [0, height, -400] }, { mesh: 0, name: 'old-b', translation: [0, height, -420] },
    ];
    gltf.scenes[0].nodes = [0, 1, 2];
    return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
  };

  it('keeps the far objects a court file already instanced as they are, beside the manual instancing of an old one\'s', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.court(instancedCourt())).toBeTrue();

    const court = named('real-court');
    const placed = court.getObjectByName('placed') as unknown as { isInstancedMesh: boolean, count: number, boundingSphere: unknown };
    expect([placed.isInstancedMesh, placed.count]).toEqual([true, 3]);
    expect(placed.boundingSphere).not.toBeNull();
    // Not instanced a second time; the two old-format ones are, as before
    expect(court.getObjectByName('far-placed')).toBeUndefined();
    expect((court.getObjectByName('far-old') as unknown as { count: number }).count).toBe(2);
    scene.dispose();
  });

  it('frees the instanced meshes of a court with the court', async () => {
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.court(instancedCourt())).toBeTrue();
    const placed = named('real-court').getObjectByName('placed')!;
    const freed = spyOn(placed as unknown as { dispose(): void }, 'dispose').and.callThrough();

    scene.dispose();

    expect(freed).toHaveBeenCalledTimes(1);
  });

  it('reads the geometry of a court compressed with meshopt', async () => {
    const decoder = spyOn(GLTFLoader.prototype, 'setMeshoptDecoder').and.callThrough();

    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(decoder).toHaveBeenCalledOnceWith(jasmine.objectContaining({ decodeGltfBuffer: jasmine.any(Function) }));
    scene.dispose();
  });

  it('does not draw again a picture of the court that is already small enough', async () => {
    const drawn = spyOn(window, 'createImageBitmap').and.callThrough();
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);

    expect(await scene.court(texturedTriangle(128))).toBeTrue();

    // The loader decodes the picture; nothing resizes it
    expect(drawn.calls.allArgs().filter(([, options]) => (options as { resizeWidth?: number } | undefined)?.resizeWidth !== undefined)).toEqual([]);
    const mesh = named('real-court').children[0] as unknown as { material: { map: { image: { width: number } } } };
    expect(mesh.material.map.image.width).toBe(128);
    scene.dispose();
  });

  it('draws near pieces of one shape and material as one set, and hides the one of them that stands in the way', async () => {
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    const wall = (x: number, z: number) => ({ ...gltf.nodes[0], name: 'wall', translation: [x, replay.floor * metersPerFoot, z], scale: [1, 3, 1] });
    // One on the near side of the middle, the other far aside of the view's way
    gltf.nodes = [wall(-0.5, 2), wall(-14, -2)];
    gltf.scenes[0].nodes = [0, 1];
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    const set = () => (draw().scene.getObjectByName('near-wall') as unknown as { count: number }).count;
    scene.look('top', null);
    const above = set();
    scene.look('orbit', null);
    const aside = set();
    expect([above, aside]).toEqual([2, 1]);
    scene.dispose();
  });

  it('hides a wall of the real court that stands between the camera and the court, and shows it again from above', async () => {
    // The triangle as a wall 3 m high on the near side of the middle, at the floor's height in the film
    const gltf = JSON.parse(atob(triangle.split(',')[1]));
    gltf.nodes[0] = { ...gltf.nodes[0], name: 'wall', translation: [-0.5, replay.floor * metersPerFoot, 2], scale: [1, 3, 1] };
    const scene = await createReplayScene(sized(), replay, null, colors, none, log(), graphics);
    expect(await scene.court('data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf)))).toBeTrue();

    // Hidden from the camera alone: it stays in the scene, and the sun's maps, which look at its own layer, still have it
    const wall = () => {
      const { scene: drawn, camera } = draw(), part = drawn.getObjectByName('wall')!;
      return { seen: part.layers.test(camera.layers), casts: part.visible && (part.layers.isEnabled(0) || part.layers.isEnabled(HIDDEN_LAYER)) };
    };
    // From the side the camera looks through it at the middle
    expect(wall()).toEqual({ seen: false, casts: true });
    scene.look('top', null);
    expect(wall()).toEqual({ seen: true, casts: true });
    // Flown freely the camera is in the map: from the side again, the wall is part of the view
    scene.look('orbit', null);
    expect(wall()).toEqual({ seen: false, casts: true });
    scene.look('free', null);
    expect(wall()).toEqual({ seen: true, casts: true });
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
    // Recorded, it is drawn all the same
    scene.drawUnseen(true);
    expect(fake.loop).not.toBeNull();
    scene.drawUnseen(false);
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

  it('stops and says so when the browser takes its WebGL away, and logs the GPU and what the theater held', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(1200);
    const lost = jasmine.createSpy('lost');
    const canvas = sized();
    const logged = log();
    const scene = await createReplayScene(canvas, replay, null, colors, lost, logged, graphics);
    expect(await scene.spartan(0, texturedTriangle(512))).toBeTrue();

    const event = new Event('webglcontextlost', { cancelable: true });
    canvas.dispatchEvent(event);

    expect(lost).toHaveBeenCalledTimes(1);
    expect(logged.warn).toHaveBeenCalledOnceWith('The theater lost its WebGL', undefined, jasmine.objectContaining({
      'gpu.name': fakeGpu.name, 'gpu.max_texture_size': fakeGpu.maxTextureSize, 'screen.width': 1200, 'theater.phone_caps': false,
      'theater.spartans': 1, 'theater.real_court': false,
    }));
    expect(logged.warn.calls.mostRecent().args[2]!['theater.texture_mb']).toBeGreaterThan(0);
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

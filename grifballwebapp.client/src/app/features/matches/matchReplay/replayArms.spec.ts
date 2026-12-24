import type { Object3D, PerspectiveCamera } from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { aimOf } from './replayCamera';
import { aimQuaternion, createFirstPersonArms, eyeToCamera, FirstPersonArms, FirstPersonPose } from './replayArms';
import { testArms, testClips, testFirstPersonClips } from './replayArms.testing';
import { triangle } from '@shared/testing/spartanModels';

describe('createFirstPersonArms', () => {
  let THREE: typeof import('three');
  let arms: FirstPersonArms;
  let camera: PerspectiveCamera;
  let warn: jasmine.Spy;

  beforeAll(async () => { THREE = await import('three'); });

  beforeEach(() => {
    const loader = new GLTFLoader();
    warn = jasmine.createSpy('warn');
    arms = createFirstPersonArms(THREE, url => loader.loadAsync(url), { warn });
    camera = new THREE.PerspectiveCamera(48, 16 / 9, 0.2, 100);
  });

  afterEach(() => arms.dispose());

  /** A pose of player 7 holding the hammer, their eye at (1, 2, 3) looking along +x (yaw 0), level. */
  const posed = (more: Partial<FirstPersonPose> = {}): FirstPersonPose =>
    ({ player: 7, weapon: 'hammer', layers: [{ clip: 'hold', weight: 1, time: 0, additive: false }], ball: false, eye: [1, 2, 3], yaw: 0, pitch: 0, ...more });
  const part = (name: string): Object3D => arms.scene.getObjectByName(name)!;
  const at = (object: Object3D) => object.getWorldPosition(new THREE.Vector3()).toArray();
  const near = (got: number[], want: number[], digits = 5) => got.forEach((value, i) => expect(value).withContext(`[${i}]`).toBeCloseTo(want[i], digits));

  it('puts the camera at the player\'s eye, looking where they aim, upright, with their own arms drawn there', async () => {
    expect(await arms.arms(7, testArms())).toBeTrue();
    expect(await arms.clips('hammer', testFirstPersonClips())).toBeTrue();

    expect(arms.pose(posed(), camera)).toBeTrue();

    near(camera.position.toArray(), [1, 2, 3]);
    near(camera.getWorldDirection(new THREE.Vector3()).toArray(), aimOf(0, 0));
    near(new THREE.Vector3(0, 1, 0).applyQuaternion(camera.quaternion).toArray(), [0, 1, 0]);
    // The eye bone is where the camera is: the arms hang about it
    near(at(part('b_camera_control')), [1, 2, 3]);
    expect(part('arms-7').visible).toBeTrue();
    // Turned and looking up, the camera still looks where they aim
    arms.pose(posed({ yaw: 1, pitch: 0.4 }), camera);
    near(camera.getWorldDirection(new THREE.Vector3()).toArray(), aimOf(1, 0.4));
    near(camera.position.toArray(), [1, 2, 3]);
  });

  it('follows the eye bone as the clips move it: a strike\'s own camera motion', async () => {
    await arms.arms(7, testArms());
    await arms.clips('hammer', testFirstPersonClips());

    arms.pose(posed({ layers: [{ clip: 'melee_strike_1', weight: 1, time: 1, additive: false }] }), camera);

    // The strike lifts the eye half a unit of the rig, which is scaled 2: a meter up from where they stand to see
    near(camera.position.toArray(), [1, 3, 3]);
    // And swings the weapon root along: 0.9 of the rig from where it is held
    const root = at(part('b_c_root'));
    arms.pose(posed(), camera);
    expect(Math.abs(root[2] - at(part('b_c_root'))[2])).toBeCloseTo(1.8, 5);
  });

  it('adds an overlay over the pose as its difference from the rest pose', async () => {
    await arms.arms(7, testArms());
    await arms.clips('hammer', testFirstPersonClips());
    arms.pose(posed(), camera);
    const held = part('b_c_root').position.clone();

    arms.pose(posed({ layers: [{ clip: 'hold', weight: 1, time: 0, additive: false }, { clip: 'moving', weight: 0.5, time: 0.5, additive: true }] }), camera);

    near(part('b_c_root').position.toArray(), [held.x, held.y + 0.1, held.z]);
    // A clip the file lacks plays nothing
    expect(arms.pose(posed({ layers: [{ clip: 'nope', weight: 1, time: 0, additive: false }, { clip: 'hold', weight: 1, time: 0, additive: false }] }), camera)).toBeTrue();
    near(part('b_c_root').position.toArray(), held.toArray());
  });

  it('shows the weapon in hand and no other, and the ball in a carrier\'s hands at its own size', async () => {
    await arms.arms(7, testArms());
    await arms.clips('hammer', testFirstPersonClips());
    const ball = new THREE.Mesh(new THREE.SphereGeometry(0.15));
    ball.name = 'test-ball';
    arms.ballModel(ball);
    const scaleOf = (name: string) => part(name).scale.x;

    arms.pose(posed(), camera);
    expect([part('weaponGravity_Hammer').visible, scaleOf('weaponGravity_Hammer'), part('weaponEnergy_Sword').visible]).toEqual([true, 1, false]);
    expect(part('first-person-ball').visible).toBeFalse();

    arms.pose(posed({ weapon: 'sword' }), camera);
    expect([part('weaponGravity_Hammer').visible, part('weaponEnergy_Sword').visible]).toEqual([false, true]);

    arms.pose(posed({ weapon: 'ball', ball: true }), camera);
    expect([part('weaponGravity_Hammer').visible, part('weaponEnergy_Sword').visible]).toEqual([false, false]);
    const hung = part('first-person-ball');
    expect(hung.visible).toBeTrue();
    // Hung from the weapon root, at the ball's own size whatever the rig's scale
    expect(hung.parent!.name).toBe('b_c_root');
    near(hung.getWorldScale(new THREE.Vector3()).toArray(), [1, 1, 1]);
    near(at(hung), at(part('b_c_root')));
    // The ball taken away, it is not hung
    arms.ballModel(null);
    expect(arms.scene.getObjectByName('first-person-ball')).toBeUndefined();
  });

  it('stands in another class\'s hold until a class\'s own clips come, and at rest without any', async () => {
    await arms.arms(7, testArms());
    expect(arms.pose(posed({ weapon: 'sword', layers: [{ clip: 'melee_lunge', weight: 1, time: 0, additive: false }] }), camera)).toBeTrue();
    // No clips: the arms as loaded, the eye at the player's
    near(camera.position.toArray(), [1, 2, 3]);
    expect(arms.facts('sword')).toBeNull();

    await arms.clips('hammer', testFirstPersonClips());
    arms.pose(posed({ weapon: 'sword', layers: [{ clip: 'melee_strike_1', weight: 1, time: 1, additive: false }] }), camera);
    // The hammer's hold, not the strike asked of the sword's clips
    near(camera.position.toArray(), [1, 2, 3]);
    near(part('b_c_root').position.toArray(), [0, 0, 0.1]);
    expect(arms.facts('hammer')!.get('melee_strike_1')).toEqual({ duration: 1, layer: 'base' });
  });

  it('draws the arms over the court with the depth cleared, through a camera whose near plane is a centimeter away', async () => {
    await arms.arms(7, testArms());
    const drawn: { scene: unknown, camera: PerspectiveCamera, autoClear: boolean }[] = [];
    const renderer = {
      autoClear: true,
      clearDepth: jasmine.createSpy('clearDepth'),
      render(scene: unknown, through: unknown) { drawn.push({ scene, camera: through as PerspectiveCamera, autoClear: this.autoClear }); },
      getPixelRatio: () => 1, setSize: () => undefined, setAnimationLoop: () => undefined,
    };

    expect(arms.draw(renderer, camera)).toBeFalse();
    expect(drawn).toEqual([]);

    arms.pose(posed(), camera);
    // As far aside in the pixel as the court is drawn
    camera.projectionMatrix.elements[8] = 0.003;
    expect(arms.draw(renderer, camera)).toBeTrue();
    expect(drawn[0].camera.projectionMatrix.elements[8]).toBeCloseTo(0.003, 9);
    expect(renderer.clearDepth).toHaveBeenCalledTimes(1);
    expect(drawn).toHaveSize(1);
    expect(drawn[0].scene).toBe(arms.scene);
    expect(drawn[0].autoClear).toBeFalse();
    expect(renderer.autoClear).toBeTrue();
    expect(drawn[0].camera.near).toBeCloseTo(0.01, 6);
    expect([drawn[0].camera.fov, drawn[0].camera.aspect]).toEqual([camera.fov, camera.aspect]);
    near(drawn[0].camera.position.toArray(), camera.position.toArray());

    arms.hide();
    arms.draw(renderer, camera);
    expect(drawn).toHaveSize(1);
    expect(part('arms-7').visible).toBeFalse();
  });

  it('poses nobody whose arms have not come, and hides those shown before', async () => {
    await arms.arms(7, testArms());
    arms.pose(posed(), camera);

    expect(arms.pose(posed({ player: 8 }), camera)).toBeFalse();
    expect(part('arms-7').visible).toBeFalse();
    expect(arms.has(7)).toBeTrue();
    expect(arms.has(8)).toBeFalse();
  });

  it('refuses arms without an eye, or a file it cannot read, and clips with none', async () => {
    expect(await arms.arms(7, testArms(false))).toBeFalse();
    expect(await arms.arms(7, 'data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
    expect(await arms.clips('hammer', triangle)).toBeFalse();
    expect(await arms.clips('hammer', 'data:model/gltf+json;base64,bm9wZQ==')).toBeFalse();
    expect(warn).toHaveBeenCalledTimes(3);
    expect(arms.has(7)).toBeFalse();
  });

  it('leaves out overlays when the file has no rest pose to add them to', async () => {
    // And a clip the file says nothing of is a whole pose as long as its keys
    const unsaid = { name: 'ready', extras: undefined as unknown as Record<string, unknown>, moves: { b_c_root: { times: [0, 0.5], values: [0, 0, 0, 0, 0, 1] } } };
    expect(await arms.clips('ball', testFirstPersonClips([...testClips.filter(clip => clip.name !== 'rest'), unsaid]))).toBeTrue();
    expect([...arms.facts('ball')!.keys()]).toEqual(['hold', 'melee_strike_1', 'ready']);
    expect(arms.facts('ball')!.get('ready')).toEqual({ duration: 0.5, layer: 'base' });
  });

  it('keeps the arms of the last few players looked through, the same file loaded once', async () => {
    const load = jasmine.createSpy('load').and.callFake((url: string) => new GLTFLoader().loadAsync(url));
    const kept = createFirstPersonArms(THREE, load, { warn });
    for (const player of [1, 2, 3, 4, 5]) expect(await kept.arms(player, testArms())).toBeTrue();
    expect([1, 2, 3, 4, 5].map(player => kept.has(player))).toEqual([false, true, true, true, true]);
    // The arms looked through now are kept whatever came after: the next oldest go
    kept.pose(posed({ player: 2 }), camera);
    expect(await kept.arms(6, testArms())).toBeTrue();
    expect([2, 3, 6].map(player => kept.has(player))).toEqual([true, false, true]);
    expect(await kept.arms(5, testArms())).toBeTrue();
    expect(load).toHaveBeenCalledTimes(6);
    // A newer render of theirs takes the older one's place
    expect(await kept.arms(5, testArms() + '#new')).toBeTrue();
    expect(kept.scene.children.filter(child => child.name === 'arms-5')).toHaveSize(1);
    kept.dispose();
    expect(await kept.arms(9, testArms())).toBeFalse();
    expect(await kept.clips('hammer', testFirstPersonClips())).toBeFalse();
  });

  it('shows a player\'s arms only once what is to be done with them is, and lets go of those it was done too late for', async () => {
    const waiting: { arms: Object3D, done(): void }[] = [], until = async (count: number) => { for (let i = 0; i < 200 && waiting.length < count; i++) await new Promise(settle => setTimeout(settle, 5)); };
    const kept = createFirstPersonArms(THREE, url => new GLTFLoader().loadAsync(url), { warn }, undefined, given => new Promise<void>(done => { waiting.push({ arms: given, done }); }));

    const coming = kept.arms(7, testArms());
    await until(1);
    expect(waiting[0].arms.name).toBe('arms-7');
    expect(kept.has(7)).toBeFalse();
    expect(kept.pose(posed(), camera)).toBeFalse();
    waiting[0].done();
    expect(await coming).toBeTrue();
    expect(kept.scene.children).toContain(waiting[0].arms);
    expect(kept.pose(posed(), camera)).toBeTrue();

    // A newer render's, asked for twice: the last to be ready stays, alone
    const twice = [kept.arms(7, testArms() + '#new'), kept.arms(7, testArms() + '#new')];
    await until(3);
    for (const { done } of waiting.slice(1)) done();
    expect(await Promise.all(twice)).toEqual([true, true]);
    expect(kept.scene.children.filter(child => child.name === 'arms-7')).toHaveSize(1);

    const late = kept.arms(8, testArms());
    await until(4);
    kept.dispose();
    waiting[3].done();
    expect(await late).toBeFalse();
    expect(kept.scene.getObjectByName('arms-8')).toBeUndefined();
  });

  it('turns the eye bone into a camera that looks along its +X with its +Z up', () => {
    const turn = eyeToCamera(THREE);
    near(new THREE.Vector3(0, 0, -1).applyQuaternion(turn).toArray(), [1, 0, 0]);
    near(new THREE.Vector3(0, 1, 0).applyQuaternion(turn).toArray(), [0, 0, 1]);
    near(new THREE.Vector3(0, 0, -1).applyQuaternion(aimQuaternion(THREE, Math.PI / 2, 0)).toArray(), aimOf(Math.PI / 2, 0));
  });
});

import * as THREE from 'three';
import { behindUniforms } from './gameSoftEdges';
import { kickCamera, shakeOf } from './gameGoalAir';
import { bornSpark, GoalSparks, sparkSize, SPARK_STEP, sparksOf, stepSpark, swirl } from './gameGoalSparks';
import { cameraInput, ExplosionSystem, gameGoalExplosion, GoalExplosion, particlesOf, readGoalExplosion, versionOf } from './gameGoalExplosion';
import { always, growing, model, pictures, shower, system } from './gameGoalExplosion.testing';

const environment = (over: Record<string, unknown> = {}, own: Record<string, string> = pictures) => ({ effects: { unitMeters: 3, models: { goalExplosion: { ...model, ...over } }, modelPictures: own } });
const read = (over: Partial<ExplosionSystem> = {}): GoalExplosion => readGoalExplosion(environment({ systems: [{ ...system, ...over }] }))!;
const now = (since: number) => ({ seed: 9, since, at: [0, 0, 0] as [number, number, number] });

describe('gameGoalExplosion', () => {
  it('reads the court file\'s explosion with its pictures, and none that it could not draw', () => {
    const explosion = readGoalExplosion(environment())!;
    expect([explosion.unitMeters, explosion.systems[0].pictures, explosion.flash.pictures.palette]).toEqual([3, { base: 'data:1', palette: 'data:2', flow: 'data:3' }, 'data:2']);
    expect(readGoalExplosion(environment({ systems: [] }))).toBeNull();
    expect(readGoalExplosion(environment({}, { 1: 'data:1' }))).toBeNull();
    expect(readGoalExplosion(null)).toBeNull();
    // What a file has no pictures of is left out alone
    const less = readGoalExplosion(environment({}, { 1: 'data:1', 2: 'data:2', 3: 'data:3' }))!;
    expect([less.sparks, less.flare !== undefined]).toEqual([[], true]);
  });

  it('takes the camera\'s distance over the effect\'s own scale', () => {
    expect([2, 102, 202, 900, 0].map(units => cameraInput(read(), units))).toEqual([0, 0.5, 1, 1, 0]);
  });

  it('moves a particle by its speed x the scale, the way the effect faces', () => {
    const [one] = particlesOf(read(), 0, now(0.5), 0, 0);
    // The map's -y is the scene's +z
    expect(one.at[0]).toBeCloseTo(0);
    expect(one.at[1]).toBeCloseTo(0.2);
    expect(one.at[2]).toBeCloseTo(2 * 0.5 * 4);
    // Size x its curve x the scale
    expect([one.width, one.height]).toEqual([1.5 * 0.5 * 4, 1.5 * 0.5 * 4 * 0.5]);
    expect(particlesOf(read(), 0, now(1), 0, 0)).toEqual([]);
  });

  it('slows it by its drag, and lets it rise where its gravity is less than none', () => {
    const [slowed] = particlesOf(read({ drag: 4 }), 0, now(0.5), 0, 0);
    expect(slowed.at[2]).toBeCloseTo(2 * (1 - Math.exp(-2)) / 4 * 4);
    const [risen] = particlesOf(read({ gravity: always(-0.5) }), 0, now(0.5), 0, 0);
    expect(risen.at[1]).toBeCloseTo(0.2 + 0.5 * 4 * 0.5 ** 2 / 2 * 4);
  });

  it('starts them on a ring across that way, each going out from its middle', () => {
    for (const p of particlesOf(read({ radius: always(1), angle: always(90), count: always(6) }), 0, now(0.25), 0, 0)) {
      expect(p.at[2]).toBeCloseTo(0);
      expect(Math.hypot(p.at[0], p.at[1] - 0.2)).toBeCloseTo(4 + 2 * 0.25 * 4);
    }
  });

  it('has as many as the camera was near when it began, and no more than its most', () => {
    const many = read({ count: growing(0, 10, 'camera'), most: 8 });
    expect([0, 0.35, 1].map(born => particlesOf(many, 0, now(0.1), born, 0).length)).toEqual([0, 3, 8]);
  });

  it('gives the layers that share a seed the same numbers, and the others their own', () => {
    const ranged = { rotation: { ...growing(0, 1, 'random'), by: 4 } };
    const turns = (synchronized: boolean) => {
      const explosion = readGoalExplosion(environment({ systems: [{ ...system, ...ranged, synchronized }, { ...system, ...ranged, synchronized }] }))!;
      return [0, 1].map(layer => particlesOf(explosion, layer, now(0.1), 0, 0)[0].turn);
    };
    expect(turns(true)[0]).toBe(turns(true)[1]);
    expect(turns(false)[0]).not.toBe(turns(false)[1]);
  });

  const built = (over: Record<string, unknown> = {}) => gameGoalExplosion(THREE, readGoalExplosion(environment(over))!, () => new THREE.Texture(), { behind: behindUniforms(THREE), exposed: { value: 1 }, perGameValue: 2 });
  const eye = new THREE.Vector3(0, 6, 90);

  it('shows the explosion with its light, wave, glint and sparks, and nothing when it is over', () => {
    const explosions = built(), lamp = explosions.group.getObjectByName('goal-light') as THREE.PointLight, flare = explosions.group.getObjectByName('goal-flare')!;
    const drawn = (name: string) => ((explosions.group.getObjectByName(name) as THREE.Mesh).geometry as THREE.InstancedBufferGeometry).instanceCount;
    expect(lamp.intensity).toBe(0);

    explosions.show([now(0.05)], eye);

    expect([drawn('goal-fire'), drawn('goal-sparks'), flare.visible, explosions.over.any()]).toEqual([2, 5, true, true]);
    expect(lamp.intensity).toBeCloseTo(0.6 * 0.5 * (1 - 0.025) * 16 * 0.4 * 2 * 3.048 ** 2, 3);
    expect(lamp.distance).toBeCloseTo(15 * (1 - 0.025) * 4 * 3, 1);

    explosions.show([], eye);

    expect([drawn('goal-fire'), drawn('goal-sparks'), flare.visible, explosions.over.any(), lamp.intensity]).toEqual([0, 0, false, false, 0]);
    explosions.dispose();
  });

  it('draws smoke over what is behind it, jets along their flight, and embers the marker\'s own way, without what a file leaves out', () => {
    const smoke = { ...system, name: 'smoke', pictures: { base: '1', palette: null, flow: null }, levels: null, solidRed: true, blend: 'over' as const, color: 'secondary' as const, billboard: 'flight' as const, edge: [15, 20], mirrored: [true, true], count: always(12) };
    const embers = { ...shower, name: 'embers', turned: false, near: null, cameraRange: [1, 15], starts: [0, 0, 1] };
    const explosions = built({ systems: [smoke], sparks: [embers], light: undefined, wave: undefined, flare: undefined });
    explosions.show([now(0.2)], eye);

    const drawn = <T extends THREE.BufferGeometry = THREE.BufferGeometry>(name: string) => explosions.group.getObjectByName(name) as THREE.Mesh<T, THREE.ShaderMaterial>;
    expect(drawn('goal-smoke').material.blending).toBe(THREE.NormalBlending);
    expect(Object.keys(drawn('goal-smoke').material.defines!)).toEqual(['FLIGHT', 'EDGE', 'SOLID_RED']);
    // Each mirrored its own way
    expect(new Set((drawn('goal-smoke').geometry.getAttribute('shape').array as Float32Array).filter((_, i) => i % 4 === 3)).size).toBeGreaterThan(1);
    // Over the time they have had, the embers have gone the way the explosion faces: the scene's +z
    const embersNow = drawn('goal-embers').geometry.getAttribute('center').array as Float32Array;
    const meant = [...embersNow].slice(0, 15).filter((_, i) => i % 3 === 2).reduce((sum, z) => sum + z / 5, 0);
    expect(meant).toBeGreaterThan(5);
    expect(explosions.over.any()).toBeFalse();
    explosions.over.draw({ autoClear: true, render: () => fail('nothing to draw') }, new THREE.PerspectiveCamera(), new THREE.Texture());
    explosions.dispose();
  });

  it('draws the wave over the picture so far, with the camera\'s own lens', () => {
    const explosions = built(), camera = new THREE.PerspectiveCamera(60, 2), so = new THREE.Texture(), renderer = { autoClear: true, render: jasmine.createSpy('render') };
    explosions.show([now(0.05)], eye);

    explosions.over.draw(renderer, camera, so);

    const dome = (renderer.render.calls.mostRecent().args[0] as THREE.Scene).getObjectByName('goal-wave') as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    expect(dome.material.uniforms['seen'].value).toBe(so);
    expect(dome.material.uniforms['lens'].value.y).toBeCloseTo(1 / Math.tan(Math.PI / 6));
    expect(renderer.autoClear).toBeTrue();
    explosions.dispose();
  });

  it('blurs the picture toward where it is seen and turns it to its color, less the later, and the other way when it is behind', () => {
    const explosions = built(), camera = new THREE.PerspectiveCamera(60, 2), renderer = { autoClear: true, render: jasmine.createSpy('render') }, so = new THREE.Texture();
    camera.position.copy(eye);
    camera.lookAt(0, 0.6, 0);
    camera.updateMatrixWorld();
    expect(explosions.wash(camera).share).toBe(0);
    expect(explosions.blur.any()).toBeFalse();
    explosions.show([now(0)], eye);

    const { color, share } = explosions.wash(camera);
    explosions.blur.draw(renderer, so);

    const { material } = (renderer.render.calls.mostRecent().args[0] as THREE.Scene).getObjectByName('goal-blur') as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    const { seen, blur, middle } = material.uniforms;
    expect(color).toEqual([0.6, 0.3, 0.1]);
    expect(share).toBeGreaterThan(0.3);
    expect(blur.value).toBeCloseTo(share / 0.5 * 0.7);
    expect(seen.value).toBe(so);
    // The marker, in the middle of the picture (one pixel wide here)
    expect((middle.value as THREE.Vector2).toArray().map(v => +v.toFixed(3))).toEqual([0.5, 0.5]);
    explosions.show([now(0.2)], eye);
    expect(explosions.wash(camera).share).toBeCloseTo(share / 2);
    camera.rotateY(Math.PI);
    camera.updateMatrixWorld();
    explosions.wash(camera);
    expect(blur.value).toBeLessThan(0);
    explosions.show([now(0.4)], eye);
    expect(explosions.wash(camera).share).toBe(0);
    explosions.dispose();
    const plain = built({ screen: undefined });
    plain.show([now(0)], eye);
    expect([plain.wash(camera).share, plain.blur.any()]).toEqual([0, false]);
    plain.blur.draw({ autoClear: true, render: () => fail('nothing to draw') }, so);
    plain.dispose();
  });

  it('plays the version for how far the camera is: less of it the farther', () => {
    const versions = [0, 20, 40, 120];
    expect([0, 19.9, 20, 45, 119, 120].map(units => versionOf({ versions }, units))).toEqual([0, 0, 1, 2, 2, -1]);
    expect(versionOf({}, 500)).toBe(0);
    const near = { ...system, name: 'near', versions: [0, 1] }, always = { ...system, name: 'always', versions: [0, 2] };
    const seen = (units: number) => {
      const explosions = built({ versions, systems: [near, always] }), far = new THREE.Vector3(0, 0, units * 3);
      explosions.show([now(0.05)], far);
      const count = (name: string) => (explosions.group.getObjectByName(name) as THREE.Mesh<THREE.InstancedBufferGeometry>).geometry.instanceCount;
      const found = [count('goal-near') > 0, count('goal-always') > 0, explosions.group.getObjectByName('goal-flash')!.visible, explosions.over.any(), count('goal-sparks') > 0, explosions.kick(far, new THREE.Vector3(0, 0, -1)).turns > 0];
      explosions.dispose();
      return found;
    };
    expect(seen(10)).toEqual([true, true, true, true, true, true]);
    expect(seen(25)).toEqual([true, true, true, true, false, false]);
    expect(seen(50)).toEqual([false, true, false, false, false, false]);
    expect(seen(130)).toEqual([false, false, false, false, false, false]);
  });

  it('kicks the camera less the farther, later and more off its aim it is', () => {
    const explosions = built(), aim = new THREE.Vector3(0, 0, -1);
    expect(explosions.kick(eye, aim)).toEqual({ moves: 0, turns: 0 });
    explosions.show([now(0)], eye);
    const { moves, turns } = explosions.kick(eye, aim);
    expect(turns).toBeGreaterThan(0);
    expect(turns).toBeLessThan(0.01);
    expect(moves).toBeCloseTo(turns * 3);
    const { shake } = readGoalExplosion(environment())!;
    expect([shakeOf(shake!, 4, 0, 20, 0), shakeOf(shake!, 4, 0.5, 20, 0), shakeOf(shake!, 4, 0, 41, 0), shakeOf(shake!, 4, 1, 0, 0)]).toEqual([0.5, 0.25, 0, 0]);
    expect(shakeOf({ ...shake!, byAngle: growing(1, 0) }, 4, 0, 0, Math.PI / 2)).toBeCloseTo(0.5);
    const calm = built({ shake: undefined });
    calm.show([now(0)], eye);
    expect(calm.kick(eye, aim).turns).toBe(0);
    explosions.dispose();
    calm.dispose();
  });
});

describe('kickCamera', () => {
  it('moves and turns it no further than it is told to, and puts it back', () => {
    const camera = new THREE.PerspectiveCamera(), aim = () => camera.getWorldDirection(new THREE.Vector3());
    camera.position.set(1, 2, 3);
    const back = kickCamera(THREE, camera, { moves: 0.5, turns: 0.01 }, 7);
    expect(camera.position.distanceTo(new THREE.Vector3(1, 2, 3))).toBeCloseTo(0.5);
    expect(camera.quaternion.angleTo(new THREE.Quaternion())).toBeCloseTo(0.01);
    back();
    expect([camera.position.toArray(), camera.quaternion.toArray()]).toEqual([[1, 2, 3], [0, 0, 0, 1]]);
    kickCamera(THREE, camera, { moves: 0, turns: 0 }, 7)();
    expect(aim().z).toBe(-1);
  });
});

describe('gameGoalSparks', () => {
  const world = { scale: 4, gravity: 4, up: [0, 0, 1] as [number, number, number] };

  it('starts each on the shell, going out from it and the way they all go', () => {
    const spark = bornSpark(shower, 3, 0, 4), out = Math.hypot(...spark.at);
    expect(out).toBeCloseTo(0.5 * 4);
    spark.going.forEach((v, axis) => expect(v).toBeCloseTo((spark.at[axis] / out + shower.starts[axis]) * 5));
    expect(spark.lifetime).toBeGreaterThanOrEqual(4);
    expect(spark.lifetime).toBeLessThanOrEqual(6);
  });

  const flying = (over: Partial<GoalSparks>, going: [number, number, number], floor = 100) => {
    const spark = { ...bornSpark(shower, 3, 0, 4), at: [0, 0, 0] as [number, number, number], going };
    stepSpark({ ...shower, ...over }, spark, world, floor);
    return spark;
  };

  it('moves it by its speed x the scale, pulled by half its gravity, held by the air and stilled by it', () => {
    expect(flying({}, [6, 0, 0]).at[0]).toBeCloseTo(6 * SPARK_STEP * 4);
    expect(flying({ gravity: 1 }, [6, 0, 0]).going[2]).toBeCloseTo(-2 * SPARK_STEP);
    expect(flying({ air: 0.5 }, [6, 0, 0]).going[0]).toBeCloseTo(6 - 36 * SPARK_STEP * 0.5 * 0.5);
    expect(flying({ wind: 1 }, [6, 0, 0]).going[0]).toBeCloseTo(6 * (1 - SPARK_STEP));
  });

  it('bounces it off the ground, slower, once it is old enough', () => {
    const young = flying({}, [3, 0, -6], 0.1);
    expect([young.bounces, young.going[2]]).toEqual([0, -6]);
    const old = flying({ bounceAfter: 0 }, [3, 0, -6], 0.1);
    expect([old.bounces, old.going]).toEqual([1, [1.5, 0, 3]]);
  });

  it('swirls it by a smooth noise that leans no way over all', () => {
    const [x, y, z] = [2011.31, 2010.7, 2011.05], near = swirl(x, y, z), beside = swirl(x + 1e-4, y, z), sum = [0, 0, 0];
    near.forEach((v, axis) => expect(Math.abs(v - beside[axis])).toBeLessThan(1e-3));
    expect(Math.hypot(...near)).toBeGreaterThan(0);
    for (let i = 0; i < 4000; i++) swirl(i * 0.37, i * 0.71, i * 1.13).forEach((v, axis) => { sum[axis] += v / 4000; });
    expect(Math.hypot(...sum)).toBeLessThan(0.005);
    // Some of them, some of the time: it is still in places, as the game's is
    const swirled = Array.from({ length: 40 }, (_, i) => {
      const spark = { ...bornSpark(shower, 3, i, 4), at: [0, 0, 0] as [number, number, number], going: [6, 0, 0] as [number, number, number] };
      stepSpark({ ...shower, noise: { ...shower.noise, radius: 10 } }, spark, world, 100);
      return spark.going[1] !== 0;
    });
    expect(swirled).toContain(true);
  });

  it('is the same at a moment however it is come to, with more born as it goes, up to its most', () => {
    const flight = sparksOf(shower, 5, world, 0.2), at = (seconds: number) => flight(seconds).map(spark => [...spark.at]);
    const first = at(0.05), later = at(0.5);
    expect([first.length, later.length]).toEqual([5, 7]);
    expect(at(0.05)).toEqual(first);
    expect(at(0.5)).toEqual(later);
  });

  it('stretches it by its speed, and grows it with the camera\'s distance', () => {
    const spark = { ...bornSpark(shower, 3, 0, 4), size: 1, going: [5, 0, 0] as [number, number, number] };
    expect(sparkSize(shower, spark, 0.5)).toEqual([2, 2]);
    expect(sparkSize(shower, { ...spark, going: [90, 0, 0] }, 0)).toEqual([3, 1]);
  });
});

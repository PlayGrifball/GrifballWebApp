import * as THREE from 'three';
import { GameFunction } from './gameBeams';
import { behindUniforms } from './gameSoftEdges';
import { shakeOf } from './gameGoalAir';
import { bornSpark, GoalSparks, sparkSize, SPARK_STEP, sparksOf, stepSpark, swirl } from './gameGoalSparks';
import { cameraInput, ExplosionSystem, gameGoalExplosion, GoalExplosion, particlesOf, readGoalExplosion } from './gameGoalExplosion';

const always = (value: number): GameFunction => ({ min: value, max: value, of: 'age' });
const growing = (min: number, max: number, of: GameFunction['of'] = 'age'): GameFunction => ({ min, max, of, segments: [[1, 0, 0, 1, 0]] });
const system: ExplosionSystem = {
  name: 'fire', pictures: { base: '1', palette: '2', flow: '3' }, flowStrength: 0.05, sheet: [5, 4, 20], solidRed: false, levels: [0.125, 1, 0.5], color: 'primary', blend: 'add', exposureAmount: 1, depthFade: 0.5, sort: -2,
  synchronized: false, billboard: 'camera', mirrored: [true, false], near: [0, 0.1], far: [120, 110], edge: null, toCamera: 0.5, count: always(2), most: null, radius: always(0), angle: always(0), from: 0, center: 0.15,
  gravity: always(0), drag: 0, lifespan: always(1), speed: always(2), size: always(1.5), scale: growing(0, 1), scaleX: always(1), scaleY: always(0.5), rotation: always(0), intensity: always(10), alpha: always(1), burnt: always(0), frame: growing(0, 1), palette: growing(0, 1),
};
const shower: GoalSparks = {
  name: 'sparks', turned: true, count: 5, rate: 10, most: 7, radius: 0.5, starts: [1, 0, 0], varies: [0, 0, 0], speed: 5, fastest: 0.1, lifetime: 6, lifetimeVaries: 2, size: 0.03, sizeVaries: 0.01, intensity: 1000, exposureAmount: 0.5, near: [0.5, 0.5], far: [40, 10],
  overall: { min: 1, max: 1, of: 'age' }, scaleX: { min: 1, max: 3, of: 'speed', segments: [[1, 0, 0, 1, 0]] }, scaleY: { min: 1, max: 3, of: 'camera', segments: [[1, 0, 0, 1, 0]] },
  noise: { scale: 20, radius: 0, seed: 7, strength: { min: 1, max: 1, of: 'age' } }, gravity: 0, air: 0, wind: 0, bounce: 0.5, bounceAfter: 0.1, cameraRange: null, pictures: { base: '4', alpha: '5' },
};
const model = {
  scale: 4, effectScale: 2, cameraRange: [1, 101], gravity: 4, marker: 0.2, along: [0, -1, 0], seconds: 1.5, colors: { primary: [0.6, 0.3, 0.1], secondary: [0, 0, 0] }, systems: [system],
  flash: { radius: 0.3, lifespan: 0.125, near: [0.25, 5], far: [120, 100], edge: [20, 10], size: growing(12, 15, 'camera'), scale: growing(0.1, 1), intensity: always(2), alpha: growing(1, 0), palette: growing(0, 1), repeat: 1.2, exposureAmount: 0.2, depthFade: 0.5, pictures: { base: '1', palette: '2' } },
  light: { from: 0.1, seconds: 2, intensity: growing(0.5, 0), range: growing(15, 0), begins: 0.1, share: 0.4, fade: [30, 60] },
  shake: { amount: 0.01, seconds: 1, distance: 10, byDistance: growing(1, 0), byTime: growing(1, 0), byAngle: always(1) },
  wave: { radius: 0.3, lifespan: 0.175, near: [2, 3], far: [120, 100], edge: [20, 10], size: always(10), scale: growing(0.1, 1), alpha: growing(1, 0), repeat: 2, strength: 1, depthFade: 0.5, picture: '1', mask: '2' },
  flare: { from: 0.2, seconds: 2, far: [5, 12], brightness: { min: 0, max: 1, of: 'age', segments: [[0.05, 0, 0, 0, 1], [1e30, 0, 0, 0, 0]] }, rings: [{ picture: '1', radius: 6, axis: 0.5, intensity: 3, nearMiddle: true, modulation: 0.8, power: 5 }] },
  sparks: [shower],
};
const pictures = Object.fromEntries(['1', '2', '3', '4', '5'].map(id => [id, `data:${id}`]));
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
    expect(flying({ noise: { ...shower.noise, radius: 10 } }, [6, 0, 0]).going).not.toEqual([6, 0, 0]);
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

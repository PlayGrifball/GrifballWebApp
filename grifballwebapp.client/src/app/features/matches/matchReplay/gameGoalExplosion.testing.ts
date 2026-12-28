import { GameFunction } from './gameBeams';
import { GoalSparks } from './gameGoalSparks';
import { ExplosionSystem } from './gameGoalExplosion';

export const always = (value: number): GameFunction => ({ min: value, max: value, of: 'age' });
export const growing = (min: number, max: number, of: GameFunction['of'] = 'age'): GameFunction => ({ min, max, of, segments: [[1, 0, 0, 1, 0]] });
export const system: ExplosionSystem = {
  name: 'fire', pictures: { base: '1', palette: '2', flow: '3' }, flowStrength: 0.05, sheet: [5, 4, 20], solidRed: false, levels: [0.125, 1, 0.5], color: 'primary', blend: 'add', exposureAmount: 1, depthFade: 0.5, sort: -2,
  synchronized: false, billboard: 'camera', mirrored: [true, false], near: [0, 0.1], far: [120, 110], edge: null, toCamera: 0.5, count: always(2), most: null, radius: always(0), angle: always(0), from: 0, center: 0.15,
  gravity: always(0), drag: 0, lifespan: always(1), speed: always(2), size: always(1.5), scale: growing(0, 1), scaleX: always(1), scaleY: always(0.5), rotation: always(0), intensity: always(10), alpha: always(1), burnt: always(0), frame: growing(0, 1), palette: growing(0, 1),
};
export const shower: GoalSparks = {
  name: 'sparks', turned: true, count: 5, rate: 10, most: 7, radius: 0.5, starts: [1, 0, 0], varies: [0, 0, 0], speed: 5, fastest: 0.1, lifetime: 6, lifetimeVaries: 2, size: 0.03, sizeVaries: 0.01, intensity: 1000, exposureAmount: 0.5, near: [0.5, 0.5], far: [40, 10],
  overall: { min: 1, max: 1, of: 'age' }, scaleX: { min: 1, max: 3, of: 'speed', segments: [[1, 0, 0, 1, 0]] }, scaleY: { min: 1, max: 3, of: 'camera', segments: [[1, 0, 0, 1, 0]] },
  noise: { scale: 20, radius: 0, seed: 7, strength: { min: 1, max: 1, of: 'age' } }, gravity: 0, air: 0, wind: 0, bounce: 0.5, bounceAfter: 0.1, cameraRange: null, pictures: { base: '4', alpha: '5' },
};
/** A goal's explosion as a court file has it (environment.effects.models.goalExplosion), with round numbers. */
export const model = {
  scale: 4, effectScale: 2, cameraRange: [1, 101], gravity: 4, marker: 0.2, along: [0, -1, 0], seconds: 1.5, colors: { primary: [0.6, 0.3, 0.1], secondary: [0, 0, 0] }, systems: [system],
  flash: { radius: 0.3, lifespan: 0.125, near: [0.25, 5], far: [120, 100], edge: [20, 10], size: growing(12, 15, 'camera'), scale: growing(0.1, 1), intensity: always(2), alpha: growing(1, 0), palette: growing(0, 1), repeat: 1.2, exposureAmount: 0.2, depthFade: 0.5, pictures: { base: '1', palette: '2' } },
  light: { from: 0.1, seconds: 2, intensity: growing(0.5, 0), range: growing(15, 0), begins: 0.1, share: 0.4, fade: [30, 60] },
  shake: { amount: 0.01, seconds: 1, distance: 10, byDistance: growing(1, 0), byTime: growing(1, 0), byAngle: always(1) },
  screen: { seconds: 0.4, distance: 20, byDistance: growing(1, 0), byTime: growing(1, 0), byAngle: always(1), blur: 0.7, replace: 0.5 },
  wave: { radius: 0.3, lifespan: 0.175, near: [2, 3], far: [120, 100], edge: [20, 10], size: always(10), scale: growing(0.1, 1), alpha: growing(1, 0), repeat: 2, strength: 1, depthFade: 0.5, picture: '1', mask: '2' },
  flare: { from: 0.2, seconds: 2, far: [5, 12], brightness: { min: 0, max: 1, of: 'age', segments: [[0.05, 0, 0, 0, 1], [1e30, 0, 0, 0, 0]] }, rings: [{ picture: '1', radius: 6, axis: 0.5, intensity: 3, nearMiddle: true, modulation: 0.8, power: 5 }] },
  sparks: [shower],
};
export const pictures = Object.fromEntries(['1', '2', '3', '4', '5'].map(id => [id, `data:${id}`]));

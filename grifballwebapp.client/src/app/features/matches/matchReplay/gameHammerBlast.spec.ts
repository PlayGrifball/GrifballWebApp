import * as THREE from 'three';
import { GameFunction } from './gameBeams';
import { behindUniforms } from './gameSoftEdges';
import { Blast, blastsAt, gameHammerBlast, readHammerBlast } from './gameHammerBlast';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

const always = (value: number): GameFunction => ({ min: value, max: value, of: 'age' });
const growing = (from: number, to: number): GameFunction => ({ min: from, max: to, of: 'age', segments: [[1, 0, 0, 1, 0]] });
const ids = { pattern: 1, distortion: 2, alpha: 3, palette: 4, streak: 5, streakAlpha: 6, ripple: 7 };
const entry = {
  mesh: { positions: [0, 0, 0, 1, 0, 0, 0, 1, 0], normals: [0, 0, 1, 0, 0, 1, 0, 0, 1], uvs: [0, 0, 1, 0, 0, 1] },
  waves: [0, 0.1], lifespan: 0.5, size: 2, scale: growing(0.5, 1), scaleX: always(0.5), alpha: growing(1, 0), tint: [1, 1, 1], intensity: 1, exposureAmount: 0.25, depthFade: 2,
  fresnel: { intensity: 1.2, power: 2 }, distortion: { scale: [1.25, 0.25], slide: [0, -1], strength: 0.1 }, slide: [0, -0.25],
  streaks: { count: 3, lifespan: [0.2, 0.2], speed: [10, 10], angle: 0, radius: 0, axis: [0.1, 0.5, 1], size: 1, scale: always(1), stretch: [1, 8], thin: 0.1, intensity: 10, tint: [1, 1, 1], alpha: growing(1, 0), palette: growing(0, 1) },
  ripple: { lifespan: 0.1, size: 0.5, scale: always(2), alpha: always(0.5), strength: 0.4 },
  light: { color: [0.2, 0.5, 1], intensity: growing(10, 0), seconds: 1, radius: 2 },
  pictures: ids,
};
const environment = (over: Record<string, unknown> = {}, pictures = Object.fromEntries(Object.values(ids).map(id => [String(id), `data:${id}`]))) =>
  ({ effects: { unitMeters: 3, models: { hammerBlast: { ...entry, ...over } }, modelPictures: pictures } });

describe('gameHammerBlast', () => {
  it('reads the court file\'s blast with its pictures, and none that it could not draw', () => {
    const blast = readHammerBlast(environment())!;
    expect([blast.unitMeters, blast.pictures.palette, blast.pictures.ripple]).toEqual([3, 'data:4', 'data:7']);
    // An older court file has the numbers alone, or nothing
    expect(readHammerBlast(environment({ mesh: undefined }))).toBeNull();
    expect(readHammerBlast(environment({ streaks: undefined }))).toBeNull();
    expect(readHammerBlast(environment({}, { 1: 'data:1' }))).toBeNull();
    expect(readHammerBlast({})).toBeNull();
    expect(readHammerBlast(null)).toBeNull();
  });

  it('sends one out 0.6 s after each swing of a hammer, from where its holder is then, unless they died or hold something else', () => {
    const swung = (melee: number[][]) => readReplay(sampleReplayFile({ weapons: [0, 1].map(player => ({ tick: 600, player, weapon: 'Gravity Hammer' })), actions: { jump: [], melee, thrust: [], sprint: [] } }));
    const replay = swung([[660, 0], [1150, 1], [1190, 1]]);
    expect(blastsAt(replay, 695, 0.5)).toEqual([]);

    const [hit, ...others] = blastsAt(replay, 699, 0.5);

    expect(others).toEqual([]);
    expect(hit.since).toBeCloseTo(0.05);
    // Ana, 96 ticks into her walk of 20 feet in 1200
    expect(hit.x).toBeCloseTo(-10 + 20 * 96 / 1200);
    expect(blastsAt(replay, 726, 0.5)).toEqual([]);
    // Bo dies at 1200: the first of his swings lands before, the second never does
    expect(blastsAt(replay, 1190, 0.5)).toHaveSize(1);
    expect(blastsAt(replay, 1230, 0.5)).toEqual([]);
    // With the ball in her hands
    expect(blastsAt(swung([[950, 0]]), 990, 0.5)).toEqual([]);
  });

  const built = () => {
    const urls: string[] = [];
    const load = (url: string) => {
      urls.push(url);
      return new THREE.Texture();
    };
    const blasts = gameHammerBlast(THREE, readHammerBlast(environment())!, load, { behind: behindUniforms(THREE), exposed: { value: 1 } });
    const waves = () => blasts.group.children.filter(child => child.name === 'hammer-blast' && child.visible) as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>[];
    const streaks = () => (blasts.group.children.find(child => child.name === 'hammer-streaks') as THREE.Mesh<THREE.InstancedBufferGeometry>).geometry;
    return { blasts, urls, waves, streaks };
  };
  // Facing the scene's +x, level
  const blast = (since: number, more: Partial<Blast> = {}): Blast => ({ seed: 640, since, x: 0, y: 0, z: 0, yaw: 0, pitch: 0, ...more });

  it('shows a wave for each of its shots that has left, ahead of the player along their aim, and grows it by its age', () => {
    const { blasts, urls, waves } = built();
    expect(urls).toHaveSize(7);
    expect(waves()).toEqual([]);

    blasts.show([blast(0.05)], () => [10, 0, 5]);
    expect(waves()).toHaveSize(1);
    blasts.show([blast(0.25)], () => [10, 0, 5]);

    const [first, second] = waves();
    expect(waves()).toHaveSize(2);
    expect(first.position.toArray()).toEqual([11.5, 1.1, 5]);
    // Half its life gone: three quarters of its size, two units of three meters, and half as wide
    expect(first.scale.toArray().map(v => +v.toFixed(6))).toEqual([2.25, 4.5, 4.5]);
    expect(first.material.uniforms['age'].value).toBeCloseTo(0.5);
    expect(second.material.uniforms['age'].value).toBeCloseTo(0.3);
    // It bulges the way they aim
    expect(new THREE.Vector3(0, 0, 1).applyQuaternion(first.quaternion).x).toBeCloseTo(1);
    blasts.show([], () => [0, 0, 0]);
    expect(waves()).toEqual([]);
    blasts.dispose();
  });

  it('flies its streaks ahead, longer the faster, the same ones each time for the same blast', () => {
    const { blasts, streaks } = built();
    blasts.show([blast(0.1)], () => [0, 0, 0]);
    expect(streaks().instanceCount).toBe(3);
    const at = Array.from(streaks().getAttribute('center').array).slice(0, 3);
    // From 1.5 m ahead and 1.1 up, ten units a second for a tenth of one
    expect(at.map(v => +v.toFixed(3))).toEqual([4.5, 1.1, 0]);
    expect(Array.from(streaks().getAttribute('look').array).slice(0, 4).map(v => +v.toFixed(3))).toEqual([24, 0.3, 0.5, 0.5]);
    blasts.show([blast(0.21)], () => [0, 0, 0]);
    expect(streaks().instanceCount).toBe(0);
    blasts.dispose();
  });

  it('bends and lights the picture behind it only while it is out, from the picture so far', () => {
    const { blasts } = built();
    const drawn: unknown[][] = [], renderer = { autoClear: true, render: (scene: unknown, camera: unknown) => { drawn.push([scene, camera, renderer.autoClear]); } };
    const camera = new THREE.PerspectiveCamera(), so = new THREE.Texture();
    camera.position.set(0, 0, 10);
    camera.updateMatrixWorld();
    expect(blasts.over.any()).toBeFalse();

    blasts.show([blast(0.05), blast(0.5)], () => [0, 0, 0]);
    expect(blasts.over.any()).toBeTrue();
    blasts.over.draw(renderer, camera, so);

    expect(drawn).toEqual([[blasts.over.scene, camera, false]]);
    expect(renderer.autoClear).toBeTrue();
    const [light, ring, later, gone] = blasts.over.scene.children as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>[];
    expect([light.visible, ring.visible, later.visible, gone.visible]).toEqual([true, true, true, false]);
    expect(ring.material.uniforms['seen'].value).toBe(so);
    expect(ring.scale.x).toBe(3);
    // How far it bends the picture goes by the camera's own lens
    expect((ring.material.uniforms['lens'].value as THREE.Vector2).toArray()).toEqual([camera.projectionMatrix.elements[0], camera.projectionMatrix.elements[5]]);
    // The light's middle as the camera sees it
    expect((light.material.uniforms['middle'].value as THREE.Vector3).toArray().map(v => +v.toFixed(3))).toEqual([1.5, 1.1, -10]);
    blasts.show([], () => [0, 0, 0]);
    expect(blasts.over.any()).toBeFalse();
    blasts.dispose();
  });
});

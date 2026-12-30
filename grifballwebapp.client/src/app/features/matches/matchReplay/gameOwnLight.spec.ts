import * as THREE from 'three';
import { sunInScene } from './gameSky';
import { LightParts, lightSwitch, ownLights, wayToSun } from './gameOwnLight';

describe('gameOwnLight', () => {
  const middle = new THREE.Vector3(1, -150, 2);
  const parts = () => {
    const sun = new THREE.DirectionalLight(new THREE.Color(0.8, 0.6, 0.4), Math.PI), way = sunInScene(THREE, [0.3, -0.2, 0.8]);
    sun.position.copy(way).multiplyScalar(500).add(middle);
    const made = {
      sun, middle, rays: way.clone(), scene: { environmentIntensity: 1 }, clouds: jasmine.createSpy('clouds'),
      cascades: { lightDirection: way.clone().negate(), lights: [new THREE.DirectionalLight(sun.color, Math.PI), new THREE.DirectionalLight(sun.color, Math.PI)] },
      sky: { sun: { value: new THREE.Vector3(0.3, -0.2, 0.8) }, rayleighStrength: { value: 20 } },
      ambient: { gameSkyUp: { value: new THREE.Vector3(1, 2, 3) }, gameSkyReach: { value: 0.43 } },
      fog: { gameFogB: { value: new THREE.Vector4(1, 2, 3, 4) }, gameFogVolumeSun: { value: new THREE.Vector3(1, 1, 1) }, gameFogVolumeSky: { value: [new THREE.Vector3(2, 2, 2), new THREE.Vector3(4, 4, 4)] } },
    };
    return made satisfies LightParts;
  };
  const near = (v: THREE.Vector3, to: readonly number[]) => v.toArray().forEach((n, i) => expect(n).toBeCloseTo(to[i], 6));

  it('has the sun where its turn and height say, as the Blender file has it', () => {
    wayToSun({ turn: 0, height: 0 }).forEach((v, i) => expect(v).toBeCloseTo([1, 0, 0][i], 9));
    // Blender's y is the scene's -z
    wayToSun({ turn: 90, height: 0 }).forEach((v, i) => expect(v).toBeCloseTo([0, 0, -1][i], 9));
    wayToSun({ turn: 45, height: 90 }).forEach((v, i) => expect(v).toBeCloseTo([0, 1, 0][i], 9));
  });

  it('moves the sun with its shadows, its sky and its rays, and dims all that is lit by it and by the sky', () => {
    const of = parts(), light = { turn: 285, height: 7, sun: 0.5, sky: 0.25, color: '#ffffff' };
    lightSwitch(THREE, of).set(light);

    const way = wayToSun(light);
    near(of.sun.position.clone().sub(middle), way.map(v => v * 500));
    near(of.cascades.lightDirection, way.map(v => -v));
    near(of.rays, way);
    near(sunInScene(THREE, of.sky.sun.value.toArray()), way);
    for (const lamp of [of.sun, ...of.cascades.lights]) {
      expect(lamp.intensity).toBeCloseTo(Math.PI / 2, 9);
      // White, as bright as the game's
      expect([lamp.color.r, lamp.color.g, lamp.color.b]).toEqual([0.8, 0.8, 0.8]);
    }
    expect(of.sky.rayleighStrength.value).toBe(5);
    expect(of.ambient.gameSkyUp.value.toArray()).toEqual([0.25, 0.5, 0.75]);
    expect(of.ambient.gameSkyReach.value).toBeCloseTo(0.43, 9);
    expect(of.fog.gameFogB.value.toArray()).toEqual([1, 0.5, 0.75, 4]);
    expect(of.fog.gameFogVolumeSun.value.x).toBe(0.5);
    expect(of.fog.gameFogVolumeSky.value.map(v => v.x)).toEqual([0.5, 1]);
    expect(of.scene.environmentIntensity).toBe(0.25);
    expect(of.clouds).toHaveBeenCalledWith(false);
  });

  it('gives the game\'s own light back as it was, however often it was changed', () => {
    const of = parts(), before = parts(), light = lightSwitch(THREE, of);
    light.set(ownLights.day);
    light.set(ownLights.night);
    light.set(null);

    near(of.sun.position, before.sun.position.toArray());
    near(of.cascades.lightDirection, before.cascades.lightDirection.toArray());
    expect(of.sun.color.toArray()).toEqual(before.sun.color.toArray());
    expect(of.sun.intensity).toBe(Math.PI);
    expect(of.sky.sun.value.toArray()).toEqual(before.sky.sun.value.toArray());
    expect(of.sky.rayleighStrength.value).toBe(20);
    expect(of.ambient.gameSkyUp.value.toArray()).toEqual([1, 2, 3]);
    expect(of.fog.gameFogB.value.toArray()).toEqual([1, 2, 3, 4]);
    expect(of.scene.environmentIntensity).toBe(1);
    expect(of.clouds.calls.mostRecent().args).toEqual([true]);
  });

  it('dims the light the map\'s probes hold with the sun, whenever that comes', () => {
    const light = lightSwitch(THREE, parts()), probes = { gameProbeTint: { value: new THREE.Vector3(2, 2, 2) } };
    light.set({ ...ownLights.day, sun: 0.5 });
    light.bounced(probes);
    expect(probes.gameProbeTint.value.x).toBe(1);
    light.set(null);
    expect(probes.gameProbeTint.value.x).toBe(2);
  });

  it('has a low sun color the light of the sky, and a high one not', () => {
    const of = parts(), light = lightSwitch(THREE, of);
    light.set({ ...ownLights.day, color: '#ff0000' });
    expect(of.ambient.gameSkyUp.value.toArray()).toEqual([1, 2, 3]);
    light.set({ ...ownLights.day, color: '#ff0000', height: 12.5 });
    near(of.ambient.gameSkyUp.value, [1, 1.4, 2.1]);
  });

  it('lights a court without cascades, haze or a sky light of the game\'s', () => {
    const of = { ...parts(), cascades: null, fog: null, ambient: null, clouds: null, sky: {} };
    lightSwitch(THREE, of).set(ownLights.sunset);
    near(of.rays, wayToSun(ownLights.sunset));
  });
});

import * as THREE from 'three';
import {
  forgeLights, ForgeLight, GAME_DISTANCE, GAME_SPOT, GAME_SUN_VALUE, gameAttenuation, gameLights, lightRows, meshesWithin, readForgeLights,
  THREE_PER_GAME_VALUE, UNIT_METERS, withGameAttenuation,
} from './gameLights';

describe('gameLights', () => {
  // Sigma Stadium's two kinds of light, as the render service writes them (environment.lights)
  const overCourt = {
    object: 'Light', position: [0, 193.6082, 0], direction: [0, -1, 0], type: 0, colorIndex: 61, brightness: 25, innerCone: 0, outerCone: 110,
    nearAttenuation: 20, range: 100, staticShadows: false, dynamicShadows: false, palette: 1, color: [0, 0.612066, 1], fields: { '0': 0, '2': 25 },
  };
  const lamp = {
    object: 'Forerunner Light C w/Light', position: [-238.9468, 264.1292, 82.087], direction: [-0.503538, 0, 0.863973], type: 1, colorIndex: 74,
    brightness: 3.5, innerCone: 0, outerCone: 170, nearAttenuation: 0.2, range: 4.8, staticShadows: true, dynamicShadows: true, palette: 2,
    color: [0.5, 0.71875, 1], fields: { '2': 3.5 },
  };
  const environment = { lights: [overCourt, lamp] };
  const read = (light: object): ForgeLight => readForgeLights({ lights: [light] })[0];
  let chunk: string;

  beforeEach(() => chunk = THREE.ShaderChunk.lights_pars_begin);
  afterEach(() => THREE.ShaderChunk.lights_pars_begin = chunk);

  it('reads the file\'s lights with the game\'s defaults for what the file leaves out', () => {
    const [point, spot] = readForgeLights(environment);

    expect(point).toEqual({
      type: 0, position: [0, 193.6082, 0], direction: [0, -1, 0], color: [0, 0.612066, 1], brightness: 25, innerCone: 0, outerCone: 110,
      nearAttenuation: 20, range: 100, nearBegin: 0, farBegin: 0, shadows: false,
    });
    expect([spot.type, spot.outerCone, spot.range, spot.shadows]).toEqual([1, 170, 4.8, true]);
    // A Forge light's own defaults: a spot, 60 degrees across, capped at 0.1 units, 10 units far, static shadows
    expect(read({ position: [1, 2, 3], color: [1, 1, 1], brightness: 2 })).toEqual({
      type: 1, position: [1, 2, 3], direction: null, color: [1, 1, 1], brightness: 2, innerCone: 0, outerCone: 60, nearAttenuation: 0.1, range: 10,
      nearBegin: 0, farBegin: 0, shadows: true,
    });
    // The begin fade's ends are in the file's own fields (#39, #40)
    expect([read({ ...overCourt, fields: { '39': 1, '40': 3 } }).nearBegin, read({ ...overCourt, fields: { '39': 1, '40': 3 } }).farBegin]).toEqual([1, 3]);
  });

  it('leaves out what is no light, has no place, no color or no brightness', () => {
    expect(readForgeLights(null)).toEqual([]);
    expect(readForgeLights({ lights: 'many' })).toEqual([]);
    expect(readForgeLights({ lights: [null, { ...overCourt, position: [0, 1] }, { ...overCourt, color: null }, { ...overCourt, brightness: 0 }, { ...overCourt, brightness: null }] })).toEqual([]);
  });

  it('fills the light\'s rows as the game does: color x Brightness, the window from the near attenuation to the range, the cone over the cosine', () => {
    const point = lightRows(read(overCourt));

    expect(point.color).toEqual([0, 0.612066 * 25, 25]);
    expect([point.farStart, point.farEnd]).toEqual([20, 100]);
    // 1 / (F^2 (F - S)) and 0.0001/F^2 - S x that
    expect(point.farScale).toBeCloseTo(1 / (100 * 100 * 80), 15);
    expect(point.farOffset).toBeCloseTo(0.0001 / 10000 - 20 / (100 * 100 * 80), 15);
    // No begin fade at the defaults: 1 / max(0 - 0, 0.0001)
    expect([point.beginScale, point.beginOffset === 0]).toEqual([10000, true]);
    expect([point.cosScale, point.cosOffset]).toEqual([null, null]);

    const spot = lightRows(read({ ...lamp, innerCone: 40, outerCone: 100 }));
    const inner = Math.cos(20 * Math.PI / 180), outer = Math.cos(50 * Math.PI / 180);
    expect(spot.cosScale).toBeCloseTo(1 / (inner - outer), 12);
    expect(spot.cosOffset).toBeCloseTo(-outer / (inner - outer), 12);
    // A near attenuation beyond the range starts the window at the range; a begin fade from Near Begin to Far Begin
    expect(lightRows(read({ ...overCourt, nearAttenuation: 500 })).farStart).toBe(100);
    const faded = lightRows(read({ ...overCourt, fields: { '39': 1, '40': 3 } }));
    expect([faded.beginScale, faded.beginOffset]).toEqual([0.5, -0.5]);
  });

  it('attenuates as the game\'s shader: capped nearer than the window\'s start, the inverse square less the window\'s line beyond, nothing at the range', () => {
    const rows = lightRows(read(overCourt));

    // The court's floor is 13.5 units under this light, nearer than its 20: as bright as at 20, 1/400 less 0.0001/F^2
    expect(gameAttenuation(rows, 13.5)).toBeCloseTo(1 / 400 - 1e-8, 12);
    expect(gameAttenuation(rows, 1)).toBe(gameAttenuation(rows, 20));
    expect(gameAttenuation(rows, 50)).toBeCloseTo(1 / 2500 - 30 / (10000 * 80) - 1e-8, 12);
    expect(gameAttenuation(rows, 100)).toBe(0);
    expect(gameAttenuation(rows, 250)).toBe(0);
    // The begin fade, cubed
    const faded = lightRows(read({ ...overCourt, fields: { '39': 1, '40': 3 } }));
    expect(gameAttenuation(faded, 2)).toBeCloseTo(0.125 * gameAttenuation(rows, 2), 12);
    expect(gameAttenuation(faded, 1)).toBe(0);
    // A spot: the cone squared, 1 on the inner cone, 0 from the outer
    const spot = lightRows(read({ ...lamp, innerCone: 40, outerCone: 100 }));
    const along = gameAttenuation(spot, 1, 1), inner = Math.cos(20 * Math.PI / 180), outer = Math.cos(50 * Math.PI / 180);
    expect(gameAttenuation(spot, 1, inner)).toBeCloseTo(along, 12);
    expect(gameAttenuation(spot, 1, (inner + outer) / 2)).toBeCloseTo(along / 4, 12);
    expect(gameAttenuation(spot, 1, outer)).toBe(0);
    expect(gameAttenuation(spot, 1, -1)).toBe(0);
  });

  it('puts the game\'s attenuation in three.js\'s light chunk once, for lights of a negative decay only', () => {
    expect(withGameAttenuation(THREE)).toBeTrue();
    const patched = THREE.ShaderChunk.lights_pars_begin;
    expect(withGameAttenuation(THREE)).toBeTrue();

    expect(THREE.ShaderChunk.lights_pars_begin).toBe(patched);
    expect(patched.split(GAME_DISTANCE).length).toBe(2);
    expect(patched.split(GAME_SPOT).length).toBe(2);
    expect(GAME_DISTANCE).toContain('if ( decayExponent < 0.0 ) {');
    expect(GAME_DISTANCE).toContain('1.0 / ( gameClamped * gameClamped ) - ( gameClamped - gameStart ) / ( gameRange2 * max( cutoffDistance - gameStart, 0.00000001 ) ) - 0.0001 / gameRange2');
    expect(GAME_SPOT).toContain('spotLight.decay < 0.0');
    expect(GAME_SPOT).toContain('pow2( saturate( ( angleCos - spotLight.coneCos ) / max( spotLight.penumbraCos - spotLight.coneCos, 0.00001 ) ) )');
    // three.js's own falloff and cone are still there for every other light
    expect(patched).toContain('float distanceFalloff = 1.0 / max( pow( lightDistance, decayExponent ), 0.01 );');
    expect(patched).toContain(': getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );');
  });

  it('says so when three.js\'s chunk is not the one it knows, and the lights then fall off as three.js\'s', () => {
    THREE.ShaderChunk.lights_pars_begin = 'another three.js';

    expect(withGameAttenuation(THREE)).toBeFalse();
    expect(THREE.ShaderChunk.lights_pars_begin).toBe('another three.js');
    const point = forgeLights(THREE, readForgeLights(environment)).children[0] as THREE.PointLight;
    expect(point.decay).toBe(2);
  });

  it('makes a point light of a point light: its color, its value in the scene\'s light per square meter, the window in meters', () => {
    const group = forgeLights(THREE, readForgeLights(environment));

    expect(group.name).toBe('forge-lights');
    const point = group.children[0] as THREE.PointLight;
    expect(point.isPointLight).toBeTrue();
    expect(point.position.toArray()).toEqual([0, 193.6082, 0]);
    // The color's largest part is the intensity's: (0, 0.612, 1) x 25 x pi x 3.048^2
    expect(point.color.toArray()).toEqual([0, 0.612066, 1]);
    expect(point.intensity).toBeCloseTo(25 * Math.PI * UNIT_METERS * UNIT_METERS, 9);
    expect(point.distance).toBeCloseTo(100 * UNIT_METERS, 9);
    expect(point.decay).toBeCloseTo(-20 * UNIT_METERS, 9);
    expect(point.castShadow).toBeFalse();
    expect(THREE_PER_GAME_VALUE).toBe(Math.PI);
  });

  it('makes a spot of a spot: toward the way it shines, half its outer angle wide, full from half its inner', () => {
    const group = forgeLights(THREE, [read({ ...lamp, innerCone: 40, outerCone: 100 })], 2);

    const spot = group.children[0] as THREE.SpotLight;
    expect(spot.isSpotLight).toBeTrue();
    expect(group.children[1]).toBe(spot.target);
    expect(spot.target.position.clone().sub(spot.position).toArray().map(v => +v.toFixed(6))).toEqual([-0.503538, 0, 0.863973]);
    expect(spot.angle).toBeCloseTo(50 * Math.PI / 180, 12);
    // three.js's inner cosine is cos(angle x (1 - penumbra)): half the inner angle
    expect(spot.angle * (1 - spot.penumbra)).toBeCloseTo(20 * Math.PI / 180, 12);
    expect(spot.intensity).toBeCloseTo(3.5 * 2 * UNIT_METERS * UNIT_METERS, 9);
    expect(spot.color.toArray()).toEqual([0.5, 0.71875, 1]);
    expect([spot.distance, spot.decay].map(v => +v.toFixed(6))).toEqual([+(4.8 * UNIT_METERS).toFixed(6), +(-0.2 * UNIT_METERS).toFixed(6)]);
    expect(spot.castShadow).toBeFalse();
    // A spot the file gives no direction is a point light
    expect((forgeLights(THREE, [read({ ...lamp, direction: null })]).children[0] as THREE.PointLight).isPointLight).toBeTrue();
  });

  it('leaves out a light with nothing in its reach, asked by its place and its range in meters', () => {
    const asked: [number[], number][] = [];

    const group = forgeLights(THREE, readForgeLights(environment), 1, (position, range) => { asked.push([position, range]); return position[0] === 0; });

    expect(group.children.length).toBe(1);
    expect(asked.map(([position, range]) => [position[0], +range.toFixed(3)])).toEqual([[0, 304.8], [-238.9468, 14.63]]);
  });

  it('finds whether a model has a mesh within a light\'s reach, in the model\'s own axes', () => {
    const model = new THREE.Group();
    const wall = new THREE.Mesh(new THREE.BoxGeometry(2, 2, 2));
    wall.position.set(10, 0, 0);
    model.add(wall, new THREE.Group());
    model.scale.setScalar(2);
    model.position.set(0, 100, 0);

    const within = meshesWithin(THREE, model);

    // The wall spans x 9..11 in the model's axes (18..22 in the scene's)
    expect(within([5, 0, 0], 4.5)).toBeTrue();
    expect(within([5, 0, 0], 3.5)).toBeFalse();
    expect(within([10, 0, 0], 0.1)).toBeTrue();
    expect(within([10, 30, 0], 5)).toBeFalse();
  });

  it('gives the scene the file\'s lights against its own sun, or nothing when the file places none', () => {
    const sunPerGameValue = 7.4 / GAME_SUN_VALUE;

    const group = gameLights(THREE, environment, sunPerGameValue)!;

    expect(group.children.length).toBe(3);
    expect((group.children[0] as THREE.PointLight).intensity).toBeCloseTo(25 * sunPerGameValue * UNIT_METERS * UNIT_METERS, 9);
    expect(GAME_SUN_VALUE).toBeCloseTo(5 * 0.875138, 4);
    expect(gameLights(THREE, {}, sunPerGameValue)).toBeNull();
    // With the court's model: the light over the court reaches its floor, the lamp 300 m off reaches nothing
    const model = new THREE.Group();
    const floor = new THREE.Mesh(new THREE.BoxGeometry(90, 1, 70));
    floor.position.set(0, 152, 0);
    model.add(floor);
    expect(gameLights(THREE, environment, sunPerGameValue, model)!.children.length).toBe(1);
    expect(gameLights(THREE, { lights: [lamp] }, sunPerGameValue, model)).toBeNull();
  });
});

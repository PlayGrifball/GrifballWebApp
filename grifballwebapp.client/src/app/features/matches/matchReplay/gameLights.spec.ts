import * as THREE from 'three';
import * as cascades from 'three/addons/csm/CSMShader.js';
import {
  forgeLights, ForgeLight, GAME_DISTANCE, GAME_REACHED, GAME_ROUGHNESS_BACK, GAME_ROUGHNESS_KEPT, GAME_SPOT, GAME_SUN_VALUE, gameAttenuation, gameLights, gameRoughness,
  lightRows, meshesWithin, rangeWithRoughness, readForgeLights, ROUGHNESS_FROM, ROUGHNESS_SPAN, SMALLEST_START, START_IN_DECAY, THREE_PER_GAME_VALUE, UNIT_METERS, withGameAttenuation,
} from './gameLights';

describe('gameLights', () => {
  // Sigma Stadium's two kinds of light, as the render service writes them (environment.lights)
  const overCourt = {
    object: 'Light', position: [0, 193.6082, 0], direction: [0, -1, 0], type: 0, colorIndex: 61, brightness: 25, innerCone: 0, outerCone: 110,
    nearAttenuation: 20, range: 100, staticShadows: false, dynamicShadows: false, palette: 1, minimumRoughness: 1, color: [0, 0.612066, 1],
    fields: { '0': 0, '2': 25 },
  };
  const lamp = {
    object: 'Forerunner Light C w/Light', position: [-238.9468, 264.1292, 82.087], direction: [-0.503538, 0, 0.863973], type: 1, colorIndex: 74,
    brightness: 3.5, innerCone: 0, outerCone: 170, nearAttenuation: 0.2, range: 4.8, staticShadows: true, dynamicShadows: true, palette: 2,
    minimumRoughness: null, color: [0.5, 0.71875, 1], fields: { '2': 3.5 },
  };
  const environment = { lights: [overCourt, lamp] };
  const read = (light: object): ForgeLight => readForgeLights({ lights: [light] })[0];
  let chunk: string;
  let loops: string;

  beforeEach(() => [chunk, loops] = [THREE.ShaderChunk.lights_pars_begin, THREE.ShaderChunk.lights_fragment_begin]);
  afterEach(() => [THREE.ShaderChunk.lights_pars_begin, THREE.ShaderChunk.lights_fragment_begin] = [chunk, loops]);

  it('reads the file\'s lights with the game\'s defaults for what the file leaves out', () => {
    const [point, spot] = readForgeLights(environment);

    expect(point).toEqual({
      type: 0, position: [0, 193.6082, 0], direction: [0, -1, 0], color: [0, 0.612066, 1], brightness: 25, innerCone: 0, outerCone: 110,
      nearAttenuation: 20, range: 100, nearBegin: 0, farBegin: 0, minimumRoughness: 1, shadows: false,
    });
    expect([spot.type, spot.outerCone, spot.range, spot.minimumRoughness, spot.shadows]).toEqual([1, 170, 4.8, 0, true]);
    // A Forge light's own defaults: a spot, 60 degrees across, capped at 0.1 units, 10 units far, static shadows
    expect(read({ position: [1, 2, 3], color: [1, 1, 1], brightness: 2 })).toEqual({
      type: 1, position: [1, 2, 3], direction: null, color: [1, 1, 1], brightness: 2, innerCone: 0, outerCone: 60, nearAttenuation: 0.1, range: 10,
      nearBegin: 0, farBegin: 0, minimumRoughness: 0, shadows: true,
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
    // The minimum roughness within 0.05..1
    expect([point.minRoughness, lightRows(read(lamp)).minRoughness, lightRows(read({ ...lamp, minimumRoughness: 0.4 })).minRoughness, lightRows(read({ ...lamp, minimumRoughness: 7 })).minRoughness])
      .toEqual([1, 0.05, 0.4, 1]);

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

  it('puts the game\'s attenuation in three.js\'s light chunk once, for lights of a decay above 2 only', () => {
    expect(withGameAttenuation(THREE)).toBeTrue();
    const patched = THREE.ShaderChunk.lights_pars_begin;
    expect(withGameAttenuation(THREE)).toBeTrue();

    expect(THREE.ShaderChunk.lights_pars_begin).toBe(patched);
    expect(patched.split(GAME_DISTANCE)).toHaveSize(2);
    expect(patched.split(GAME_SPOT)).toHaveSize(2);
    expect(GAME_DISTANCE).toContain('if ( decayExponent > 2.0000005 ) {');
    expect(GAME_DISTANCE).toContain('float gameStart = min( ( decayExponent - 2.0 ) * 1000.0, gameRange );');
    expect(GAME_DISTANCE).toContain('1.0 / ( gameClamped * gameClamped ) - ( gameClamped - gameStart ) / ( gameRange2 * max( gameRange - gameStart, 0.00000001 ) ) - 0.0001 / gameRange2');
    expect(GAME_DISTANCE).toContain('float gameRange = gameLightRange( cutoffDistance );');
    expect(GAME_SPOT).toContain('spotLight.decay > 2.0000005');
    expect(GAME_SPOT).toContain('pow2( saturate( ( angleCos - spotLight.coneCos ) / max( spotLight.penumbraCos - spotLight.coneCos, 0.00001 ) ) )');
    // three.js's own falloff and cone are still there for every other light
    expect(patched).toContain('float distanceFalloff = 1.0 / max( pow( lightDistance, decayExponent ), 0.01 );');
    expect(patched).toContain(': getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );');
  });

  it('has a standard material as rough as the light\'s minimum, for that light\'s shading alone', () => {
    expect(withGameAttenuation(THREE)).toBeTrue();
    const patched = THREE.ShaderChunk.lights_fragment_begin;
    expect(withGameAttenuation(THREE)).toBeTrue();

    expect(THREE.ShaderChunk.lights_fragment_begin).toBe(patched);
    // The surface's own roughness is kept once, before the loops
    expect(patched.startsWith(GAME_ROUGHNESS_KEPT)).toBeTrue();
    expect(patched.split('float gameSurfaceRoughness')).toHaveSize(2);
    // Shaded only where the light reaches: where its color came to 0 (from its range on, outside its cone) it would add 0
    const shade = GAME_REACHED;
    expect(shade).toMatch(/^if \( directLight\.visible \) \{\s*RE_Direct\( [^;]+;\s*\}$/);
    expect(patched.split(shade)).toHaveSize(3);
    for (const [light, info] of [['pointLight', 'getPointLightInfo( pointLight, geometryPosition, directLight );'], ['spotLight', 'getSpotLightInfo( spotLight, geometryPosition, directLight );']] as const) {
      const raised = info + gameRoughness(light);
      expect(patched.split(raised)).toHaveSize(2);
      // Put back right after that light is shaded, before the next light's
      const after = patched.slice(patched.indexOf(raised) + raised.length);
      expect(after.slice(after.indexOf(shade) + shade.length).startsWith(GAME_ROUGHNESS_BACK)).toBeTrue();
      expect(after.indexOf(shade)).toBeLessThan(after.indexOf('unroll_loop_end'));
    }
    expect(gameRoughness('pointLight')).toContain('if ( pointLight.decay > 2.0000005 ) material.roughness = max( gameSurfaceRoughness, gameMinRoughness( pointLight.distance ) );');
    expect(patched.split(GAME_ROUGHNESS_BACK)).toHaveSize(3);
    // Only where the material has a roughness
    expect(GAME_ROUGHNESS_KEPT + gameRoughness('spotLight') + GAME_ROUGHNESS_BACK).toMatch(/^(#ifdef STANDARD[^#]+#endif\s*){3}$/);
  });

  it('leaves the point and spot lights\' loops as loops: a shader without each light written out is made sooner', () => {
    // three.js's own text, whatever a scene of another spec has made of the shared chunk before
    const own = (cascades as unknown as { CSMShader: { lights_fragment_begin: string } }).CSMShader.lights_fragment_begin;
    withGameAttenuation(THREE);
    THREE.ShaderChunk.lights_fragment_begin = own;
    expect(withGameAttenuation(THREE)).toBeTrue();
    const patched = THREE.ShaderChunk.lights_fragment_begin;

    // From where its light is declared to where the light is shaded
    const loopOf = (count: string) => patched.slice(patched.indexOf(`#if ( ${count} > 0 )`), patched.indexOf(GAME_ROUGHNESS_BACK, patched.indexOf(`i < ${count}; i ++`)));
    for (const count of ['NUM_POINT_LIGHTS', 'NUM_SPOT_LIGHTS']) {
      expect(loopOf(count)).withContext(count).toContain(`for ( int i = 0; i < ${count}; i ++ ) {`);
      expect(loopOf(count)).withContext(count).not.toContain('unroll_loop');
      expect(loopOf(count)).withContext(count).not.toContain('UNROLLED_LOOP_INDEX');
    }
    // The sun's stay written out: each has a shadow map of its own
    expect(own.split('#pragma unroll_loop_start').length - patched.split('#pragma unroll_loop_start').length).toBe(2);
    expect(patched.split('#pragma unroll_loop_start')).toHaveSize(patched.split('#pragma unroll_loop_end').length);
    expect(patched).toContain('directionalLight = directionalLights[ i ];');
  });

  it('carries a light\'s minimum roughness in the centimeter its range leaves over, as the shader reads it back', () => {
    const read32 = (meters: number, roughness: number) => {
      const distance = Math.fround(rangeWithRoughness(meters, roughness)), range = Math.floor(Math.fround(distance * 100)) / 100;
      return [range, (distance - range - ROUGHNESS_FROM) / ROUGHNESS_SPAN];
    };

    for (const [meters, roughness] of [[304.8, 1], [14.6304, 0.05], [60.96, 0.7], [30.48, 0.4], [0.004, 0]]) {
      const [range, back] = read32(meters, roughness);
      expect(range).toBeCloseTo(Math.max(Math.floor(meters * 100 + 1e-6), 1) / 100, 9);
      expect(back).toBeCloseTo(roughness, 2);
    }
    expect(rangeWithRoughness(10, 5)).toBeCloseTo(10 + ROUGHNESS_FROM + ROUGHNESS_SPAN, 12);
  });

  it('says so when three.js\'s chunks are not the ones it knows, and leaves them', () => {
    THREE.ShaderChunk.lights_pars_begin = 'another three.js';

    expect(withGameAttenuation(THREE)).toBeFalse();
    expect(THREE.ShaderChunk.lights_pars_begin).toBe('another three.js');
    expect(THREE.ShaderChunk.lights_fragment_begin).toBe(loops);

    THREE.ShaderChunk.lights_pars_begin = chunk;
    THREE.ShaderChunk.lights_fragment_begin = 'other loops';
    expect(withGameAttenuation(THREE)).toBeFalse();
    expect([THREE.ShaderChunk.lights_pars_begin, THREE.ShaderChunk.lights_fragment_begin]).toEqual([chunk, 'other loops']);
  });

  it('is put back after three.js\'s cascaded shadows restore their own copy of the chunk', () => {
    withGameAttenuation(THREE);
    THREE.ShaderChunk.lights_pars_begin = 'the cascades\' own\n' + chunk;
    THREE.ShaderChunk.lights_fragment_begin = loops;

    expect(withGameAttenuation(THREE)).toBeTrue();
    expect(THREE.ShaderChunk.lights_fragment_begin.startsWith(GAME_ROUGHNESS_KEPT)).toBeTrue();
    expect(THREE.ShaderChunk.lights_pars_begin.startsWith('the cascades\' own\n')).toBeTrue();
    expect(THREE.ShaderChunk.lights_pars_begin).toContain(GAME_DISTANCE);
    expect(THREE.ShaderChunk.lights_pars_begin).toContain(GAME_SPOT);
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
    // Its range in whole centimeters, its minimum roughness (1) in the centimeter left over
    expect(point.distance).toBeCloseTo(304.8 + ROUGHNESS_FROM + ROUGHNESS_SPAN, 9);
    // Its window's start rides its decay: a little over three.js's 2, so three.js's own shader would still dim it with the distance
    expect(point.decay).toBeCloseTo(2 + 20 * UNIT_METERS / START_IN_DECAY, 12);
    expect((point.decay - 2) * START_IN_DECAY).toBeCloseTo(60.96, 9);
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
    expect([spot.distance, spot.decay].map(v => +v.toFixed(9))).toEqual([+(14.63 + ROUGHNESS_FROM + 0.05 * ROUGHNESS_SPAN).toFixed(9), +(2 + 0.2 * UNIT_METERS / START_IN_DECAY).toFixed(9)]);
    // A window that starts at the light itself is still told from a three.js light
    expect((forgeLights(THREE, [read({ ...lamp, nearAttenuation: 0 })]).children[0] as THREE.SpotLight).decay).toBeCloseTo(2 + SMALLEST_START / START_IN_DECAY, 12);
    expect(spot.castShadow).toBeFalse();
    // A spot the file gives no direction is a point light
    expect((forgeLights(THREE, [read({ ...lamp, direction: null })]).children[0] as THREE.PointLight).isPointLight).toBeTrue();
  });

  it('leaves out a light whose color is black: it would light nothing', () => {
    expect(forgeLights(THREE, readForgeLights({ lights: [{ ...overCourt, color: [0, 0, 0] }] })).children).toEqual([]);
  });

  it('leaves out a light with nothing in its reach, asked by its place and its range in meters', () => {
    const asked: [number[], number][] = [];

    const group = forgeLights(THREE, readForgeLights(environment), 1, (position, range) => { asked.push([position, range]); return position[0] === 0; });

    expect(group.children).toHaveSize(1);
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

    expect(group.children).toHaveSize(3);
    expect((group.children[0] as THREE.PointLight).intensity).toBeCloseTo(25 * sunPerGameValue * UNIT_METERS * UNIT_METERS, 9);
    expect(GAME_SUN_VALUE).toBeCloseTo(5 * 0.875138, 4);
    expect(gameLights(THREE, {}, sunPerGameValue)).toBeNull();
    // With the court's model: the light over the court reaches its floor, the lamp 300 m off reaches nothing
    const model = new THREE.Group();
    const floor = new THREE.Mesh(new THREE.BoxGeometry(90, 1, 70));
    floor.position.set(0, 152, 0);
    model.add(floor);
    expect(gameLights(THREE, environment, sunPerGameValue, model)!.children).toHaveSize(1);
    expect(gameLights(THREE, { lights: [lamp] }, sunPerGameValue, model)).toBeNull();
  });
});

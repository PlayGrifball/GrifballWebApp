import * as THREE from 'three';
import {
  FOG_COLOR, FOG_FRAGMENT, FOG_GLSL, FOG_PATCH, FOG_PLACE, FOG_THROUGH, FOG_VERTEX, fogByPixel, fogHardLight, fogTheSky, GAME_FOG_ACTIVE, gameFogUniforms, LEVEL_FOG, readGameFog, readVolumeFog,
  SKY_FOG_METERS, VOLUME_FOG, withGameFog,
} from './gameFog';

describe('gameFog', () => {
  const environment = {
    mapLighting: { atmosphericFog: { offset: 5, nearFalloff: 300, intensity: 1, depthScale: 1500, falloffUp: 5, falloffDown: 5, skyFogIntensity: 120, inscattering: 0.5 } },
  };
  // As the render service writes a whole court's: the level's dws (its sun and sky) and the map's raw fields with their flag sets
  const whole = {
    dws: {
      sun: { color: [1, 0.5, 0.25], intensity: 2, intensityEvScalar: 0, timeOfDayAngle: 0, latitudeModifier: 65, azimuth: 230, seasonModifier: 0 },
      sky: { skyTint: [0.5, 0.5, 0.5], intensity: 1, colorPositiveZ: [0.2, 0.3, 0.4], colorPositiveX: [0.1, 0.1, 0.1], colorNegativeX: [0.2, 0.2, 0.2], colorPositiveY: [0, 0, 0], colorNegativeY: [0.8, 0.7, 0.6] },
      atmosphere: {},
    },
    mapLighting: { ...environment.mapLighting, skyLightIntensity: 100, fields: { 5: 100, 11: [5, 21, 23, 24], 12: [], 14: 0.1, 16: 25, 17: 100 } },
  };

  it('reads the map\'s fog by the game\'s names, with the level\'s settings the map does not set', () => {
    const fog = readGameFog(environment)!;

    expect([fog.extinctionOffset, fog.rayleighFadeDistance, fog.intensity, fog.depthScale]).toEqual([5, 300, 1, 1500]);
    expect([fog.falloffEndUp, fog.falloffEndDown, fog.rayleighStrength, fog.inscatteringStrength]).toEqual([5, 5, 120, 0.5]);
    expect(fog.mieStrength).toBe(LEVEL_FOG.mieStrength);
    expect(fog.fakeInscatteringColor).toEqual(LEVEL_FOG.fakeInscatteringColor);
    // The game takes a stored distance of 0 as 0.1
    expect(fog.fakeInscatteringDistance).toBeCloseTo(0.1, 9);
    // The game fogs every opaque pixel of a map whose level has a sky
    expect(GAME_FOG_ACTIVE).toBeTrue();
    // No volumetric fog without the level's sky and sun to light it
    expect(fog.volume).toBeNull();
  });

  it('reads the volumetric fog: the level\'s, with the map\'s density and ranges where the map overrides them, lit by the sky and the sun', () => {
    const volume = readGameFog(whole)!.volume!;

    // The map's density (field 14) x the level's density where no terrain is under the fog x the noise's mean
    expect(volume.extinction).toBeCloseTo(0.1 * 0.01 * 0.95, 9);
    expect([volume.nearRange, volume.farRange]).toEqual([25, 100]);
    expect([volume.naturalNear, volume.naturalFar, volume.naturalFrom, volume.naturalTo]).toEqual([0, 1, 80, 200]);
    expect(volume.color1).toEqual(VOLUME_FOG.color1);
    // The sun's light x the fog's Sun Intensity; the sky's tint x intensity x each color x the Indirect Light Intensity / pi
    expect(volume.sun).toEqual([2 * 0.18, 0.5 * 2 * 0.18, 0.25 * 2 * 0.18]);
    expect(volume.sky[0][2]).toBeCloseTo(0.4 * 0.5 * 100 / Math.PI, 9);
    expect(volume.sky[4][0]).toBeCloseTo(0.8 * 0.5 * 100 / Math.PI, 9);
    // A flag not set keeps the level's value; a file without the raw fields has the level's fog
    const level = readVolumeFog({ ...whole, mapLighting: { ...whole.mapLighting, fields: { ...whole.mapLighting.fields, 11: [5, 23] } } })!;
    expect(level.extinction).toBeCloseTo(VOLUME_FOG.density * 0.01 * 0.95, 9);
    expect([level.nearRange, level.farRange]).toEqual([25, VOLUME_FOG.farRange]);
    expect(readVolumeFog({ ...whole, mapLighting: environment.mapLighting })!.nearRange).toBe(VOLUME_FOG.nearRange);
    expect(readVolumeFog({ mapLighting: whole.mapLighting })).toBeNull();
    // A newer file names them (mapLighting.volumetricFog): read before the raw fields, under the same flags
    const named = readVolumeFog({ ...whole, mapLighting: { ...whole.mapLighting, volumetricFog: { density: 0.2, nearRange: 30, farRange: 90 } } })!;
    expect(named.extinction).toBeCloseTo(0.2 * 0.01 * 0.95, 9);
    expect([named.nearRange, named.farRange]).toEqual([30, 90]);
  });

  it('is null without the map\'s fog, or with any of its numbers missing', () => {
    expect(readGameFog(null)).toBeNull();
    expect(readGameFog({ mapLighting: {} })).toBeNull();
    expect(readGameFog({ mapLighting: { atmosphericFog: { ...environment.mapLighting.atmosphericFog, depthScale: 'far' } } })).toBeNull();
  });

  it('gives the shader the sky\'s tables and tints, the fog\'s settings, the floor and the exposure', () => {
    const sky = Object.fromEntries(['transmittance', 'scattering', 'sun', 'rayleighMul', 'rayleighAdd', 'mieMul', 'mieAdd', 'rayleighMulStrength',
      'rayleighAddStrength', 'mieMulStrength', 'mieAddStrength', 'mieStrength'].map(name => [name, { value: name }]));

    const uniforms = gameFogUniforms(THREE, sky, readGameFog(environment)!, 167, 8);

    expect(uniforms.gameFogTransmittance).toBe(sky['transmittance']);
    expect(uniforms.gameFogSkyMieStrength).toBe(sky['mieStrength']);
    expect((uniforms.gameFogA.value as THREE.Vector4).toArray()).toEqual([5, 300, LEVEL_FOG.mieFadeDistance, 1500]);
    expect((uniforms.gameFogB.value as THREE.Vector4).toArray()).toEqual([1, 120, LEVEL_FOG.mieStrength, 0.5]);
    expect((uniforms.gameFogD.value as THREE.Vector4).toArray()).toEqual([0, 5, 0, 5]);
    // The fog's light takes the camera's exposure and nothing else
    expect([uniforms.gameFogFloor.value, uniforms.gameFogExposure.value]).toEqual([167, 8]);
    // No volumetric fog: an extinction of 0 switches it off in the shader
    expect((uniforms.gameFogVolume.value as THREE.Vector4).toArray()).toEqual([0, 0, 0, 0]);
    expect(uniforms.gameFogVolumeSky.value).toHaveSize(5);

    const lit = gameFogUniforms(THREE, sky, readGameFog(whole)!, 167, 8);
    const volume = (lit.gameFogVolume.value as THREE.Vector4).toArray();
    expect(volume[0]).toBeCloseTo(0.00095, 9);
    expect(volume.slice(1, 3)).toEqual([25, 100]);
    expect(volume[3]).toBeCloseTo(1 / 120, 9);
    expect((lit.gameFogNatural.value as THREE.Vector4).toArray()).toEqual([0, 1, 80, 0]);
    expect(lit.gameFogVolumeSun.value.toArray()).toEqual([2 * 0.18, 0.5 * 2 * 0.18, 0.25 * 2 * 0.18]);
    expect(lit.gameFogVolumeSky.value[1].x).toBeCloseTo(0.1 * 0.5 * 100 / Math.PI, 9);
  });

  it('takes the transmittance by color, and the volumetric fog between its ranges along the view\'s depth', () => {
    // Per channel, as the game's pass has it (its vertex shader takes the red for all three)
    expect(FOG_GLSL).toContain('T = clamp(Tseg - sR * Tseg * gameFogA.x');
    expect(FOG_GLSL).toContain('vec3 gameFog(vec3 worldMeters, vec3 cameraMeters, out vec3 through)');
    expect(FOG_GLSL).toContain('float from = gameFogVolume.y / facing, to = min(D, gameFogVolume.z / facing);');
    expect(FOG_GLSL).toContain('T *= exp(-gameFogVolume.x * (to - from));');
    expect(FOG_FRAGMENT).toContain('varying vec3 vGameFog, vGameFogThrough;');
    expect(FOG_COLOR).toBe('gl_FragColor.rgb = gl_FragColor.rgb * vGameFogThrough + vGameFog * gameFogExposure;');
  });

  it('joins every lit material\'s shader once, after its own: the vertex\'s fog, then color x transmittance + inscatter x exposure', () => {
    const lit = new THREE.MeshStandardMaterial();
    const own = jasmine.createSpy('own');
    lit.onBeforeCompile = own;
    const drawn = new THREE.ShaderMaterial();
    const root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [lit, drawn]), new THREE.Group());
    const ready = new WeakSet<THREE.Material>();
    const uniforms = { gameFogExposure: { value: 8 } };

    withGameFog(root, uniforms, ready);
    withGameFog(root, uniforms, ready);

    const shader = { uniforms: {}, vertexShader: 'a\n#include <worldpos_vertex>\nb', fragmentShader: 'c\n#include <opaque_fragment>\nd' } as unknown as THREE.WebGLProgramParametersWithUniforms;
    lit.onBeforeCompile(shader, null as never);
    expect(own).toHaveBeenCalledTimes(1);
    expect(shader.vertexShader.startsWith(FOG_VERTEX)).toBeTrue();
    expect(shader.vertexShader).toContain(`#include <worldpos_vertex>\n${FOG_PLACE}`);
    // Where the vertex stands in the world, a piece of an instanced set by its own instance's matrix
    expect(FOG_PLACE.replace(/\s+/g, ' ')).toContain('#ifdef USE_INSTANCING gameFogAt = instanceMatrix * gameFogAt; #endif');
    expect(FOG_PLACE).toContain('gameFog((modelMatrix * gameFogAt).xyz, cameraPosition, vGameFogThrough);');
    // In the game's axes as a court's file is turned: the game's x is the scene's -z, its y the scene's -x
    expect(FOG_VERTEX).toContain('vec3 gameAxes(vec3 scene) { return vec3(-scene.z, -scene.x, scene.y); }');
    expect(FOG_VERTEX).toContain('vec3 P = gameAxes(worldMeters + vec3(0.0, gameFogFloor, 0.0)) / 3.048;');
    expect(shader.fragmentShader.startsWith(FOG_FRAGMENT)).toBeTrue();
    expect(shader.fragmentShader).toContain(`#include <opaque_fragment>\n\t${FOG_COLOR}`);
    expect(shader.uniforms['gameFogExposure']).toBe(uniforms.gameFogExposure);
    expect(ready.has(drawn)).toBeFalse();
  });

  it('names the fog in a lit material\'s program cache key, after the key it had: a material without the fog never draws with a fogged one\'s program', () => {
    const fogged = new THREE.MeshStandardMaterial(), bare = new THREE.MeshStandardMaterial(), coated = new THREE.MeshStandardMaterial();
    coated.customProgramCacheKey = () => 'coating';
    const plain = bare.customProgramCacheKey();
    const root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [fogged, coated]));

    withGameFog(root, { gameFogExposure: { value: 8 } }, new WeakSet<THREE.Material>());

    expect(fogged.customProgramCacheKey()).toBe(`${plain}|${FOG_PATCH}`);
    expect(coated.customProgramCacheKey()).toBe(`coating|${FOG_PATCH}`);
    // three.js shares a program between materials with one key: the fogged one's has the fog's two tables as
    // samplers, which only a fogged material gives their texture units
    expect(fogged.customProgramCacheKey()).not.toBe(bare.customProgramCacheKey());
  });

  it('shows the sky through the fog as the farthest thing there is, by pixel, once', () => {
    const sky = { fragmentShader: 'uniform float x;\nvoid main() {\n  gl_FragColor = vec4(1.0);\n  #include <tonemapping_fragment>\n}', uniforms: { x: { value: 1 } } as Record<string, { value: unknown }>, needsUpdate: false };
    const uniforms = { gameFogExposure: { value: 2 } };

    expect(fogTheSky(sky, uniforms)).toBeTrue();
    expect(fogTheSky(sky, uniforms)).toBeFalse();

    expect(sky.uniforms['gameFogExposure']).toBe(uniforms.gameFogExposure);
    expect(sky.needsUpdate).toBeTrue();
    expect(sky.fragmentShader).toContain(FOG_GLSL);
    expect(sky.fragmentShader).toContain(`gameFog(cameraPosition + normalize(vDirection) * ${SKY_FOG_METERS.toFixed(1)}, cameraPosition, skyFogThrough)`);
    expect(sky.fragmentShader).toContain('gl_FragColor.rgb = gl_FragColor.rgb * skyFogThrough + skyFog * gameFogExposure;');
    // Beyond the fog's longest fade (20000 units of 3.048 m)
    expect(SKY_FOG_METERS).toBeGreaterThan(LEVEL_FOG.mieFadeDistance * 3.048);
    // A shader that is not the sky's is left as it is
    const other = { fragmentShader: 'void main() {}', uniforms: {}, needsUpdate: false };
    expect(fogTheSky(other, uniforms)).toBeFalse();
    expect(other.fragmentShader).toBe('void main() {}');
  });

  it('fogs a light bridge\'s hard light in its own shaders, per vertex, and through withGameFog once', () => {
    const made = () => {
      const material = new THREE.ShaderMaterial({
        vertexShader: 'void main() {\n  vec4 local = vec4(position, 1.0);\n  vec4 mv = modelViewMatrix * local;\n  gl_Position = projectionMatrix * mv;\n}',
        fragmentShader: 'void main() {\n  gl_FragColor = vec4(1.0);\n  #include <tonemapping_fragment>\n}',
      });
      material.userData['hardLight'] = true;
      return material;
    };
    const uniforms = { gameFogExposure: { value: 2 } };

    const bridge = made();
    expect(fogHardLight(bridge, uniforms)).toBeTrue();
    expect(fogHardLight(bridge, uniforms)).toBeFalse();
    expect(bridge.vertexShader).toContain(FOG_VERTEX);
    expect(bridge.vertexShader).toContain('vGameFog = gameFog((modelMatrix * local).xyz, cameraPosition, vGameFogThrough);');
    expect(bridge.fragmentShader).toContain(`${FOG_FRAGMENT}\nvoid main() {`);
    expect(bridge.fragmentShader).toContain(FOG_COLOR);
    expect(bridge.uniforms['gameFogExposure']).toBe(uniforms.gameFogExposure);

    // Its beam is added to what is behind it, which has the fog's light already: only what the fog lets through of it
    const beam = made();
    beam.userData['hardLight'] = 'lightBeam';
    expect(fogHardLight(beam, uniforms)).toBeTrue();
    expect(beam.fragmentShader).toContain(FOG_THROUGH);
    expect(beam.fragmentShader).not.toContain(FOG_COLOR);

    // Through withGameFog: the bridge's material, not another drawn by its own shaders
    const walled = made(), plain = new THREE.ShaderMaterial();
    const root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [walled, plain]));
    withGameFog(root, uniforms, new WeakSet<THREE.Material>());
    expect(walled.vertexShader).toContain('vGameFog');
    expect(plain.vertexShader).not.toContain('vGameFog');
  });

  it('is worked out at each pixel where a piece asks for it: the place is passed on, the fog is the fragment shader\'s', () => {
    const shader = { vertexShader: `${FOG_VERTEX}\nvoid main() {\n${FOG_PLACE}\n}`, fragmentShader: `${FOG_FRAGMENT}\nvoid main() {\n${FOG_COLOR}\n}` };

    expect(fogByPixel(shader)).toBeTrue();

    expect(shader.vertexShader).toContain('varying vec3 vGameFogAt;');
    expect(shader.vertexShader).toContain('vGameFogAt = (modelMatrix * gameFogAt).xyz;');
    expect(shader.fragmentShader).toContain('varying vec3 vGameFogAt;');
    expect(shader.fragmentShader).toContain('uniform float gameFogExposure;');
    expect(shader.fragmentShader).toContain('gameFog(vGameFogAt, cameraPosition, gameFogThrough)');
    expect(shader.fragmentShader).toContain('gl_FragColor.rgb * gameFogThrough + gameFogLight * gameFogExposure');
    expect(shader.fragmentShader.indexOf('vec3 gameFog(')).toBeLessThan(shader.fragmentShader.indexOf('void main() {'));
    for (const text of [shader.vertexShader, shader.fragmentShader]) expect(text).not.toMatch(/vGameFog\b|vGameFogThrough/);
    // Once, and never for a shader without the fog
    const { vertexShader, fragmentShader } = shader;
    expect(fogByPixel(shader)).toBeFalse();
    expect(shader).toEqual({ vertexShader, fragmentShader });
    expect(fogByPixel({ vertexShader: 'void main() {}', fragmentShader: 'void main() {}' })).toBeFalse();
  });
});

import * as THREE from 'three';
import { FOG_VERTEX, GAME_FOG_ACTIVE, gameFogUniforms, LEVEL_FOG, readGameFog, withGameFog } from './gameFog';

describe('gameFog', () => {
  const environment = {
    mapLighting: { atmosphericFog: { offset: 5, nearFalloff: 300, intensity: 1, depthScale: 1500, falloffUp: 5, falloffDown: 5, skyFogIntensity: 120, inscattering: 0.5 } },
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
    expect([uniforms.gameFogFloor.value, uniforms.gameFogExposure.value]).toEqual([167, 8]);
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
    expect(shader.vertexShader).toContain('vGameFog = gameFog((modelMatrix * vec4(transformed, 1.0)).xyz, cameraPosition);');
    // In the game's axes as a court's file is turned: the game's x is the scene's -z, its y the scene's -x
    expect(FOG_VERTEX).toContain('vec3 gameAxes(vec3 scene) { return vec3(-scene.z, -scene.x, scene.y); }');
    expect(FOG_VERTEX).toContain('vec3 P = gameAxes(worldMeters + vec3(0.0, gameFogFloor, 0.0)) / 3.048;');
    expect(shader.fragmentShader).toContain('gl_FragColor.rgb = gl_FragColor.rgb * vGameFog.a + vGameFog.rgb * gameFogExposure;');
    expect(shader.uniforms['gameFogExposure']).toBe(uniforms.gameFogExposure);
    expect(ready.has(drawn)).toBeFalse();
  });
});

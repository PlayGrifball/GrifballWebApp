import * as THREE from 'three';
import { FOG_GLSL, FOG_PATCH, FOG_VERTEX, fogHardLight, fogTheSky, GAME_FOG_ACTIVE, GAME_FOG_LIGHT, gameFogUniforms, LEVEL_FOG, readGameFog, SKY_FOG_METERS, withGameFog } from './gameFog';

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
    // The inscatter's exposure carries the fitted strength of the fog's light
    expect([uniforms.gameFogFloor.value, uniforms.gameFogExposure.value]).toEqual([167, 8 * GAME_FOG_LIGHT]);
    expect(GAME_FOG_LIGHT).toBe(5.5);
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
    expect(sky.fragmentShader).toContain(`gameFog(cameraPosition + normalize(vDirection) * ${SKY_FOG_METERS.toFixed(1)}, cameraPosition)`);
    expect(sky.fragmentShader).toContain('gl_FragColor.rgb = gl_FragColor.rgb * skyFog.a + skyFog.rgb * gameFogExposure;');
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
    expect(bridge.vertexShader).toContain('vGameFog = gameFog((modelMatrix * local).xyz, cameraPosition);');
    expect(bridge.fragmentShader).toContain('gl_FragColor.rgb = gl_FragColor.rgb * vGameFog.a + vGameFog.rgb * gameFogExposure;');
    expect(bridge.uniforms['gameFogExposure']).toBe(uniforms.gameFogExposure);

    // Through withGameFog: the bridge's material, not another drawn by its own shaders
    const walled = made(), plain = new THREE.ShaderMaterial();
    const root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [walled, plain]));
    withGameFog(root, uniforms, new WeakSet<THREE.Material>());
    expect(walled.vertexShader).toContain('vGameFog');
    expect(plain.vertexShader).not.toContain('vGameFog');
  });
});

import * as THREE from 'three';
import { AMBIENT_FRAGMENT, KEPT_GLSL, PROBE_LIGHT, AMBIENT_LINE, AMBIENT_PATCH, GAME_SKY_REACH, gameAmbientUniforms, PICTURE_LINE, readGameAmbient, SKY_VISIBILITY, withGameAmbient } from './gameAmbient';
import { FOG_PATCH, withGameFog } from './gameFog';

describe('gameAmbient', () => {
  // As the render service writes it: the level's dws sky, and the map's Light & Atmosphere settings with its flag sets
  const sky = {
    skyTint: [0.846873, 0.846873, 0.846873], intensity: 1,
    colorPositiveZ: [0.191202, 0.266356, 0.428691], colorPositiveX: [0.036889, 0.052861, 0.0865], colorNegativeX: [0.155926, 0.223228, 0.366253],
    colorPositiveY: [0.003347, 0.006995, 0.009721], colorNegativeY: [0.846873, 0.745404, 0.723055],
  };
  const environment = { dws: { sky }, mapLighting: { skyLightIntensity: 100, fields: { 11: [0, 1, 3, 5], 12: [8, 9] } } };

  it('reads the level\'s sky colors and its tint times the map\'s sky intensity, a plain copy where the map overrides it', () => {
    const ambient = readGameAmbient(environment)!;

    // pvSkyTint = 0.846873 x 100
    expect(ambient.tint[0]).toBeCloseTo(84.6873, 4);
    expect(ambient.colors[0]).toEqual([0.191202, 0.266356, 0.428691]);
    expect(ambient.colors[4]).toEqual([0.846873, 0.745404, 0.723055]);
    // The level's own intensity where the map's flag (bit 5 of its first set) is not set; the map's where the file has no sets
    expect(readGameAmbient({ ...environment, mapLighting: { skyLightIntensity: 100, fields: { 11: [0, 1], 12: [] } } })!.tint[0]).toBeCloseTo(0.846873, 6);
    expect(readGameAmbient({ ...environment, mapLighting: { skyLightIntensity: 100 } })!.tint[0]).toBeCloseTo(84.6873, 4);
    expect(readGameAmbient({ dws: { sky: { ...sky, intensity: 1.5 } } })!.tint[0]).toBeCloseTo(0.846873 * 1.5, 6);
    // The game clamps the intensity at 0
    expect(readGameAmbient({ ...environment, mapLighting: { skyLightIntensity: -3 } })!.tint).toEqual([0, 0, 0]);
  });

  it('is null without the level\'s sky, or with one of its colors missing', () => {
    expect(readGameAmbient(null)).toBeNull();
    expect(readGameAmbient({ dws: {} })).toBeNull();
    expect(readGameAmbient({ dws: { sky: { ...sky, colorNegativeX: [1, 2] } } })).toBeNull();
    expect(readGameAmbient({ dws: { sky: { ...sky, skyTint: 'gray' } } })).toBeNull();
  });

  it('gives the shader the five colors times the tint, the fitted reach, and none of the surroundings\' diffuse light', () => {
    const uniforms = gameAmbientUniforms(THREE, readGameAmbient(environment)!);

    // An up-facing surface's light before the visibility: 84.6873 x (0.1912, 0.2664, 0.4287)
    const up = uniforms.gameSkyUp.value.toArray();
    expect(up[0]).toBeCloseTo(16.1924, 3);
    expect(up[1]).toBeCloseTo(22.5570, 3);
    expect(up[2]).toBeCloseTo(36.3047, 3);
    expect(uniforms.gameSkyYNegative.value.x).toBeCloseTo(71.7194, 3);
    expect(uniforms.gameSkyReach.value).toBe(GAME_SKY_REACH);
    expect(uniforms.gameSkyPicture.value).toBe(0);
    expect(gameAmbientUniforms(THREE, readGameAmbient(environment)!, 1).gameSkyReach.value).toBe(1);
  });

  it('keeps the game\'s formula: the cube by the way a surface faces in the game\'s axes, the visibility by its height and distance', () => {
    // The game's axes as a court's file is turned
    expect(AMBIENT_FRAGMENT).toContain('vec3 gameAxes(vec3 scene) { return vec3(-scene.z, -scene.x, scene.y); }');
    expect(AMBIENT_FRAGMENT).toContain('s.z * (n.z > 0.0 ? gameSkyUp : 0.5 * gameSkyUp) + s.x * (n.x > 0.0 ? gameSkyXPositive : gameSkyXNegative) + s.y * (n.y > 0.0 ? gameSkyYPositive : gameSkyYNegative)');
    expect(AMBIENT_FRAGMENT).toContain('float B = 0.6 + 0.4 * n.z;');
    expect(AMBIENT_FRAGMENT).toContain('float visibility = mix(B, B * depth, master);');
    // The level's scalars: half the sky within 150 units, all of it from 1500; the near scaling gone between 300 and 400
    expect(AMBIENT_FRAGMENT).toContain('float depth = mix(0.5, 1.0, clamp((d - 150.0) / 1350.0, 0.0, 1.0));');
    expect(AMBIENT_FRAGMENT).toContain('float master = mix(1.0, 0.0, clamp((d - 300.0) / 100.0, 0.0, 1.0));');
    expect(SKY_VISIBILITY.depthNear).toBe(0.5);
    // The one fitted number of the court's light, within what a sky's visibility can be
    expect(GAME_SKY_REACH).toBeGreaterThan(0);
    expect(GAME_SKY_REACH).toBeLessThanOrEqual(1);
  });

  it('takes the light probes\' visibility and bounced light where a court has them, and the game\'s share of it that a part metal surface keeps', () => {
    // No probes until a shader that has them says so
    expect(PROBE_LIGHT).toContain('vec4 gameProbeLight = vec4( 0.0, 0.0, 0.0, - 1.0 );');
    expect(AMBIENT_FRAGMENT).toContain('if (gameProbeLight.a >= 0.0 && gameSkyReach > 0.0) return gameProbeLight.a * cube + gameProbeLight.rgb;');
    // (1 - F), F0 with the metal's color in it, over what three.js takes off by itself; three.js's own share without probes
    expect(KEPT_GLSL).toContain('if ( gameProbeLight.a < 0.0 ) return 1.0;');
    expect(KEPT_GLSL).toContain('float fresnel = held + ( max( smoothness, held ) - held ) * pow( 1.0 - saturate( dot( normal, viewDir ) ), 5.0 );');
    expect(KEPT_GLSL).toContain('return ( 1.0 - fresnel ) / max( 1.0 - single.g - multiple.g, 0.01 );');
    // three.js's own names, as its standard shader has them
    expect(THREE.ShaderChunk.lights_physical_pars_fragment).toContain('void computeMultiscattering( const in vec2 fab');
  });

  it('joins every lit material\'s shader once, after its own: pi times the sky light into three.js\'s irradiance, the surroundings\' diffuse light scaled away', () => {
    // three.js's own lines, as its shader chunks have them
    expect(THREE.ShaderChunk.lights_fragment_begin).toContain(AMBIENT_LINE);
    expect(THREE.ShaderChunk.lights_fragment_maps).toContain(PICTURE_LINE);
    const lit = new THREE.MeshStandardMaterial();
    const own = jasmine.createSpy('own');
    lit.onBeforeCompile = own;
    const drawn = new THREE.ShaderMaterial();
    const root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [lit, drawn]), new THREE.Group());
    const ready = new WeakSet<THREE.Material>();
    const uniforms = gameAmbientUniforms(THREE, readGameAmbient(environment)!);
    const untouched = drawn.onBeforeCompile;

    withGameAmbient(THREE, root, uniforms, ready);
    withGameAmbient(THREE, root, uniforms, ready);

    expect(drawn.onBeforeCompile).toBe(untouched);
    const shader = { uniforms: {} as Record<string, unknown>, vertexShader: 'a', fragmentShader: 'c\nvoid main() {\n#include <lights_fragment_begin>\n#include <lights_fragment_maps>\nd' } as unknown as THREE.WebGLProgramParametersWithUniforms;
    lit.onBeforeCompile(shader, null as never);
    expect(own).toHaveBeenCalledTimes(1);
    expect(shader.uniforms['gameSkyUp']).toBe(uniforms.gameSkyUp);
    expect(shader.fragmentShader.startsWith(AMBIENT_FRAGMENT)).toBeTrue();
    expect(shader.fragmentShader).toContain('irradiance += gameKept( material, geometryNormal, geometryViewDir ) * PI * gameAmbient( inverseTransformDirection( geometryNormal, viewMatrix ), length( vViewPosition ) );');
    expect(shader.fragmentShader).toContain('iblIrradiance += getIBLIrradiance( geometryNormal ) * gameSkyPicture;');
    expect(shader.fragmentShader).not.toContain('#include <lights_fragment_begin>');
    // A shader without three.js's lights (an unlit material's) is left as it is
    const unlit = { uniforms: {}, vertexShader: 'a', fragmentShader: 'no lights here' } as unknown as THREE.WebGLProgramParametersWithUniforms;
    lit.onBeforeCompile(unlit, null as never);
    expect(unlit.fragmentShader).toBe('no lights here');
  });

  it('keeps a fogged material and one without the fog on programs of their own, though the sky light joined both last', () => {
    // As in the scene: the court's pieces take the fog, then the sky light; a piece of another scene (the watched
    // player's arms) the sky light alone. three.js shares a program between materials with one program cache key
    const court = new THREE.MeshStandardMaterial(), arms = new THREE.MeshStandardMaterial(), second = new THREE.MeshStandardMaterial();
    const plain = arms.customProgramCacheKey();
    const group = (...materials: THREE.Material[]) => new THREE.Group().add(...materials.map(material => new THREE.Mesh(new THREE.BufferGeometry(), material)));
    const fogged = group(court, second), all = group(arms).add(fogged);
    const uniforms = gameAmbientUniforms(THREE, readGameAmbient(environment)!);

    withGameFog(fogged, { gameFogTransmittance: { value: null }, gameFogScattering: { value: null } }, new WeakSet<THREE.Material>());
    withGameAmbient(THREE, all, uniforms, new WeakSet<THREE.Material>());

    // The shaders differ: the court's has the fog's tables (samplers), the arms' has not
    const built = (material: THREE.Material) => {
      const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '#include <worldpos_vertex>', fragmentShader: '#include <lights_fragment_begin>\n#include <opaque_fragment>' };
      material.onBeforeCompile(shader as unknown as THREE.WebGLProgramParametersWithUniforms, null as never);
      return shader;
    };
    expect('gameFogTransmittance' in built(court).uniforms).toBeTrue();
    expect('gameFogTransmittance' in built(arms).uniforms).toBeFalse();
    // So do the keys; two materials patched alike share theirs
    expect(arms.customProgramCacheKey()).toBe(`${plain}|${AMBIENT_PATCH}`);
    expect(court.customProgramCacheKey()).toBe(`${plain}|${FOG_PATCH}|${AMBIENT_PATCH}`);
    expect(court.customProgramCacheKey()).not.toBe(arms.customProgramCacheKey());
    expect(second.customProgramCacheKey()).toBe(court.customProgramCacheKey());
  });
});

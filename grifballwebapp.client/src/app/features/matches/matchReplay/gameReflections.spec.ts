import * as THREE from 'three';
import { gameGrazingUniforms, GRAZING_AT, GRAZING_GLSL, GRAZING_PATCH, withGameGrazing } from './gameReflections';

describe('gameReflections', () => {
  /** A material's fragment shader as three.js would compile it from `source`, after the material's own patches. */
  const compiled = (material: THREE.Material, source: string) => {
    const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: source, vertexShader: '' };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };

  it('has every lit standard material mirror its surroundings at a grazing angle only as far as the game does: max(1 - roughness, F0)', () => {
    const root = new THREE.Group();
    const wall = new THREE.MeshStandardMaterial(), glow = new THREE.MeshBasicMaterial(), drawn = new THREE.ShaderMaterial();
    root.add(new THREE.Mesh(undefined, wall), new THREE.Mesh(undefined, [glow, drawn]), new THREE.Group());
    const uniforms = gameGrazingUniforms(), ready = new WeakSet<THREE.Material>();
    const before = [glow.customProgramCacheKey(), drawn.customProgramCacheKey()];

    withGameGrazing(root, uniforms, ready);

    const shader = compiled(wall, `void main() {\n${GRAZING_AT}\n}`);
    expect(shader.uniforms['gameGrazing']).toBe(uniforms.gameGrazing);
    expect(uniforms.gameGrazing.value).toBe(1);
    // Set just before the reflections are worked out, after the lights' highlights
    expect(shader.fragmentShader).toBe(`uniform float gameGrazing;\nvoid main() {\n${GRAZING_GLSL}${GRAZING_AT}\n}`);
    expect(GRAZING_GLSL).toContain('float gameF90 = max( 1.0 - roughnessFactor, max( gameF0.r, max( gameF0.g, gameF0.b ) ) );');
    expect(GRAZING_GLSL).toContain('vec3 gameF0 = mix( material.specularColor, diffuseColor.rgb, metalnessFactor );');
    expect(GRAZING_GLSL).toContain('material.specularF90 = mix( material.specularF90, gameF90, gameGrazing );');
    expect(wall.customProgramCacheKey()).toContain(GRAZING_PATCH);
    // What is not a standard material is left as it was
    expect([glow.customProgramCacheKey(), drawn.customProgramCacheKey()]).toEqual(before);
    expect([ready.has(wall), ready.has(glow), ready.has(drawn)]).toEqual([true, false, false]);
  });

  it('joins a material once, and leaves a shader without the reflections\' place as it is', () => {
    const root = new THREE.Group();
    const wall = new THREE.MeshStandardMaterial();
    root.add(new THREE.Mesh(undefined, wall));
    const uniforms = gameGrazingUniforms(), ready = new WeakSet<THREE.Material>();
    withGameGrazing(root, uniforms, ready);
    const key = wall.customProgramCacheKey();

    withGameGrazing(root, uniforms, ready);

    expect(wall.customProgramCacheKey()).toBe(key);
    const shader = compiled(wall, 'void main() {}');
    expect(shader.fragmentShader).toBe('void main() {}');
    expect(shader.uniforms['gameGrazing']).toBeUndefined();
  });
});

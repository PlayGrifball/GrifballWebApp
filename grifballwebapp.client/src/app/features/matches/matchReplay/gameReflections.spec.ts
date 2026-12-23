import * as THREE from 'three';
import { gameGrazingUniforms, GRAZING_AT, GRAZING_GLSL, GRAZING_PATCH, HIGHLIGHT_AT, HIGHLIGHT_GLSL, withGameGrazing } from './gameReflections';

describe('gameReflections', () => {
  /** A material's fragment shader as three.js would compile it from `source`, after the material's own patches. */
  const compiled = (material: THREE.Material, source: string) => {
    const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: source, vertexShader: '' };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };

  it('gives every lit standard material the game\'s specular terms: the Fresnel term\'s grazing value and the highlights\' geometry term', () => {
    const root = new THREE.Group();
    const wall = new THREE.MeshStandardMaterial(), glow = new THREE.MeshBasicMaterial(), drawn = new THREE.ShaderMaterial();
    root.add(new THREE.Mesh(undefined, wall), new THREE.Mesh(undefined, [glow, drawn]), new THREE.Group());
    const uniforms = gameGrazingUniforms(), ready = new WeakSet<THREE.Material>();
    const before = [glow.customProgramCacheKey(), drawn.customProgramCacheKey()];

    withGameGrazing(root, uniforms, ready);

    const shader = compiled(wall, `${HIGHLIGHT_AT}\nvoid main() {\n${GRAZING_AT}\n}`);
    expect(shader.uniforms['gameGrazing']).toBe(uniforms.gameGrazing);
    expect(uniforms.gameGrazing.value).toBe(1);
    // The grazing value is set as soon as the material is ready, before any light; three.js's way of taking a light is
    // kept under another name, still included by its own name (the contact shading looks for it), and the game's put round it
    expect(shader.fragmentShader).toBe(`uniform float gameGrazing;\n${HIGHLIGHT_GLSL}\nvoid main() {\n${GRAZING_AT}${GRAZING_GLSL}\n}`);
    expect(HIGHLIGHT_GLSL).toContain(HIGHLIGHT_AT);
    expect(GRAZING_GLSL).toContain('float gameF90 = max( 1.0 - roughnessFactor, max( gameF0.r, max( gameF0.g, gameF0.b ) ) );');
    expect(GRAZING_GLSL).toContain('vec3 gameF0 = mix( material.specularColor, diffuseColor.rgb, metalnessFactor );');
    expect(GRAZING_GLSL).toContain('material.specularF90 = mix( material.specularF90, gameF90, gameGrazing );');
    // k = ((1 + roughness) / 2)^2, V = 1 / ((n.l (1 - k) + k) (n.v (1 - k) + k)), over three.js's own term
    expect(HIGHLIGHT_GLSL).toContain('float gameK = pow2( 0.5 + 0.5 * material.roughness );');
    expect(HIGHLIGHT_GLSL).toContain('float gameV = 1.0 / max( ( gameNL * ( 1.0 - gameK ) + gameK ) * ( gameNV * ( 1.0 - gameK ) + gameK ), EPSILON );');
    expect(HIGHLIGHT_GLSL).toContain('float gameOver = gameV / max( V_GGX_SmithCorrelated( pow2( material.roughness ), gameNL, gameNV ), EPSILON );');
    expect(HIGHLIGHT_GLSL).toContain('mix( 1.0, gameOver, gameGrazing )');
    expect(wall.customProgramCacheKey()).toContain(GRAZING_PATCH);
    // What is not a standard material is left as it was
    expect([glow.customProgramCacheKey(), drawn.customProgramCacheKey()]).toEqual(before);
    expect([ready.has(wall), ready.has(glow), ready.has(drawn)]).toEqual([true, false, false]);
  });

  // Draws with WebGL: the patched standard shader is compiled, and the context is given back
  it('compiles, where the browser can draw WebGL', () => {
    const canvas = document.createElement('canvas');
    if (!canvas.getContext('webgl2')) { pending('This browser has no WebGL.'); return; }
    const renderer = new THREE.WebGLRenderer({ canvas });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const scene = new THREE.Scene();
    const geometry = new THREE.BufferGeometry();
    for (const [name, size] of [['position', 3], ['normal', 3]] as const) geometry.setAttribute(name, new THREE.BufferAttribute(new Float32Array(size * 3), size));
    scene.add(new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({ metalness: 1, roughness: 0.35 })), new THREE.DirectionalLight());
    withGameGrazing(scene, gameGrazingUniforms(), new WeakSet<THREE.Material>());

    renderer.compile(scene, new THREE.PerspectiveCamera());
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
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

import * as THREE from 'three';
import { DIFFUSE_CHUNK, DIFFUSE_GLSL, DIFFUSE_LINE, DIFFUSE_PATCH, DIFFUSE_UNIFORM, gameDiffuseUniforms, HIGHLIGHT_GLSL, HIGHLIGHT_LINE, withGameDiffuse, withGameDiffuseChunk } from './gameDiffuse';

describe('gameDiffuse', () => {
  let chunk: string;
  beforeEach(() => { chunk = THREE.ShaderChunk[DIFFUSE_CHUNK]; });
  afterEach(() => { THREE.ShaderChunk[DIFFUSE_CHUNK] = chunk; });

  it('puts the game\'s diffuse terms beside three.js\'s own in its standard direct light, once', () => {
    const plain = chunk.split(DIFFUSE_UNIFORM).join('').replace(DIFFUSE_GLSL, DIFFUSE_LINE).replace(HIGHLIGHT_GLSL, HIGHLIGHT_LINE);
    THREE.ShaderChunk[DIFFUSE_CHUNK] = plain;
    expect(plain.split(DIFFUSE_LINE)).toHaveSize(2);
    expect(plain.split(HIGHLIGHT_LINE)).toHaveSize(2);

    expect(withGameDiffuseChunk(THREE)).toBeTrue();

    const made = THREE.ShaderChunk[DIFFUSE_CHUNK];
    expect(made).toBe(DIFFUSE_UNIFORM + plain.replace(DIFFUSE_LINE, DIFFUSE_GLSL).replace(HIGHLIGHT_LINE, HIGHLIGHT_GLSL));
    // three.js's own (1 - F) at gameDiffuse 0; the game's (1 - F), (1 - r / 3) and Disney term at 1
    expect(DIFFUSE_GLSL).toContain('mix( 1.0 - F, ( 1.0 - min( gameF, vec3( 1.0 ) ) ) * ( 1.0 - gameRough / 3.0 ) * gameDisney, gameDiffuse )');
    expect(DIFFUSE_GLSL).toContain('float gameRetro = gameRough * ( 2.0 * dotVH * dotVH + 0.5 ) - 1.0;');
    expect(DIFFUSE_GLSL).toContain('float gameDisney = ( 1.0 + pow( 1.0 - dotNL, 5.0 ) * gameRetro ) * ( 1.0 + pow( 1.0 - gameNV, 5.0 ) * gameRetro );');
    // F0 the blended specular color (a metal's share of the base color), rising to max(1 - r, F0) at a grazing angle
    expect(DIFFUSE_GLSL).toContain('vec3 gameF0 = min( material.specularColorBlended, vec3( 1.0 - gameRough ) );');
    expect(DIFFUSE_GLSL).toContain('vec3 gameF = material.specularColorBlended + ( max( vec3( 1.0 - gameRough ), gameF0 ) - gameF0 ) * pow( 1.0 - dotVH, 5.0 );');

    // The game's highlight: GGX's lobe without its 1 / pi (the light is pi times the game's value), the game's own visibility term
    expect(HIGHLIGHT_GLSL).toContain('float gameA = pow4( material.roughness ), gameK = pow2( ( 1.0 + material.roughness ) / 2.0 );');
    expect(HIGHLIGHT_GLSL).toContain('gameA / ( pow2( gameNH * gameNH * ( gameA - 1.0 ) + 1.0 ) * ( gameK + dotNL * ( 1.0 - gameK ) ) * ( gameK + saturate( dot( geometryNormal, geometryViewDir ) ) * ( 1.0 - gameK ) ) )');
    expect(HIGHLIGHT_GLSL).toContain('mix( irradiance * specularBRDF * material.multiScatteringCompensation, irradiance * RECIPROCAL_PI * min( gameSpecF, vec3( 1.0 ) ) * gameLobe, gameDiffuse )');

    // Again: the chunk stays as it is
    expect(withGameDiffuseChunk(THREE)).toBeTrue();
    expect(THREE.ShaderChunk[DIFFUSE_CHUNK]).toBe(made);
  });

  it('leaves a chunk that is not the one it knows', () => {
    const other = chunk.split(DIFFUSE_UNIFORM).join('').replace(DIFFUSE_GLSL, DIFFUSE_LINE).replace(HIGHLIGHT_GLSL, HIGHLIGHT_LINE).replace(DIFFUSE_LINE, 'reflectedLight.directDiffuse += irradiance;');
    THREE.ShaderChunk[DIFFUSE_CHUNK] = other;

    expect(withGameDiffuseChunk(THREE)).toBeFalse();

    expect(THREE.ShaderChunk[DIFFUSE_CHUNK]).toBe(other);
  });

  it('has every lit standard material read the game\'s diffuse light, its shader left as it is', () => {
    const root = new THREE.Group();
    const floor = new THREE.MeshStandardMaterial(), glow = new THREE.MeshBasicMaterial();
    root.add(new THREE.Mesh(undefined, floor), new THREE.Mesh(undefined, [glow]), new THREE.Group());
    const uniforms = gameDiffuseUniforms(), ready = new WeakSet<THREE.Material>();
    const before = glow.customProgramCacheKey();

    withGameDiffuse(root, uniforms, ready);

    const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: 'void main() {}', vertexShader: '' };
    floor.onBeforeCompile(shader as never, null as never);
    expect(shader.uniforms['gameDiffuse']).toBe(uniforms.gameDiffuse);
    expect(uniforms.gameDiffuse.value).toBe(1);
    expect(shader.fragmentShader).toBe('void main() {}');
    // Its own program: one that does not name the uniform reads it as 0, three.js's own light
    expect(floor.customProgramCacheKey()).toContain(DIFFUSE_PATCH);
    expect(glow.customProgramCacheKey()).toBe(before);
    expect([ready.has(floor), ready.has(glow)]).toEqual([true, false]);

    // Once
    const key = floor.customProgramCacheKey();
    withGameDiffuse(root, uniforms, ready);
    expect(floor.customProgramCacheKey()).toBe(key);
  });
});

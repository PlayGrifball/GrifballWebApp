import * as THREE from 'three';
import { BAKED_CUBEMAP_HEIGHT, BAKED_GLSL, BAKED_PATCH, BAKED_UNIFORMS, DIFFUSE_LINE, gameBakedUniforms, MIRRORED_AT, MIRRORED_GLSL, withGameBakedMirrors } from './gameBakedMirrors';
import { FACE_AT, FACE_GLSL } from './gameScreenMirrors';
import { gameVolumeUniforms, VOLUME_CHUNK, VOLUME_LINE } from './gameReflectionVolume';

describe('gameBakedMirrors', () => {
  /** A material's fragment shader as three.js would compile it from `source`, after the material's own patches. */
  const compiled = (material: THREE.Material, source: string) => {
    const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: source, vertexShader: '' };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };
  const joined = (...materials: THREE.Material[]) => {
    const root = new THREE.Group(), volume = gameVolumeUniforms(THREE), uniforms = gameBakedUniforms(volume), ready = new WeakSet<THREE.Material>();
    root.add(new THREE.Mesh(undefined, materials), new THREE.Group());
    withGameBakedMirrors(THREE, root, uniforms, ready);
    return { root, volume, uniforms, ready };
  };

  it('has every lit standard material mirror the map\'s own cubemaps, and read the scene\'s surroundings nowhere', () => {
    const wall = new THREE.MeshStandardMaterial(), glow = new THREE.MeshBasicMaterial(), before = glow.customProgramCacheKey();
    const { root, volume, uniforms, ready } = joined(wall, glow);

    const shader = compiled(wall, `void main() {}\n#include <${VOLUME_CHUNK}>\n${MIRRORED_AT}`);
    // The volume's own uniforms, shared with who else reads them, and the cubemap of the whole map: none yet
    for (const name of ['gameVolumeMap', 'gameVolumeMin', 'gameVolumeMax', 'gameVolumeAt', 'gameVolumeOn'] as const) expect(shader.uniforms[name]).toBe(volume[name]);
    expect(shader.uniforms['gameMapMap']).toBe(uniforms.gameMapMap);
    expect(uniforms.gameMapMap.value).toBeNull();
    expect(BAKED_CUBEMAP_HEIGHT).toBeCloseTo(304.8, 9);
    // three.js's two lines that read the surroundings for what a court's material takes are gone: it reads no picture more
    const chunk = THREE.ShaderChunk[VOLUME_CHUNK];
    for (const line of [VOLUME_LINE, DIFFUSE_LINE]) {
      expect(chunk.split(line)).toHaveSize(2);
      expect(shader.fragmentShader).not.toContain(line);
    }
    expect(shader.fragmentShader).toBe(`${BAKED_UNIFORMS}void main() {}\n${chunk.replace(VOLUME_LINE, BAKED_GLSL).replace(DIFFUSE_LINE, 'vec4 envMapColor = vec4( 0.0 );')}\n${MIRRORED_GLSL}`);
    expect(wall.customProgramCacheKey()).toContain(BAKED_PATCH);
    expect(glow.customProgramCacheKey()).toBe(before);
    expect([ready.has(wall), ready.has(glow)]).toEqual([true, false]);

    // The piece's own face, kept before its normal map is read
    expect(compiled(wall, `void main() {}\n${FACE_AT}\n#include <${VOLUME_CHUNK}>`).fragmentShader).toContain(FACE_GLSL);

    // Once
    const patched = wall.onBeforeCompile;
    withGameBakedMirrors(THREE, root, uniforms, ready);
    expect(wall.onBeforeCompile).toBe(patched);
  });

  it('fades the volume out at its box\'s faces, and takes the map\'s cubemap by the sky\'s visibility for the rest', () => {
    expect(BAKED_GLSL).toContain('vec3 gameInside = clamp( min( gameWorld - gameVolumeMin, gameVolumeMax - gameWorld ) / 1.524, 0.0, 1.0 );');
    expect(BAKED_GLSL).toContain('float gameShare = gameVolumeOn * smoothstep( 0.0, 1.0, gameInside.x * gameInside.y * gameInside.z );');
    // The probes' visibility as the ambient light has it, the level's scalar by distance in it, and no strength beside it
    expect(BAKED_GLSL).toContain('gameSeen = gameProbeLight.a >= 0.0 ? gameProbeLight.a : gameSeen * gameSeen;');
    expect(BAKED_GLSL).toContain('normalize( gameLeaves - gameVolumeAt ), gameLevel ).rgb, gameShare );\n\t\t\t\t}\n\t\t\t\t#ifdef GAME_AO');
    expect(BAKED_GLSL).toContain('envMapColor.rgb = gameSeen * textureLod( gameMapMap, gameRay, gameLevel ).rgb;');
  });

  it('joins nothing when three.js no longer has the lines it replaces', () => {
    const other = { ...THREE, ShaderChunk: { ...THREE.ShaderChunk, [VOLUME_CHUNK]: 'a newer version' } } as typeof THREE;
    const wall = new THREE.MeshStandardMaterial(), own = wall.onBeforeCompile, ready = new WeakSet<THREE.Material>();

    withGameBakedMirrors(other, new THREE.Mesh(undefined, wall), gameBakedUniforms(gameVolumeUniforms(THREE)), ready);

    expect(wall.onBeforeCompile).toBe(own);
    expect(ready.has(wall)).toBeFalse();
  });

  it('leaves a shader without three.js\'s reflections as it is', () => {
    const wall = new THREE.MeshStandardMaterial();
    joined(wall);
    expect(compiled(wall, 'void main() {}')).toEqual({ uniforms: {}, fragmentShader: 'void main() {}', vertexShader: '' });
  });
});

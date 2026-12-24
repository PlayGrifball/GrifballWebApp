import * as THREE from 'three';
import {
  GAME_VOLUME_REACH, VOLUME_REACH_WITHOUT_PROBES, gameVolumeUniforms, readGameReflectionVolumes, showVolume, VOLUME_CHUNK, VOLUME_GLSL, VOLUME_LINE, VOLUME_PATCH, VOLUME_UNIFORMS, volumeInScene,
  withGameReflectionVolume, withTheCourtAlone,
} from './gameReflectionVolume';

describe('gameReflectionVolume', () => {
  /** A material's fragment shader as three.js would compile it from `source`, after the material's own patches. */
  const compiled = (material: THREE.Material, source: string) => {
    const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: source, vertexShader: '' };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };
  const slab = { position: [0, 154.686, 0], min: [-190.5, 151.638, -190.5], max: [190.5, 157.734, 190.5] };

  it('reads the volumes a court\'s file carries: each one\'s place and the box that holds it', () => {
    expect(readGameReflectionVolumes({ reflectionVolumes: [slab] })).toEqual([slab as never]);
    // Its own copy of the numbers
    const read = readGameReflectionVolumes({ reflectionVolumes: [slab] })[0];
    expect(read.position).not.toBe(slab.position as never);
    // None, or none that can be read: a place outside its box, a side that is no three numbers
    expect(readGameReflectionVolumes(null)).toEqual([]);
    expect(readGameReflectionVolumes({})).toEqual([]);
    expect(readGameReflectionVolumes({ reflectionVolumes: 'one' })).toEqual([]);
    expect(readGameReflectionVolumes({ reflectionVolumes: [null, { position: [0, 0, 0] }, { ...slab, min: [0, 0] }, { ...slab, max: [1, 2, Number.NaN] }] })).toEqual([]);
    expect(readGameReflectionVolumes({ reflectionVolumes: [{ ...slab, position: [0, 160, 0] }, slab] })).toEqual([slab as never]);
  });

  it('puts a volume in the scene\'s axes: its place and the box round its corners, as the court\'s model is turned and moved', () => {
    const court = new THREE.Group();
    court.position.set(0, -152.4, 0);
    const moved = volumeInScene(THREE, court, { position: [1, 154, 2], min: [-10, 151, -20], max: [10, 157, 20] });
    expect(moved.position.map(v => +v.toFixed(4))).toEqual([1, 1.6, 2]);
    expect(moved.min.map(v => +v.toFixed(4))).toEqual([-10, -1.4, -20]);
    expect(moved.max.map(v => +v.toFixed(4))).toEqual([10, 4.6, 20]);

    // A quarter turn about the vertical: the box's sides change places
    court.rotation.y = Math.PI / 2;
    const turned = volumeInScene(THREE, court, { position: [1, 154, 2], min: [-10, 151, -20], max: [10, 157, 20] });
    expect(turned.position.map(v => +v.toFixed(4))).toEqual([2, 1.6, -1]);
    expect(turned.min.map(v => +v.toFixed(4))).toEqual([-20, -1.4, -10]);
    expect(turned.max.map(v => +v.toFixed(4))).toEqual([20, 4.6, 10]);
  });

  it('has every lit standard material mirror the volume\'s cubemap, fitted to its box, where it lies in the box', () => {
    const root = new THREE.Group();
    const floor = new THREE.MeshStandardMaterial(), glow = new THREE.MeshBasicMaterial(), drawn = new THREE.ShaderMaterial();
    root.add(new THREE.Mesh(undefined, floor), new THREE.Mesh(undefined, [glow, drawn]), new THREE.Group());
    const uniforms = gameVolumeUniforms(THREE), ready = new WeakSet<THREE.Material>();
    const before = [glow.customProgramCacheKey(), drawn.customProgramCacheKey()];

    withGameReflectionVolume(THREE, root, uniforms, ready);

    const shader = compiled(floor, `void main() {}\n#include <${VOLUME_CHUNK}>`);
    for (const name of ['gameVolumeMap', 'gameVolumeMin', 'gameVolumeMax', 'gameVolumeAt', 'gameVolumeOn', 'gameVolumeReach'] as const) expect(shader.uniforms[name]).toBe(uniforms[name]);
    // three.js's chunk in the include's place, its one line that reads the surroundings for a reflection replaced
    expect(THREE.ShaderChunk[VOLUME_CHUNK].split(VOLUME_LINE)).toHaveSize(2);
    expect(shader.fragmentShader).toBe(`${VOLUME_UNIFORMS}void main() {}\n${THREE.ShaderChunk[VOLUME_CHUNK].replace(VOLUME_LINE, VOLUME_GLSL)}`);
    expect(shader.fragmentShader).not.toContain(`#include <${VOLUME_CHUNK}>`);
    // In the box: toward where the reflected ray leaves the box, from where the cubemap was drawn; out of it, three.js's own line
    expect(VOLUME_GLSL).toContain('all( greaterThan( gameWorld, gameVolumeMin ) ) && all( lessThan( gameWorld, gameVolumeMax ) )');
    expect(VOLUME_GLSL).toContain('vec3 gameReach = ( mix( gameVolumeMin, gameVolumeMax, step( 0.0, reflectVec ) ) - gameWorld ) / gameAway;');
    expect(VOLUME_GLSL).toContain('envMapColor = textureLod( gameVolumeMap, normalize( gameLeaves - gameVolumeAt ), max( 10.0 * min( roughness, 0.99 ), 0.05 ) );');
    expect(VOLUME_GLSL).toContain(`envMapColor = ${VOLUME_LINE.replace('vec4 envMapColor = ', '')}`);
    // With light probes the same whichever way a surface faces: the sky's visibility dims the level's global cubemap alone.
    // Without them the look the rest of its light was fitted to: the reach, and less for a facing that is not up
    expect(VOLUME_GLSL).toContain('envMapColor.rgb = mix( gameProbeLight.a * textureLod( envMap, envMapRotation * reflectVec, roughnessToMip( roughness ) ).rgb, gameVolumeReach * envMapColor.rgb, gameShare );');
    expect(VOLUME_GLSL).toContain('envMapColor.rgb *= gameVolumeReachUnlit * ( 0.6 + 0.4 * transformDirectionByInverseViewMatrix( normal, viewMatrix ).y );');
    // Less of it within half a game unit of the box's faces, by a smoothstep
    expect(VOLUME_GLSL).toContain('min( gameWorld - gameVolumeMin, gameVolumeMax - gameWorld ) / 1.524, 0.0, 1.0 )');
    expect(VOLUME_GLSL).toContain('float gameShare = smoothstep( 0.0, 1.0, gameInside.x * gameInside.y * gameInside.z );');
    expect(uniforms.gameVolumeReachUnlit.value).toBe(VOLUME_REACH_WITHOUT_PROBES);
    expect(VOLUME_REACH_WITHOUT_PROBES).toBeCloseTo(0.215, 9);
    expect(uniforms.gameVolumeReach.value).toBe(GAME_VOLUME_REACH);
    expect(GAME_VOLUME_REACH).toBe(0.5);
    expect(floor.customProgramCacheKey()).toContain(VOLUME_PATCH);
    // What is not a standard material is left as it was
    expect([glow.customProgramCacheKey(), drawn.customProgramCacheKey()]).toEqual(before);
    expect([ready.has(floor), ready.has(glow), ready.has(drawn)]).toEqual([true, false, false]);
  });

  it('joins a material once, and leaves a shader without three.js\'s reflections as it is', () => {
    const root = new THREE.Group();
    const floor = new THREE.MeshStandardMaterial();
    root.add(new THREE.Mesh(undefined, floor));
    const uniforms = gameVolumeUniforms(THREE), ready = new WeakSet<THREE.Material>();
    withGameReflectionVolume(THREE, root, uniforms, ready);
    const key = floor.customProgramCacheKey();

    withGameReflectionVolume(THREE, root, uniforms, ready);

    expect(floor.customProgramCacheKey()).toBe(key);
    const shader = compiled(floor, 'void main() {}');
    expect(shader.fragmentShader).toBe('void main() {}');
    expect(shader.uniforms['gameVolumeOn']).toBeUndefined();
  });

  it('joins nothing when three.js\'s chunk is not the one this knows', () => {
    const chunk = THREE.ShaderChunk[VOLUME_CHUNK];
    const root = new THREE.Group();
    const floor = new THREE.MeshStandardMaterial();
    root.add(new THREE.Mesh(undefined, floor));
    const key = floor.customProgramCacheKey(), ready = new WeakSet<THREE.Material>();
    try {
      THREE.ShaderChunk[VOLUME_CHUNK] = chunk.split(VOLUME_LINE).join('');
      withGameReflectionVolume(THREE, root, gameVolumeUniforms(THREE), ready);
    } finally {
      THREE.ShaderChunk[VOLUME_CHUNK] = chunk;
    }
    expect(floor.customProgramCacheKey()).toBe(key);
    expect(ready.has(floor)).toBeFalse();
  });

  it('is off until a cubemap is shown with its box, and off again without one', () => {
    const uniforms = gameVolumeUniforms(THREE);
    expect([uniforms.gameVolumeOn.value, uniforms.gameVolumeMap.value]).toEqual([0, null]);
    const cubemap = new THREE.Texture();

    showVolume(uniforms, cubemap, { position: [1, 2, 3], min: [-4, -5, -6], max: [7, 8, 9] });

    expect(uniforms.gameVolumeMap.value).toBe(cubemap);
    expect(uniforms.gameVolumeOn.value).toBe(1);
    expect(uniforms.gameVolumeAt.value.toArray()).toEqual([1, 2, 3]);
    expect(uniforms.gameVolumeMin.value.toArray()).toEqual([-4, -5, -6]);
    expect(uniforms.gameVolumeMax.value.toArray()).toEqual([7, 8, 9]);

    showVolume(uniforms, null, null);
    expect([uniforms.gameVolumeOn.value, uniforms.gameVolumeMap.value]).toEqual([0, null]);
    // A cubemap without its box is not read either
    showVolume(uniforms, cubemap, null);
    expect(uniforms.gameVolumeOn.value).toBe(0);
  });

  it('draws with the court and its sky alone among what stands in the scene, and shows the rest again whatever the drawing does', () => {
    const scene = new THREE.Scene();
    const court = new THREE.Group(), sky = new THREE.Mesh(), player = new THREE.Group(), ball = new THREE.Mesh(), gone = new THREE.Group(), sun = new THREE.DirectionalLight();
    gone.visible = false;
    scene.add(court, sky, player, ball, gone, sun);
    const shown = () => scene.children.map(child => child.visible);

    const seen = withTheCourtAlone(scene, new Set([court, sky]), shown);

    expect(seen).toEqual([true, true, false, false, false, true]);
    expect(shown()).toEqual([true, true, true, true, false, true]);
    expect(() => withTheCourtAlone(scene, new Set([court]), () => { throw new Error('no cube targets'); })).toThrowError('no cube targets');
    expect(shown()).toEqual([true, true, true, true, false, true]);
  });
});

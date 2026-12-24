import * as THREE from 'three';
import { GAME_SKY_REACH } from './gameAmbient';
import {
  CUBEMAP_CHUNK, CUBEMAP_ENCODING, CUBEMAP_FACES, CUBEMAP_FRAGMENT, CUBEMAP_GLSL, CUBEMAP_LINE, CUBEMAP_PATCH, CUBEMAP_TAKEN, cubemapColor, cubemapFace,
  gameCubemapMesh, gameCubemapUniforms, globalSurroundings, readGameCubemap, showCubemap, withGameCubemap,
} from './gameCubemap';

describe('gameCubemap', () => {
  /** The entry as the render service writes it for the Forge canvas (its picture left out). */
  const entry = {
    size: 128, levels: 8, faces: ['+x', '-x', '+y', '-y', '+z', '-z'], axes: 'engine: x forward, y left, z up; Direct3D face orientation',
    encoding: 'rgb / 255 * 2^(exponent - 128): faces side by side on top',
    picture: 'data:image/png;base64,AAAA', tint: [1, 0.5, 0.25], skyVisibilityFactor: 1,
  };

  it('reads the cubemap a court\'s file carries, and none from a file without it or with one stored another way', () => {
    expect(readGameCubemap({ globalCubemap: entry })).toEqual({ size: 128, picture: entry.picture, tint: [1, 0.5, 0.25], skyVisibilityFactor: 1 });
    // Without a tint or a factor: the game's own 1
    expect(readGameCubemap({ globalCubemap: { ...entry, tint: undefined, skyVisibilityFactor: undefined } })).toEqual(jasmine.objectContaining({ tint: [1, 1, 1], skyVisibilityFactor: 1 }));
    expect(readGameCubemap({ globalCubemap: { ...entry, skyVisibilityFactor: -2 } })?.skyVisibilityFactor).toBe(0);
    for (const environment of [null, {}, { globalCubemap: 7 }, { globalCubemap: { ...entry, encoding: 'rgbm' } }, { globalCubemap: { ...entry, size: 0 } },
      { globalCubemap: { ...entry, picture: 3 } }, { globalCubemap: { ...entry, faces: ['+x', '-x', '+z', '-z', '+y', '-y'] } }]) {
      expect(readGameCubemap(environment)).toBeNull();
    }
    expect(entry.encoding.startsWith(CUBEMAP_ENCODING)).toBeTrue();
    expect([...CUBEMAP_FACES] as string[]).toEqual(entry.faces);
  });

  it('finds the face a direction looks at as Direct3D lays a cube out, in the game\'s axes', () => {
    // The six axes: the middle of each face, in the picture's order
    const axes = [[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]];
    expect(axes.map(axis => cubemapFace(axis))).toEqual(axes.map((_, face) => ({ face, u: 0.5, v: 0.5 })));
    // On the +x face u runs against z and v against y (v down the face)
    expect(cubemapFace([1, 0, 0.5])).toEqual({ face: 0, u: 0.25, v: 0.5 });
    expect(cubemapFace([2, 1, 0])).toEqual({ face: 0, u: 0.5, v: 0.25 });
    // Up and a little forward: the zenith's face, toward its +u side
    expect(cubemapFace([0.5, 0, 1])).toEqual({ face: 4, u: 0.75, v: 0.5 });
    expect(cubemapFace([0, 1, 0.5])).toEqual({ face: 2, u: 0.5, v: 0.75 });
  });

  it('turns a pixel\'s bytes and its power of two into its color', () => {
    // The dusk sun: 2^7 holds 80.56; a pixel with no power is black
    expect(cubemapColor([255, 94, 9], 135)[0]).toBeCloseTo(128, 6);
    cubemapColor([255, 128, 64], 128).forEach((c, i) => expect(c).toBeCloseTo([1, 128 / 255, 64 / 255][i], 9));
    expect(cubemapColor([255, 255, 255], 0)).toEqual([0, 0, 0]);
    expect(CUBEMAP_FRAGMENT).toContain('texture2D(picture, at).rgb * exp2(power - 128.0)');
    expect(CUBEMAP_FRAGMENT).toContain('vec3 d = vec3(-g.z, -g.x, g.y)');
  });

  it('makes the cubemap a box seen from inside, its picture read pixel by pixel', () => {
    const picture = new THREE.Texture();
    const cubemap = readGameCubemap({ globalCubemap: entry })!;

    const cube = gameCubemapMesh(THREE, cubemap, picture);

    const material = cube.mesh.material;
    expect(cube.mesh.name).toBe('game-global-cubemap');
    expect(material.side).toBe(THREE.BackSide);
    expect(material.uniforms['picture'].value).toBe(picture);
    expect(material.uniforms['size'].value).toBe(128);
    expect((material.uniforms['tint'].value as THREE.Vector3).toArray()).toEqual([1, 0.5, 0.25]);
    expect([picture.flipY, picture.generateMipmaps, picture.minFilter, picture.magFilter, picture.colorSpace]).toEqual([false, false, THREE.NearestFilter, THREE.NearestFilter, THREE.NoColorSpace]);
    const freed = spyOn(picture, 'dispose');
    cube.dispose();
    expect(freed).toHaveBeenCalled();
  });

  it('draws the surroundings picture from the cubemap alone once its picture has loaded, and frees the cubemap', async () => {
    const cubemap = readGameCubemap({ globalCubemap: entry })!;
    const picture = new THREE.Texture(), freed = spyOn(picture, 'dispose');
    const made = { texture: new THREE.Texture(), dispose: () => undefined };
    const drawn: string[][] = [];

    const surroundings = await globalSurroundings(THREE, cubemap, async url => { expect(url).toBe(entry.picture); return picture; }, holder => {
      drawn.push(holder.children.map(child => child.name));
      expect(freed).not.toHaveBeenCalled();
      return made;
    });

    expect(surroundings).toBe(made);
    expect(drawn).toEqual([['game-global-cubemap']]);
    expect(freed).toHaveBeenCalled();
    // Graphics that make none: none, the cubemap freed all the same
    expect(await globalSurroundings(THREE, cubemap, async () => new THREE.Texture(), () => null)).toBeNull();
  });

  it('dims what a lit standard material mirrors by the sky visibility squared, outside the map\'s reflection volume', () => {
    const root = new THREE.Group();
    const tower = new THREE.MeshStandardMaterial(), glow = new THREE.MeshBasicMaterial();
    const rock = new THREE.MeshStandardMaterial();
    root.add(new THREE.Mesh(undefined, tower), new THREE.Mesh(undefined, [glow, rock]), new THREE.Group());
    const uniforms = gameCubemapUniforms(THREE), ready = new WeakSet<THREE.Material>();

    withGameCubemap(THREE, root, uniforms, ready);

    // three.js's chunk still to be included, and the same line as another join left it in the shader
    for (const source of [`void main() {\n#include <${CUBEMAP_CHUNK}>\n}`, `void main() {\n\t${CUBEMAP_LINE}\n}`]) {
      const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: source, vertexShader: '' };
      tower.onBeforeCompile(shader as never, null as never);
      expect(shader.uniforms['gameCubeReach']).toBe(uniforms.gameCubeReach);
      expect(shader.fragmentShader).toContain(CUBEMAP_TAKEN);
      expect(shader.fragmentShader).not.toContain(CUBEMAP_LINE);
      expect(shader.fragmentShader.indexOf(CUBEMAP_GLSL)).toBeLessThan(shader.fragmentShader.indexOf('void main() {'));
    }
    expect(THREE.ShaderChunk[CUBEMAP_CHUNK]).toContain(CUBEMAP_LINE);
    expect(CUBEMAP_TAKEN).toBe('vec3 iblRadiance = getIBLRadiance( geometryViewDir, geometryNormal, material.roughness ) * gameCubeVisibility( geometryNormal, vViewPosition );');
    expect(CUBEMAP_GLSL).toContain('float gameCubeSeen = gameCubeReach * ( 0.6 + 0.4 * ( vec4( viewNormal, 0.0 ) * viewMatrix ).y );');
    expect(CUBEMAP_GLSL).toContain('return gameCubeSeen * gameCubeSeen * gameCubeFactor;');
    // The light probes' own visibility in a court that has them, as the sky's light takes it
    expect(CUBEMAP_GLSL).toContain('if ( gameProbeLight.a >= 0.0 ) return gameProbeLight.a * gameCubeFactor;');
    expect(CUBEMAP_GLSL).toContain('if ( all( greaterThan( gameCubeWorld, gameCubeBoxMin ) ) && all( lessThan( gameCubeWorld, gameCubeBoxMax ) ) ) return 1.0;');
    // A shader without the line is left as it is
    const other = { uniforms: {}, fragmentShader: 'void main() {}', vertexShader: '' };
    tower.onBeforeCompile(other as never, null as never);
    expect(other.fragmentShader).toBe('void main() {}');
    expect(tower.customProgramCacheKey()).toContain(CUBEMAP_PATCH);
    expect([ready.has(tower), ready.has(glow), ready.has(rock)]).toEqual([true, false, true]);
    expect(rock.customProgramCacheKey()).toContain(CUBEMAP_PATCH);
  });

  it('is off until the cubemap is shown, then on with the level\'s factor and the volume\'s box, and off again', () => {
    const uniforms = gameCubemapUniforms(THREE);
    expect([uniforms.gameCubeReach.value, uniforms.gameCubeFactor.value]).toEqual([0, 1]);
    // No box: one that holds nothing
    expect(uniforms.gameCubeBoxMin.value.x).toBeGreaterThan(uniforms.gameCubeBoxMax.value.x);

    showCubemap(uniforms, { size: 128, picture: '', tint: [1, 1, 1], skyVisibilityFactor: 0.5 }, { min: [-1, -2, -3], max: [1, 2, 3] });
    expect([uniforms.gameCubeReach.value, uniforms.gameCubeFactor.value]).toEqual([GAME_SKY_REACH, 0.5]);
    expect([uniforms.gameCubeBoxMin.value.toArray(), uniforms.gameCubeBoxMax.value.toArray()]).toEqual([[-1, -2, -3], [1, 2, 3]]);

    showCubemap(uniforms, null);
    expect([uniforms.gameCubeReach.value, uniforms.gameCubeFactor.value]).toEqual([0, 1]);
    expect(uniforms.gameCubeBoxMin.value.x).toBeGreaterThan(uniforms.gameCubeBoxMax.value.x);
  });

  // Draws with WebGL: the patched standard shader and the cubemap's own are compiled, and the context is given back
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
    withGameCubemap(THREE, scene, gameCubemapUniforms(THREE), new WeakSet<THREE.Material>());
    const cube = gameCubemapMesh(THREE, readGameCubemap({ globalCubemap: entry })!, new THREE.DataTexture(new Uint8Array(4 * 12), 6, 2));
    scene.add(cube.mesh);

    renderer.compile(scene, new THREE.PerspectiveCamera());
    cube.dispose();
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
  });
});

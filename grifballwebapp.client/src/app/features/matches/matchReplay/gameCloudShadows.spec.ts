import * as THREE from 'three';
import {
  cloudBasis, cloudFactor, CLOUDS_CHUNK, CLOUDS_LINE, CLOUDS_PATCH, CLOUDS_TAKEN, cloudsGlsl, gameCloudUniforms, readGameCloudShadows, withGameCloudShadows,
} from './gameCloudShadows';

describe('gameCloudShadows', () => {
  /** The entry as the render service writes it for the Forge canvas (its picture left out). */
  const entry = {
    minimumStrength: 0, gradient: 0, maximumStrength: 1, contrastFactor: 1, contrastThreshold: 0.5, opacity: 1, scalar: 1, tilt: 0, wind: [0, 0, 0],
    cascades: [
      { scale: 1200, rangeStart: 0, rangeEnd: 3750, windInfluence: 1, offsetX: 500, offsetY: 50, picture: '-1543280230' },
      { scale: 3500, rangeStart: 2812.5, rangeEnd: 4000, windInfluence: 2, offsetX: 500, offsetY: 50, picture: '-1543280230' },
      { scale: 5000, rangeStart: 3000, rangeEnd: 12000, windInfluence: 2, offsetX: 500, offsetY: 50, picture: '-1543280230' },
    ],
    pictures: { '-1543280230': 'data:image/png;base64,AAAA' }, curve: 'srgb',
  };
  /** The way to Sigma Stadium's sun, 55 degrees up (the game's axes). */
  const sun = [0.287, -0.497, 0.819];

  it('reads the cloud shadows a court\'s file carries: the cascades of the one picture, nearest first', () => {
    const clouds = readGameCloudShadows({ cloudShadows: entry })!;
    expect(clouds.cascades).toEqual([
      { rangeStart: 0, rangeEnd: 3750, scale: 1200, offsetX: 500, offsetY: 50 }, { rangeStart: 2812.5, rangeEnd: 4000, scale: 3500, offsetX: 500, offsetY: 50 },
      { rangeStart: 3000, rangeEnd: 12000, scale: 5000, offsetX: 500, offsetY: 50 },
    ]);
    expect([clouds.picture, clouds.maximumStrength, clouds.contrastThreshold, clouds.tilt]).toEqual([entry.pictures['-1543280230'], 1, 0.5, 0]);
    // A cascade of another picture, or without a scale, is left out
    const mixed = { ...entry, cascades: [entry.cascades[0], { ...entry.cascades[1], picture: 'other' }, { ...entry.cascades[2], scale: 0 }] };
    expect(readGameCloudShadows({ cloudShadows: mixed })!.cascades).toHaveSize(1);
    for (const environment of [null, {}, { cloudShadows: 1 }, { cloudShadows: { ...entry, opacity: 'full' } }, { cloudShadows: { ...entry, pictures: {} } },
      { cloudShadows: { ...entry, cascades: [] } }]) {
      expect(readGameCloudShadows(environment)).toBeNull();
    }
    // Cascades that are no list, or none of which covers anything
    expect(readGameCloudShadows({ cloudShadows: { ...entry, cascades: 'none' } })).toBeNull();
    expect(readGameCloudShadows({ cloudShadows: { ...entry, cascades: [{ ...entry.cascades[0], scale: 0 }] } })).toBeNull();
  });

  it('lays the picture at right angles to the way to the sun, as the game\'s own code builds it', () => {
    const { right, up } = cloudBasis(sun)!;
    // The game's matrix for this sun, times the cascade's 1200 units
    [-0.9437, 0, 0.3307].forEach((c, i) => expect(right[i]).toBeCloseTo(c, 3));
    [0.1644, 0.8678, 0.4691].forEach((c, i) => expect(up[i]).toBeCloseTo(c, 3));
    // A tilt of 1 lays it flat on the ground; a sun along the game's y, or none, gives none
    const flat = cloudBasis(sun, 1)!;
    [-1, 0, 0].forEach((c, i) => expect(flat.right[i]).toBeCloseTo(c, 9));
    [0, 1, 0].forEach((c, i) => expect(flat.up[i]).toBeCloseTo(c, 9));
    expect(cloudBasis([0, 2, 0])).toBeNull();
    expect(cloudBasis([0, 0, 0])).toBeNull();
  });

  it('remaps the picture\'s value as the game\'s pass does: on the Forge canvas, the value itself', () => {
    for (const value of [0, 0.3, 0.86, 1]) expect(cloudFactor(entry, value)).toBeCloseTo(value, 9);
    // Under a minimum: along the gradient (nothing without one); over the maximum: the maximum
    expect(cloudFactor({ ...entry, minimumStrength: 0.4, gradient: 2 }, 0.2)).toBeCloseTo(0.3, 6);
    expect(cloudFactor({ ...entry, minimumStrength: 0.4 }, 0.2)).toBe(0);
    expect(cloudFactor({ ...entry, maximumStrength: 0.7 }, 0.9)).toBeCloseTo(0.7, 9);
    // The contrast about its threshold, then the scalar and the opacity
    expect(cloudFactor({ ...entry, contrastFactor: 2 }, 0.6)).toBeCloseTo(0.7, 6);
    expect(cloudFactor({ ...entry, scalar: 0.5 }, 0.6)).toBeCloseTo(0.8, 6);
    expect(cloudFactor({ ...entry, opacity: 0.5 }, 0.6)).toBeCloseTo(0.3, 6);
  });

  it('writes the level\'s cascades and remap into the shader: the first cascade that holds the distance, the next blended over their overlap', () => {
    const glsl = cloudsGlsl(readGameCloudShadows({ cloudShadows: entry })!);
    // Whole tiles of the offsets are left out: the picture wraps
    expect(glsl).toContain('if ( gameCloudFar >= 0.0 && gameCloudFar <= 3750.0 ) { gameCloud = texture2D( gameCloudMap, gameCloudAt / 1200.0 + vec2( 0.0, 0.0 ) ).r; gameCloudFound = 1; }');
    expect(glsl).toContain('float gameCloudShare = clamp( ( 3750.0 - gameCloudFar ) / 937.5, 0.0, 1.0 );');
    expect(glsl).toContain('float gameCloudShare = clamp( ( 4000.0 - gameCloudFar ) / 1000.0, 0.0, 1.0 );');
    expect(glsl).toContain('vec3 gameCloudPlace = vec3( - gameCloudWorld.z, - gameCloudWorld.x, gameCloudWorld.y + gameCloudFloor ) / 3.048;');
    expect(glsl).toContain('gameCloud = gameCloud < 0.0 ? 0.0 : min( gameCloud, 1.0 );');
    expect(glsl).toContain('if ( gameCloudOn < 0.5 ) return 1.0;');
    // Cascades that do not overlap: nothing to blend, the nearer one stands
    const apart = { ...readGameCloudShadows({ cloudShadows: entry })!, cascades: [{ rangeStart: 0, rangeEnd: 100, scale: 10, offsetX: 0.25, offsetY: 0 }, { rangeStart: 200, rangeEnd: 300, scale: 20, offsetX: 0, offsetY: 0 }] };
    expect(cloudsGlsl(apart)).toContain('if ( gameCloudFound == 0 ) { gameCloud = texture2D( gameCloudMap, gameCloudAt / 20.0 + vec2( 0.0, 0.0 ) ).r; gameCloudFound = 1; } else { gameCloudFound = 2; } }');
    expect(cloudsGlsl(apart)).toContain('gameCloudAt / 10.0 + vec2( 0.25, 0.0 )');
    // A gradient: the value under the minimum goes along it
    expect(cloudsGlsl({ ...readGameCloudShadows({ cloudShadows: entry })!, minimumStrength: 0.4, gradient: 2 })).toContain('gameCloud < 0.4 ? gameCloud / 2.0 + 0.2 : min( gameCloud, 1.0 )');
  });

  it('gives the shadows their picture and the directions it lies along, off for a sun that gives none', () => {
    const clouds = readGameCloudShadows({ cloudShadows: entry })!;
    const picture = new THREE.Texture();

    const uniforms = gameCloudUniforms(THREE, clouds, picture, sun, 152.4);

    expect(uniforms.gameCloudMap.value).toBe(picture);
    expect([uniforms.gameCloudOn.value, uniforms.gameCloudFloor.value]).toEqual([1, 152.4]);
    expect(uniforms.gameCloudRight.value.x).toBeCloseTo(-0.9437, 3);
    expect(uniforms.gameCloudUp.value.y).toBeCloseTo(0.8678, 3);
    expect([picture.wrapS, picture.wrapT, picture.flipY, picture.generateMipmaps, picture.colorSpace]).toEqual([THREE.RepeatWrapping, THREE.RepeatWrapping, false, false, THREE.SRGBColorSpace]);
    expect(gameCloudUniforms(THREE, clouds, new THREE.Texture(), [0, 1, 0], 0).gameCloudOn.value).toBe(0);
  });

  it('multiplies every lit material\'s directional lights by the shadows, whatever joined its shader before', () => {
    const clouds = readGameCloudShadows({ cloudShadows: entry })!;
    const root = new THREE.Group();
    const floor = new THREE.MeshStandardMaterial(), wall = new THREE.MeshLambertMaterial(), drawn = new THREE.ShaderMaterial();
    root.add(new THREE.Mesh(undefined, floor), new THREE.Mesh(undefined, [wall, drawn]));
    const uniforms = gameCloudUniforms(THREE, clouds, new THREE.Texture(), sun, 0), ready = new WeakSet<THREE.Material>();
    const before = drawn.customProgramCacheKey();

    withGameCloudShadows(THREE, root, clouds, uniforms, ready);

    const lights = `void getDirectionalLightInfo( in DirectionalLight directionalLight, out IncidentLight light ) {\n\t${CLOUDS_LINE}\n}`;
    for (const source of [`#include <${CLOUDS_CHUNK}>\nvoid main() {}`, `${lights}\nvoid main() {}`]) {
      const shader = { uniforms: {} as Record<string, { value: unknown }>, fragmentShader: source, vertexShader: '' };
      floor.onBeforeCompile(shader as never, null as never);
      expect(shader.uniforms['gameCloudMap']).toBe(uniforms.gameCloudMap);
      expect(shader.fragmentShader).toContain(CLOUDS_TAKEN);
      expect(shader.fragmentShader).not.toContain(CLOUDS_LINE);
      // The shadows' own part stands right before the light it changes
      expect(shader.fragmentShader.indexOf('float gameCloudShadow() {')).toBeLessThan(shader.fragmentShader.indexOf('void getDirectionalLightInfo'));
      expect(shader.fragmentShader.indexOf('float gameCloudShadow() {')).toBeGreaterThan(-1);
    }
    expect(THREE.ShaderChunk[CLOUDS_CHUNK]).toContain(CLOUDS_LINE);
    // A shader with no directional lights is left as it is
    const other = { uniforms: {}, fragmentShader: 'void main() {}', vertexShader: '' };
    wall.onBeforeCompile(other as never, null as never);
    expect(other.fragmentShader).toBe('void main() {}');
    expect([floor.customProgramCacheKey(), wall.customProgramCacheKey()].every(key => key.includes(CLOUDS_PATCH))).toBeTrue();
    expect(drawn.customProgramCacheKey()).toBe(before);
    expect([ready.has(floor), ready.has(wall), ready.has(drawn)]).toEqual([true, true, false]);
  });

  // Draws with WebGL: the patched lit shaders are compiled, and the context is given back
  it('compiles, where the browser can draw WebGL', () => {
    const canvas = document.createElement('canvas');
    if (!canvas.getContext('webgl2')) { pending('This browser has no WebGL.'); return; }
    const renderer = new THREE.WebGLRenderer({ canvas });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const scene = new THREE.Scene();
    const geometry = new THREE.BufferGeometry();
    for (const [name, size] of [['position', 3], ['normal', 3]] as const) geometry.setAttribute(name, new THREE.BufferAttribute(new Float32Array(size * 3), size));
    scene.add(new THREE.Mesh(geometry, new THREE.MeshStandardMaterial()), new THREE.Mesh(geometry, new THREE.MeshLambertMaterial()), new THREE.DirectionalLight());
    const clouds = readGameCloudShadows({ cloudShadows: entry })!;
    withGameCloudShadows(THREE, scene, clouds, gameCloudUniforms(THREE, clouds, new THREE.Texture(), sun, 152.4), new WeakSet<THREE.Material>());

    renderer.compile(scene, new THREE.PerspectiveCamera());
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
  });
});

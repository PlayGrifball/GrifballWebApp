import { BEHIND } from './gameDepth';
import * as THREE from 'three';
import { gameNebulaMesh, NEBULA_STEPS, nebulaFragment, nebulaStrength, nebulaUv, readGameNebula } from './gameNebula';
import { starsThroughFog } from './gameStars';

describe('gameNebula', () => {
  /** The entry as the render service writes it for the Forge canvas (its picture left out). */
  const entry = {
    tint: [1, 1, 1], colorIntensity: 1, emissiveColor: [0, 0, 0], emissiveIntensity: 1, skyColorPosZ: [1, 1, 1], skyIntensity: 1,
    primarySunColor: [1, 1, 1], staticTint: [1, 1, 1], staticTintIntensity: 0, nebulaIntensity: 1, blend: 'add source times source alpha',
    band: {
      center: [-0.019512, -0.027102, 0.049435], axis: [0.252001, -0.232726, 0.939326], zero: [-0.678454, -0.734643, 0], side: [0.690069, -0.63729, -0.343024],
      uOffset: 0.5753,
      rings: [[-16.565, 1.048288], [-10.6395, 1.019197], [-2.9518, 0.997799], [4.2048, 0.989714], [10.0623, 0.986463], [15.8177, 0.984374], [21.4244, 0.982847],
        [27.0169, 0.982494], [32.7333, 0.985033], [38.5487, 0.991472], [44.3937, 1.003845], [50.1592, 1.023847], [55.7163, 1.052604]],
    },
    curve: 'srgb', picture: 'data:image/png;base64,AAAA',
  };
  const toward = (azimuth: number, elevation: number) => {
    const a = azimuth * Math.PI / 180, e = elevation * Math.PI / 180;
    return [Math.cos(e) * Math.cos(a), Math.cos(e) * Math.sin(a), Math.sin(e)];
  };

  it('reads the nebula a court\'s file carries, and none from a file without it or with a part missing', () => {
    const nebula = readGameNebula({ nebula: entry })!;
    expect(nebula.band.rings).toHaveSize(13);
    expect([nebula.colorIntensity, nebula.nebulaIntensity, nebula.picture]).toEqual([1, 1, entry.picture]);
    for (const environment of [null, {}, { nebula: 3 }, { nebula: { ...entry, picture: undefined } }, { nebula: { ...entry, tint: [1, 1] } },
      { nebula: { ...entry, band: { ...entry.band, rings: [[0, 1]] } } }, { nebula: { ...entry, band: { ...entry.band, axis: null } } }]) {
      expect(readGameNebula(environment)).toBeNull();
    }
    // Every number of the material and of the band's place is needed
    for (const name of ['colorIntensity', 'emissiveIntensity', 'skyIntensity', 'staticTintIntensity', 'nebulaIntensity']) {
      expect(readGameNebula({ nebula: { ...entry, [name]: 'one' } })).toBeNull();
    }
    expect(readGameNebula({ nebula: { ...entry, band: { ...entry.band, uOffset: null } } })).toBeNull();
    expect(readGameNebula({ nebula: { ...entry, band: undefined } })).toBeNull();
  });

  it('puts a direction where the dome\'s mesh does (measured on it, a ray from the level\'s origin)', () => {
    const band = readGameNebula({ nebula: entry })!.band;
    for (const [direction, uv] of [[toward(-90, 10), [0.686595, 0.507413]], [toward(180, 40), [0.41832, 0.485451]], [toward(120, 50), [0.283114, 0.39769]]]) {
      const [u, v] = nebulaUv(band, direction)!;
      expect(u).toBeCloseTo(uv[0], 3);
      expect(v).toBeCloseTo(uv[1], 3);
    }
    // Any length of the direction; the band reaches neither the zenith nor far under the horizon
    expect(nebulaUv(band, toward(-90, 10).map(c => 3 * c))![0]).toBeCloseTo(0.686595, 3);
    expect(nebulaUv(band, [0, 0, 1])).toBeNull();
    expect(nebulaUv(band, [0, 0, -1])).toBeNull();
    // Toward the side its axis leans to it still shows under the horizon
    expect(nebulaUv(band, toward(-43, -5))).not.toBeNull();
  });

  it('multiplies the picture by the stars\' light with its own constants, the emissive share and the alpha by the nebula intensity', () => {
    const nebula = readGameNebula({ nebula: entry })!;
    // No view: light = the material's own sky color (1), so 1 x base + (0 + base) x 1 x 1
    expect(nebulaStrength(nebula)).toEqual([2, 2, 2]);
    // The game's view: (1 + sky tint) + sun intensity, plus the emissive share
    expect(nebulaStrength(nebula, { skyTint: [84, 84, 84], sunIntensity: [5, 5, 5] })).toEqual([91, 91, 91]);
    // Half the nebula intensity: half the emissive share, and half of it all as the alpha
    expect(nebulaStrength({ ...nebula, nebulaIntensity: 0.5 })).toEqual([0.75, 0.75, 0.75]);
  });

  it('writes the band\'s rings into its shader and finds the ray\'s meeting with the band in the same steps', () => {
    const fragment = nebulaFragment(readGameNebula({ nebula: entry })!.band);
    expect(fragment).toContain('const vec3 CENTER = vec3(-0.019512, -0.027102, 0.049435), AXIS = vec3(0.252001, -0.232726, 0.939326)');
    expect(fragment).toContain(`for (int i = 0; i < ${NEBULA_STEPS}; i++) {`);
    expect(fragment).toContain('if (latitude > -16.565) {');
    expect(fragment).toContain('1.0 - ring(latitude).x / 12.0');
    expect(fragment).toContain('float inside = step(-16.565, latitude) * step(latitude, 55.7163);');
    // What the fog's join for the stars looks for
    expect(fragment).toContain('void main() {');
    expect(fragment).toContain('gl_FragColor = vec4(rgb, 1.0);');
  });

  it('is a mesh added over the sky and the stars, behind the court, that the game\'s fog covers as it covers the stars', () => {
    const picture = new THREE.Texture();
    const nebula = gameNebulaMesh(THREE, readGameNebula({ nebula: entry })!, url => { expect(url).toBe(entry.picture); return picture; }, 0.5, { skyTint: [84, 84, 84], sunIntensity: [5, 5, 5] });

    const material = nebula.mesh.material;
    expect(nebula.mesh.name).toBe('game-nebula');
    expect(nebula.mesh.renderOrder).toBe(BEHIND.band);
    expect([material.blending, material.blendSrc, material.blendDst, material.depthTest, material.transparent]).toEqual([THREE.CustomBlending, THREE.OneFactor, THREE.OneFactor, true, false]);
    expect((material.uniforms['strength'].value as THREE.Vector3).toArray()).toEqual([91, 91, 91]);
    expect(material.uniforms['exposure'].value).toBe(0.5);
    expect([picture.wrapS, picture.wrapT, picture.flipY, picture.generateMipmaps, picture.colorSpace]).toEqual([THREE.RepeatWrapping, THREE.ClampToEdgeWrapping, false, false, THREE.SRGBColorSpace]);
    // The camera's matrices are taken as it is drawn
    const camera = new THREE.PerspectiveCamera(60, 2, 1, 100);
    camera.position.set(1, 2, 3);
    camera.updateMatrixWorld();
    nebula.mesh.onBeforeRender(null as never, null as never, camera, null as never, null as never, null as never);
    expect((material.uniforms['cameraWorld'].value as THREE.Matrix4).equals(camera.matrixWorld)).toBeTrue();
    expect((material.uniforms['inverseProjection'].value as THREE.Matrix4).equals(camera.projectionMatrixInverse)).toBeTrue();
    expect(starsThroughFog(material, { gameFogB: { value: 1 } })).toBeTrue();
    expect(material.fragmentShader).toContain('gl_FragColor = vec4(rgb * starsThrough, 1.0);');
    const freed = spyOn(picture, 'dispose');
    nebula.dispose();
    expect(freed).toHaveBeenCalled();
    // With no view given: the view's exposure of 1 and the material's own light
    const plain = gameNebulaMesh(THREE, readGameNebula({ nebula: entry })!, () => new THREE.Texture());
    expect([plain.uniforms['exposure'].value, (plain.uniforms['strength'].value as THREE.Vector3).toArray()]).toEqual([1, [2, 2, 2]]);
    plain.dispose();
  });

  it('drifts by the clock, within one turn of its picture', () => {
    let seconds = 250;
    const built = gameNebulaMesh(THREE, readGameNebula({ nebula: entry })!, () => new THREE.Texture(), 1, undefined, () => seconds);
    const draw = () => (built.mesh.onBeforeRender as unknown as (renderer: unknown, scene: unknown, camera: unknown) => void)(null, null, new THREE.PerspectiveCamera());

    draw();
    expect(built.uniforms['slide'].value).toBeCloseTo(-0.025, 9);
    seconds = 12000;
    draw();
    expect(built.uniforms['slide'].value).toBeCloseTo(-0.2, 9);
    expect(built.mesh.material.fragmentShader).toContain('/ 6.283185307179586 + slide, ');
    built.dispose();
  });

  // Draws with WebGL: the band's shader is compiled, and the context is given back
  it('compiles, where the browser can draw WebGL', () => {
    const canvas = document.createElement('canvas');
    if (!canvas.getContext('webgl2')) { pending('This browser has no WebGL.'); return; }
    const renderer = new THREE.WebGLRenderer({ canvas });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const scene = new THREE.Scene();
    const nebula = gameNebulaMesh(THREE, readGameNebula({ nebula: entry })!, () => new THREE.Texture());
    scene.add(nebula.mesh);

    renderer.compile(scene, new THREE.PerspectiveCamera());
    nebula.dispose();
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
  });
});

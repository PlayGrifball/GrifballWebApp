import { BEHIND } from './gameDepth';
import { SKY_FOG_METERS } from './gameFog';
import { domeUv, gameDirection, gameStarsMesh, GameStars, readGameStars, STARS_VIEW, starsLight, starsThroughFog, starsView } from './gameStars';

describe('gameStars', () => {
  // As the render service writes it (stars.py)
  const environment = {
    stars: {
      tint: [1, 1, 1], colorIntensity: 5, tiling: [8, 8], emissiveColor: [1, 1, 1], emissiveIntensity: 0.86275, emissiveTiling: [8, 8],
      skyColorPosZ: [1, 1, 1], skyIntensity: 1, primarySunColor: [1, 0.5, 0.25], staticTint: [1, 1, 1], staticTintIntensity: 0,
      blend: 'additive',
      dome: {
        split: 0.0512,
        upper: { center: [0.713813, 0.301376], matrix: [[0.176438, 0.242769], [0.242769, -0.176438]] },
        lower: { center: [0.294825, 0.705723], matrix: [[-0.164458, 0.226283], [-0.226285, -0.164459]] },
      },
      curves: { color: 'srgb', twinkle: 'linear' },
      pictures: { color: 'data:image/png;base64,AAAA', twinkle: 'data:image/png;base64,BBBB' },
    },
  };
  const stars = readGameStars(environment) as GameStars;

  it('reads the star sphere from the court\'s environment', () => {
    expect(stars.colorIntensity).toBe(5);
    expect(stars.emissiveIntensity).toBeCloseTo(0.86275, 9);
    expect(stars.tiling).toEqual([8, 8]);
    expect(stars.split).toBeCloseTo(0.0512, 9);
    expect(stars.upper.center).toEqual([0.713813, 0.301376]);
    expect(stars.lower.matrix[1]).toEqual([-0.226285, -0.164459]);
    expect(stars.pictures.color).toBe('data:image/png;base64,AAAA');
  });

  it('has no stars without the entry, or with one a part of which is missing', () => {
    expect(readGameStars(null)).toBeNull();
    expect(readGameStars({ sun: {} })).toBeNull();
    expect(readGameStars({ stars: 'not an object' })).toBeNull();
    expect(readGameStars({ stars: { ...environment.stars, tiling: [8] } })).toBeNull();
    expect(readGameStars({ stars: { ...environment.stars, dome: { ...environment.stars.dome, upper: { center: [0, 0] } } } })).toBeNull();
    expect(readGameStars({ stars: { ...environment.stars, pictures: { color: 'x' } } })).toBeNull();
    expect(readGameStars({ stars: { ...environment.stars, colorIntensity: Number.NaN } })).toBeNull();
  });

  it('turns a scene direction into the game\'s axes: up stays up, the scene\'s -z is the game\'s x, its -x the game\'s y', () => {
    expect(gameDirection([0, 1, 0])).toEqual([-0, -0, 1]);
    expect(gameDirection([0, 0, -1])).toEqual([1, -0, 0]);
    expect(gameDirection([-1, 0, 0])).toEqual([-0, 1, 0]);
  });

  it('puts the zenith and the nadir at the centers of the two discs', () => {
    expect(domeUv(stars, [0, 0, 1])).toEqual([0.713813, 0.301376]);
    expect(domeUv(stars, [0, 0, -3])).toEqual([0.294825, 0.705723]);
  });

  it('maps above the split through the upper disc and the rest through the lower, each stereographic', () => {
    // 45 degrees up toward x: q = tan(22.5 degrees)
    const q = Math.tan(Math.PI / 8);
    const [u, v] = domeUv(stars, [1, 0, 1]);
    expect(u).toBeCloseTo(0.713813 + 0.176438 * q, 9);
    expect(v).toBeCloseTo(0.301376 + 0.242769 * q, 9);
    // The horizon is under the split: q = (0, 1) on the lower disc
    const [hu, hv] = domeUv(stars, [0, 2, 0]);
    expect(hu).toBeCloseTo(0.294825 + 0.226283, 9);
    expect(hv).toBeCloseTo(0.705723 - 0.164459, 9);
    // Either side of the split
    expect(domeUv(stars, [1, 0, 0.05])[0]).toBeLessThan(0.2);
    expect(domeUv(stars, [1, 0, 0.0525])[0]).toBeGreaterThan(0.8);
  });

  it('lights the stars with the material\'s own light and the view\'s sky tint and sun', () => {
    expect(starsLight(stars)).toEqual([1, 1, 1]);
    const lit = starsLight({ ...stars, skyIntensity: 2, staticTintIntensity: 3 }, { skyTint: [0.5, 0, 0], sunIntensity: [4, 4, 4] });
    // (1 + 0.5) * 2 + 1 * 4 + 1 * 3, (1 + 0) * 2 + 0.5 * 4 + 3, (1 + 0) * 2 + 0.25 * 4 + 3
    expect(lit).toEqual([10, 7, 6]);
  });

  it('takes the view\'s sky tint and sun from the level and the map, the map\'s first', () => {
    const level = { dws: { sky: { skyTint: [0.5, 0.25, 0.125], intensity: 2 }, sun: { intensity: 3 } } };
    expect(starsView(level)).toEqual({ skyTint: [1, 0.5, 0.25], sunIntensity: [3, 3, 3] });
    expect(starsView({ ...level, mapLighting: { skyLightIntensity: 100, sunIntensity: 5 } }))
      .toEqual({ skyTint: [50, 25, 12.5], sunIntensity: [5, 5, 5] });
    // Sigma Stadium's: (1 + 0.846873 x 100) x 1 + 1 x 5
    const sigma = starsView({ dws: { sky: { skyTint: [0.846873, 0.846873, 0.846873], intensity: 1 }, sun: { intensity: 5 } }, mapLighting: { skyLightIntensity: 100, sunIntensity: 5 } });
    expect(starsLight({ ...stars, primarySunColor: [1, 1, 1] }, sigma)[0]).toBeCloseTo(90.6873, 4);
  });

  it('adds nothing for an environment without the level\'s sky', () => {
    expect(starsView(null)).toEqual({ skyTint: [0, 0, 0], sunIntensity: [0, 0, 0] });
    expect(starsView({ dws: { sky: { skyTint: [1, 1], intensity: 1 } } }).skyTint).toEqual([0, 0, 0]);
    expect(starsView({ dws: { sky: { skyTint: [1, 1, 1] } } }).skyTint).toEqual([0, 0, 0]);
  });

  it('draws the stars over the sky, added to it, with the dome\'s discs and the pictures as the game samples them', async () => {
    const THREE = await import('three');
    const loaded: InstanceType<typeof THREE.Texture>[] = [];
    const urls: string[] = [];
    const built = gameStarsMesh(THREE, stars, url => { urls.push(url); const t = new THREE.Texture(); loaded.push(t); return t; }, 8);
    const material = built.mesh.material;

    expect(urls).toEqual(['data:image/png;base64,AAAA', 'data:image/png;base64,BBBB']);
    expect(loaded[0].colorSpace).toBe(THREE.SRGBColorSpace);
    expect(loaded[1].colorSpace).toBe(THREE.NoColorSpace);
    for (const texture of loaded) {
      expect(texture.wrapS).toBe(THREE.RepeatWrapping);
      expect(texture.wrapT).toBe(THREE.RepeatWrapping);
      expect(texture.flipY).toBeFalse();
      expect(texture.generateMipmaps).toBeFalse();
      expect(texture.minFilter).toBe(THREE.LinearFilter);
      // Its loader asks for the upload once the picture is there: asked for here, three.js warns that there is none
      expect(texture.version).toBe(0);
    }
    expect(material.blending).toBe(THREE.CustomBlending);
    expect(material.blendSrc).toBe(THREE.OneFactor);
    expect(material.blendDst).toBe(THREE.OneFactor);
    // As far off as there is: drawn where nothing solid stands
    expect(material.depthTest).toBeTrue();
    expect(material.vertexShader).toContain('gl_Position = vec4(position.xy, FARTHEST, 1.0);');
    expect(material.depthWrite).toBeFalse();
    // In the solid pieces' list, right after the sky: a see-through one would be drawn after the court
    expect(material.transparent).toBeFalse();
    expect(built.mesh.renderOrder).toBe(BEHIND.stars);
    // The whole of their light, at the view's exposure, until a fog is put before them
    expect(material.fragmentShader).toContain('* emissiveIntensity) * exposure;');
    expect(material.fragmentShader).toContain('gl_FragColor = vec4(rgb, 1.0);');
    expect(material.fragmentShader).not.toContain('gameFog');
    expect(built.mesh.frustumCulled).toBeFalse();
    expect(built.uniforms['exposure'].value).toBe(8);
    expect(built.uniforms['colorIntensity'].value).toBe(5);
    expect(built.uniforms['split'].value).toBeCloseTo(0.0512, 9);
    expect(built.uniforms['upperU'].value.toArray()).toEqual([0.176438, 0.242769]);
    expect(built.uniforms['lowerV'].value.toArray()).toEqual([-0.226285, -0.164459]);
    expect(built.uniforms['light'].value.toArray()).toEqual([1, 1, 1]);
    expect(built.uniforms['tiling'].value.toArray()).toEqual([8, 8]);
  });

  it('follows the camera each frame and releases its pictures', async () => {
    const THREE = await import('three');
    const loaded: InstanceType<typeof THREE.Texture>[] = [];
    const built = gameStarsMesh(THREE, stars, () => { const t = new THREE.Texture(); loaded.push(t); return t; });
    const camera = new THREE.PerspectiveCamera(50, 2, 0.1, 100);
    camera.position.set(1, 2, 3);
    camera.updateMatrixWorld();
    camera.updateProjectionMatrix();

    (built.mesh.onBeforeRender as unknown as (renderer: unknown, scene: unknown, camera: unknown) => void)(null, null, camera);

    expect(built.uniforms['cameraWorld'].value.elements).toEqual(camera.matrixWorld.elements);
    expect(built.uniforms['inverseProjection'].value.elements).toEqual(camera.projectionMatrixInverse.elements);
    expect(built.uniforms['exposure'].value).toBe(1);
    const dimmed = gameStarsMesh(THREE, stars, () => new THREE.Texture(), 1, { skyTint: [9, 9, 9], sunIntensity: [0, 0, 0] });
    expect(dimmed.uniforms['light'].value.toArray()).toEqual([10, 10, 10]);
    dimmed.dispose();

    const disposed: unknown[] = [];
    for (const texture of loaded) texture.addEventListener('dispose', () => disposed.push(texture));
    built.dispose();
    expect(disposed).toHaveSize(2);
  });

  it('drifts by the clock, within one turn of its picture', async () => {
    const THREE = await import('three');
    let seconds = 250;
    const built = gameStarsMesh(THREE, stars, () => new THREE.Texture(), 1, STARS_VIEW, () => seconds);
    const draw = () => (built.mesh.onBeforeRender as unknown as (renderer: unknown, scene: unknown, camera: unknown) => void)(null, null, new THREE.PerspectiveCamera());

    draw();
    expect(built.uniforms['slide'].value.x).toBeCloseTo(0.25, 9);
    expect(built.uniforms['slide'].value.y).toBeCloseTo(-0.25, 9);
    seconds = 1903.8;
    draw();
    expect(built.uniforms['slide'].value.x).toBeCloseTo(0.9038, 9);
    expect(built.uniforms['slide'].value.y).toBeCloseTo(-0.9038, 9);
    // On the tiles, after the tiling, both pictures alike
    expect(built.mesh.material.fragmentShader).toContain('texture2D(color, uv * tiling + slide)');
    expect(built.mesh.material.fragmentShader).toContain('texture2D(twinkle, uv * emissiveTiling + slide)');
    built.dispose();
  });

  it('lets through the fog what the fog lets through of the sky in each star\'s direction, once', async () => {
    const THREE = await import('three');
    const built = gameStarsMesh(THREE, stars, () => new THREE.Texture());
    const material = built.mesh.material;
    const fog = { gameFogB: { value: new THREE.Vector4(1, 120, 400, 0.5) }, gameFogExposure: { value: 1 } };

    expect(starsThroughFog(material, fog)).toBeTrue();
    expect(starsThroughFog(material, fog)).toBeFalse();

    // The fog's own uniforms, shared with every fogged piece; the fog's function with the axes it turns by
    expect(material.uniforms['gameFogB']).toBe(fog.gameFogB);
    expect(material.fragmentShader).toContain('vec3 gameAxes(vec3 scene)');
    expect(material.fragmentShader).toContain('vec3 gameFog(vec3 worldMeters, vec3 cameraMeters, out vec3 through)');
    expect(material.fragmentShader.indexOf('vec3 gameFog(')).toBeLessThan(material.fragmentShader.indexOf('void main() {'));
    // As far away as the sky is taken to be, in the pixel's own direction; the transmittance alone (the sky adds the fog's light)
    expect(material.fragmentShader).toContain(`gameFog(cameraPosition + g * ${SKY_FOG_METERS.toFixed(1)}, cameraPosition, starsThrough);`);
    expect(material.fragmentShader).toContain('gl_FragColor = vec4(rgb * starsThrough, 1.0);');
    expect(material.fragmentShader).not.toContain('gl_FragColor = vec4(rgb, 1.0);');
    expect(material.fragmentShader).not.toContain('gameFogExposure;\n  gl_FragColor');
    built.dispose();

    // A shader that is not the stars' stays as it is
    const other = { fragmentShader: 'void main() { gl_FragColor = vec4(1.0); }', uniforms: {}, needsUpdate: false };
    expect(starsThroughFog(other, fog)).toBeFalse();
    expect(other.needsUpdate).toBeFalse();
  });
});

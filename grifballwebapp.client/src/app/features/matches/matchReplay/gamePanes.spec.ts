import { applyGamePanes, GLASS_EXTENSION } from './gamePanes';

describe('applyGamePanes', () => {
  /** A pane whose material carries the extension given, on a mesh with coordinates or without. */
  const setup = async (extension: unknown, { coordinates = true, failing = false } = {}) => {
    const THREE = await import('three');
    const material = new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.66 });
    if (extension) material.userData['gltfExtensions'] = { [GLASS_EXTENSION]: extension };
    const geometry = new THREE.BoxGeometry(5, 22.7, 0.025);
    if (!coordinates) geometry.deleteAttribute('uv');
    const root = new THREE.Group().add(new THREE.Mesh(geometry, material), new THREE.Mesh(geometry, material));
    const loaded: number[] = [], warned: unknown[] = [], picture = new THREE.Texture();
    const taken = await applyGamePanes(THREE, root, async index => {
      loaded.push(index);
      if (failing) throw new Error('The picture would not decode');
      return picture;
    }, { warn: (_message, cause) => warned.push(cause) }, 8);
    return { THREE, material, taken, loaded, warned, picture };
  };

  it('gives a pane its opacity picture in place of its one opacity, through the sRGB curve, once for all that wear it', async () => {
    const { THREE, material, taken, loaded, picture } = await setup({ texCoord: 0, textures: { opacity: 7 } });

    expect([taken, loaded]).toEqual([1, [7]]);
    expect(material.alphaMap).toBe(picture);
    expect([material.opacity, material.transparent]).toEqual([1, true]);
    expect([picture.colorSpace, picture.wrapS, picture.wrapT, picture.anisotropy, picture.channel]).toEqual([THREE.SRGBColorSpace, THREE.RepeatWrapping, THREE.RepeatWrapping, 8, 0]);
  });

  it('reads the picture through the first coordinates when the file does not say which', async () => {
    const { taken, picture } = await setup({ textures: { opacity: 7 } });

    expect([taken, picture.channel]).toEqual([1, 0]);
  });

  it('has a pane mirror nothing: the sun and the lamps are its only light', async () => {
    const { THREE, material } = await setup({ texCoord: 0, textures: { opacity: 7 } });
    const shader = { fragmentShader: THREE.ShaderLib.physical.fragmentShader };
    material.onBeforeCompile(shader as never, null as never);

    expect(shader.fragmentShader).toContain('reflectedLight.indirectDiffuse = reflectedLight.indirectSpecular = vec3( 0.0 );\n\tvec3 totalDiffuse =');
    expect(material.customProgramCacheKey()).toContain('pane-without-mirrors');
  });

  it('leaves a pane of a file without the picture as it is', async () => {
    for (const extension of [null, {}, { textures: {} }]) {
      const { material, taken, loaded } = await setup(extension);
      expect([taken, loaded, material.alphaMap, material.opacity]).toEqual([0, [], null, 0.66]);
    }
  });

  it('keeps the one opacity where the mesh has no coordinates for the picture or the picture does not load', async () => {
    const bare = await setup({ texCoord: 0, textures: { opacity: 7 } }, { coordinates: false });
    expect([bare.taken, bare.loaded, bare.material.opacity]).toEqual([0, [], 0.66]);
    const other = await setup({ texCoord: 1, textures: { opacity: 7 } });
    expect([other.taken, other.material.opacity]).toEqual([0, 0.66]);
    const lost = await setup({ texCoord: 0, textures: { opacity: 7 } }, { failing: true });
    expect([lost.taken, lost.warned.length, lost.material.alphaMap, lost.material.opacity]).toEqual([0, 1, null, 0.66]);
  });
});

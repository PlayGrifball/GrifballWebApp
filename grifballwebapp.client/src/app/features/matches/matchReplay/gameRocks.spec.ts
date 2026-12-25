import * as THREE from 'three';
import { GAME_NORMAL } from './gameNormals';
import { applyGameRocks, packRocks, readRock, reliefNormals, reliefOf, ROCK_EXTENSION, ROCK_FRAGMENT, ROCK_OWN_PLACE, ROCK_OWN_VERTEX, ROCK_PATCH, ROCK_SIDE, ROCK_SURFACE, rockUniforms } from './gameRocks';

describe('gameRocks', () => {
  // As the render service writes it: two gray layers under a darker third, the second read through the rock's own coordinates
  const layer = (second: boolean, scale: number, colors = [[0, 0, 0], [0.5, 0.5, 0.5], [1, 1, 1]]) =>
    ({ second, scale: [scale, scale], offset: [0.25, -0.1], bumpsScale: [scale, scale], bumpsOffset: [0, 0], colors, rough: [0, 1], strength: 1 });
  const extension = () => ({
    texCoord: 0, ownTexCoord: 1, strength: 1,
    layers: [layer(false, 5), layer(true, 3), layer(false, 6, [[0.067, 0.067, 0.067], [0.223, 0.223, 0.223], [0.305, 0.305, 0.305]])],
    textures: { weights: 10, control0: 11, bumps0: 12, control1: 13, bumps1: 14, control2: 15, bumps2: 16 },
  });
  const rockMaterial = (ext: unknown = extension()) => {
    const material = new THREE.MeshStandardMaterial({ map: new THREE.Texture(), normalMap: new THREE.Texture(), roughnessMap: new THREE.Texture(), color: 0x2a2a2a });
    // As the file gives it: a metal of 1 (glTF's own default) times the picture's, which says none
    material.metalness = 1;
    material.aoMap = material.metalnessMap = material.roughnessMap;
    material.userData = { gltfExtensions: { [ROCK_EXTENSION]: ext } };
    return material;
  };
  const sceneOf = (...materials: THREE.Material[]) => {
    const root = new THREE.Group();
    for (const material of materials) root.add(new THREE.Mesh(new THREE.BufferGeometry(), material));
    return root;
  };
  const pictures = () => {
    const made = new Map<number, THREE.Texture>();
    const load = jasmine.createSpy('loadTexture').and.callFake(async (index: number) => {
      if (!made.has(index)) made.set(index, new THREE.Texture());
      return made.get(index)!;
    });
    return { made, load };
  };
  const compiled = (material: THREE.Material) => {
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };
  const stackOf = (material: THREE.Material) => compiled(material).uniforms['rockPictures'].value as THREE.DataArrayTexture;
  const log = () => ({ warn: jasmine.createSpy('warn') });

  it('reads a rock as the render service writes it, and none where something of it is missing', () => {
    expect(readRock(rockMaterial())!.layers[1].second).toBeTrue();
    expect(readRock(new THREE.MeshStandardMaterial())).toBeNull();
    expect(readRock(rockMaterial({ ...extension(), layers: extension().layers.slice(0, 2) }))).toBeNull();
    expect(readRock(rockMaterial({ ...extension(), strength: 'one' }))).toBeNull();
    expect(readRock(rockMaterial({ ...extension(), textures: { ...extension().textures, bumps2: undefined } }))).toBeNull();
    expect(readRock(rockMaterial({ ...extension(), layers: [layer(false, 5), layer(true, 3), { ...layer(false, 6), colors: [[0, 0, 0]] }] }))).toBeNull();
    expect(readRock(rockMaterial({ ...extension(), layers: [layer(false, 5), layer(true, 3), { ...layer(false, 6), scale: [Number.NaN, 1] }] }))).toBeNull();
  });

  it('gives a rock\'s layers their numbers: how each repeats, its colors, its roughness and which coordinates it reads', () => {
    const weights = new THREE.Texture(), stack = new THREE.DataArrayTexture();

    const uniforms = rockUniforms(extension() as never, { weights, stack });

    expect(uniforms['rockWeights'].value).toBe(weights);
    expect(uniforms['rockPictures'].value).toBe(stack);

    // Each list in one row, as three.js sends it soonest
    const row = (name: string) => uniforms[name].value as Float32Array;
    expect(row('rockFrame').slice(4, 8)).toEqual(new Float32Array([3, 3, 0.25, -0.1]));
    expect(row('rockBumpsFrame').slice(8)).toEqual(new Float32Array([6, 6, 0, 0]));
    expect([3, 7, 11].map(at => row('rockLayer')[at])).toEqual([0, 1, 0]);
    // nine colors: each layer's bottom, middle and top
    expect(row('rockColors')).toHaveSize(27);
    expect(row('rockColors').slice(24)).toEqual(new Float32Array([0.305, 0.305, 0.305]));
    expect(uniforms['rockOwnStrength'].value).toBe(1);
  });

  it('lays the layers over a rock\'s own normals in its shader, and lets its baked colors, occlusion and roughness go', async () => {
    const material = rockMaterial(), plain = new THREE.MeshStandardMaterial();
    const baked = [material.map!, material.roughnessMap!].map(texture => spyOn(texture, 'dispose'));
    const own = material.normalMap;
    const { made, load } = pictures();

    expect(await applyGameRocks(THREE, sceneOf(material, plain, material), load, log(), 8)).toBe(1);

    expect(load.calls.allArgs().map(a => a[0]).sort((a, b) => a - b)).toEqual([10, 11, 12, 13, 14, 15, 16]);
    expect([material.map, material.aoMap, material.roughnessMap, material.metalnessMap]).toEqual([null, null, null, null]);
    // Without the picture that said so it would be all metal, which takes none of the sky's diffuse light: black in shade
    expect(material.metalness).toBe(0);
    expect(baked.every(dispose => dispose.calls.count() === 1)).toBeTrue();
    expect(material.normalMap).toBe(own);
    expect(material.color.getHex()).toBe(0xffffff);
    const shader = compiled(material);
    expect(shader.uniforms['rockWeights'].value).toBe(made.get(10));
    for (const picture of [made.get(10)!, stackOf(material)]) expect([picture.wrapS, picture.wrapT, picture.anisotropy]).toEqual([THREE.RepeatWrapping, THREE.RepeatWrapping, 8]);
    expect(shader.vertexShader).toContain('vRockUv = uv;');
    expect(shader.fragmentShader).toContain(ROCK_FRAGMENT);
    expect(shader.fragmentShader).toContain('#include <normal_fragment_maps>' + ROCK_SURFACE);
    // The layers' occlusion is every light's (gameAo.ts), where the court's occlusion is on
    expect(ROCK_SURFACE).toContain('#ifdef GAME_AO\n\t\t\tgameAoGrain = rockShade;\n\t\t#endif');
    expect(material.customProgramCacheKey()).toContain(ROCK_PATCH);
    // the plain material is as it was
    expect(compiled(plain).fragmentShader).toBe(THREE.ShaderLib.standard.fragmentShader);
  });

  it('reads a rock\'s own normals in the model\'s axes where the file has them, in the place of the baked ones', async () => {
    const material = rockMaterial({ ...extension(), textures: { ...extension().textures, own: 17 } });
    const baked = material.normalMap!, gone = spyOn(baked, 'dispose');
    baked.channel = 1;
    const { made, load } = pictures();

    expect(await applyGameRocks(THREE, sceneOf(material), load, log(), 8)).toBe(1);

    const own = material.normalMap!;
    expect(own).toBe(made.get(17)!);
    expect(gone).toHaveBeenCalledTimes(1);
    expect([own.channel, own.wrapS, own.wrapT, own.anisotropy, own.colorSpace]).toEqual([1, THREE.RepeatWrapping, THREE.RepeatWrapping, 8, THREE.NoColorSpace]);
    const shader = compiled(material);
    expect(shader.fragmentShader).toContain('#define ROCK_OWN');
    expect(shader.vertexShader).toContain(ROCK_OWN_PLACE);
    expect([shader.vertexShader, shader.fragmentShader].every(text => text.includes(ROCK_OWN_VERTEX))).toBeTrue();
    // Its relief is drawn for the light probes too (gameAo.ts), its layers' bumps with it
    const relief = reliefOf(material)!;
    expect(relief.own).toBe(own);
    expect(relief.uniforms['rockPictures']).toBe(shader.uniforms['rockPictures']);
    expect(reliefOf([material])).toBeUndefined();
    const normals = reliefNormals(THREE, relief), drawn = { uniforms: {} as Record<string, unknown>, vertexShader: THREE.ShaderLib.normal.vertexShader, fragmentShader: THREE.ShaderLib.normal.fragmentShader };
    normals.onBeforeCompile(drawn as never, null as never);
    expect([normals.normalMap, normals.normalMapType, normals.side]).toEqual([own, THREE.ObjectSpaceNormalMap, THREE.DoubleSide]);
    expect(drawn.uniforms['rockPictures']).toBe(shader.uniforms['rockPictures']);
    expect(drawn.vertexShader).toContain('vRockUv = uv;' + ROCK_OWN_PLACE);
    expect(drawn.vertexShader).toContain(GAME_NORMAL);
    expect(drawn.vertexShader).toContain('vViewPosition = - mvPosition.xyz;');
    expect(drawn.fragmentShader).toContain('#include <normal_fragment_maps>' + ROCK_SURFACE);
    expect([drawn.fragmentShader.includes('#define ROCK_OWN'), drawn.fragmentShader.includes('#define ROCK_BUMPS_APART')]).toEqual([true, relief.apart]);
    expect(normals.customProgramCacheKey()).not.toBe(new THREE.MeshNormalMaterial().customProgramCacheKey());
    // A rock without that picture keeps the baked one, and a program of its own
    const older = rockMaterial();
    await applyGameRocks(THREE, sceneOf(older), pictures().load, log());
    expect(compiled(older).fragmentShader).not.toContain('#define ROCK_OWN');
    expect(older.customProgramCacheKey()).not.toBe(material.customProgramCacheKey());
    expect(reliefOf(older)).toBeUndefined();
  });

  it('packs a rock\'s six repeating pictures in one array of four layers, whatever their sides and color spaces, shared by every rock that repeats them', async () => {
    // Each picture of one color, its texture's number, one more and two more: two sides among them, and one marked as colors
    const load = async (index: number) => {
      const side = index % 2 ? 2 : 4, texture = new THREE.Texture(await createImageBitmap(new ImageData(new Uint8ClampedArray(side * side * 4).map((_, i) => (i % 4 === 3 ? 255 : index + i % 4)), side, side)));
      if (index === 13) texture.colorSpace = THREE.SRGBColorSpace;
      return texture;
    };
    const one = rockMaterial(), two = rockMaterial(), other = rockMaterial({ ...extension(), textures: { ...extension().textures, bumps2: 11 } });

    expect(await applyGameRocks(THREE, sceneOf(one, two, other), load, log(), 4)).toBe(3);

    const stack = stackOf(one), { width, height, depth, data } = stack.image as unknown as { width: number, height: number, depth: number, data: Uint8Array };
    expect([width, height, depth]).toEqual([4, 4, 4]);
    // As the shader reads them, the numbers as they are stored: each control picture with its normal picture's x, then the three y
    expect([0, 1, 2, 3].map(k => [...data.slice(k * 64, k * 64 + 4)])).toEqual([[11, 12, 13, 12], [13, 14, 15, 14], [15, 16, 17, 16], [13, 15, 17, 0]]);
    expect([...data.slice(-4)]).withContext('to the last pixel').toEqual([13, 15, 17, 0]);
    expect([stack.minFilter, stack.generateMipmaps, stack.colorSpace]).toEqual([THREE.LinearMipmapLinearFilter, true, THREE.NoColorSpace]);
    expect(stackOf(two)).toBe(stack);
    // On the GPU, the numbers are let go of, not the size
    stack.onUpdate!(stack);
    expect(stack.image as unknown).toEqual({ data: null, width: 4, height: 4, depth: 4 });
    expect(stackOf(other)).not.toBe(stack);
  });

  it('draws a rock\'s pictures at the largest one\'s side, at most ROCK_SIDE, and leaves one that did not come black', async () => {
    const wide = await createImageBitmap(new ImageData(new Uint8ClampedArray((ROCK_SIDE + 4) * 4).fill(200), ROCK_SIDE + 4, 1));

    const { side, data } = packRocks([wide, null]);

    expect(side).toBe(ROCK_SIDE);
    expect(data).toHaveSize(ROCK_SIDE * ROCK_SIDE * 4 * 4);
    expect(data.slice(0, 4)).toEqual(new Uint8Array([200, 200, 200, 0]));
    expect(packRocks([null, null, null, null, null, null])).toEqual({ side: 1, data: new Uint8Array(16) });
  });

  it('reads a normal picture\'s x beside its control picture, and apart where the two repeat otherwise', async () => {
    const alike = extension(), apart = rockMaterial();
    alike.layers.forEach(l => { l.bumpsOffset = [...l.offset]; });
    const material = rockMaterial(alike);

    expect(await applyGameRocks(THREE, sceneOf(material, apart), pictures().load, log())).toBe(2);

    expect(compiled(material).fragmentShader).not.toContain('#define ROCK_BUMPS_APART');
    expect(compiled(apart).fragmentShader.startsWith('#define ROCK_BUMPS_APART\n')).toBeTrue();
    expect(material.customProgramCacheKey()).not.toBe(apart.customProgramCacheKey());
  });

  it('takes two of a shader\'s 16 textures, all that the scene\'s light leaves a rock on Windows and Macs', () => {
    const samplers = [...ROCK_FRAGMENT.matchAll(/^uniform (?:highp )?sampler\w+ ([^;]+);/gm)].flatMap(m => m[1].split(','));

    expect(samplers.map(name => name.trim())).toEqual(['rockWeights', 'rockPictures']);
    expect(ROCK_SURFACE.match(/ROCK_BUMPS_AT\( \d \), 3\.0/g)).toHaveSize(3);
  });

  it('lays the third layer over the others as a hard light and turns the layers onto the rock\'s own normal', () => {
    expect(ROCK_SURFACE).toContain('mix( 1.0 - 2.0 * ( 1.0 - rockTop ) * ( 1.0 - rockUnder ), 2.0 * rockTop * rockUnder, step( rockTop, vec3( 0.5 ) ) )');
    expect(ROCK_SURFACE).toContain('normal = normalize( rockTurn( rockFlat, normal * rockOwnStrength, rockLayers ) );');
    expect(ROCK_SURFACE).toContain('rockTurn( rockFlat, rockN2, rockLayers )');
    expect(ROCK_SURFACE).withContext('a frame one long each way, however far the rock is drawn out').not.toContain('getTangentFrame');
  });

  it('lays a rock that is one of a mesh\'s several materials', async () => {
    const material = rockMaterial(), plain = new THREE.MeshStandardMaterial();
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), [plain, material]));

    expect(await applyGameRocks(THREE, root, pictures().load, log())).toBe(1);

    expect(material.map).toBeNull();
    expect(compiled(material).fragmentShader).toContain(ROCK_SURFACE);
  });

  it('leaves a shader it does not know as it is', async () => {
    const material = rockMaterial();
    await applyGameRocks(THREE, sceneOf(material), pictures().load, log());
    const shader = { uniforms: {}, vertexShader: 'void main() {}', fragmentShader: 'void main() {}' };

    material.onBeforeCompile(shader as never, null as never);

    expect(shader).toEqual({ uniforms: {}, vertexShader: 'void main() {}', fragmentShader: 'void main() {}' });
  });

  it('keeps the baked rock when a picture does not load, or the rock has no normal picture of its own', async () => {
    const material = rockMaterial(), bare = rockMaterial();
    bare.normalMap = null;
    const map = material.map, said = log();
    const failing = jasmine.createSpy('loadTexture').and.callFake(async (index: number) => {
      if (index === 14) throw new Error('gone');
      return new THREE.Texture();
    });

    expect(await applyGameRocks(THREE, sceneOf(material, bare), failing, said)).toBe(0);

    expect(material.map).toBe(map);
    expect(bare.map).not.toBeNull();
    expect(said.warn).toHaveBeenCalledTimes(1);
    expect(compiled(material).fragmentShader).toBe(THREE.ShaderLib.standard.fragmentShader);
  });
});

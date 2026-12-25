import { webgl } from '@shared/testing/spartanModels';
import { releaseModel } from './spartanScene';
import { applyInfiniteCoatings, arraySide, coatingDeclarations, coatingNormal, CoatingExtension, CoatingZone, forgeBlock, INFINITE_COATING_EXTENSION, patchCoatingShader, pictureArray, SWATCH_SIDE, ZONES } from './infiniteCoating';

describe('applyInfiniteCoatings', () => {
  const zone = (gradient: number, normal: number, changes: Partial<CoatingZone> = {}): CoatingZone => ({
    on: true, gradient, normal, gradientScale: [2, 3], normalScale: [5, 6],
    top: [1, 1, 1], mid: [0.2, 0.4, 0.6], bot: [0, 0, 0],
    roughness: 0.8, roughnessBlack: 0.1, roughnessWhite: 0.9, metallic: 0.3,
    scratchColor: [0.5, 0.5, 0.5], scratchMetallic: 1, scratchRoughness: 0.2, emissive: 0,
    ...changes,
  });
  // As the render service writes it: the part's pictures 0-3, zone 1 and grime, zone 2 off; swatches 4..9
  const coating = (changes: Partial<CoatingExtension> = {}): CoatingExtension => ({
    texCoord: 1,
    textures: { asg: 0, mask0: 1, mask1: 2, normal: 3 },
    density: [4, 2], offset: [0, 1], grime: 0.85, scratch: 0.8, ao: 1, detailNormals: true,
    zones: [zone(4, 5), zone(6, 7, { on: false }), null, null, null, null, null, zone(8, 9)],
    ...changes,
  });

  async function setup(ext: CoatingExtension | null, { failing = false, side = 8, later }: { failing?: boolean, side?: number, later?: (pictures: Promise<void>) => void } = {}) {
    const warned: unknown[] = [];
    const THREE = await import('three');
    const root = new THREE.Group();
    const baked = new THREE.Texture();
    const shared = new THREE.Texture();
    const coatedMaterial = new THREE.MeshStandardMaterial({ name: 'armor|coating:0', side: THREE.DoubleSide, map: baked, normalMap: shared });
    if (ext) coatedMaterial.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: ext };
    const plainMaterial = new THREE.MeshStandardMaterial({ name: 'armor', normalMap: shared });
    const geometry = () => {
      const g = new THREE.BufferGeometry();
      g.setAttribute('tangent', new THREE.BufferAttribute(new Float32Array(4), 4));
      return g;
    };
    const coated = new THREE.Mesh(geometry(), coatedMaterial);
    const mixed = new THREE.Mesh(geometry(), [plainMaterial, coatedMaterial]);
    const plain = new THREE.Mesh(geometry(), plainMaterial);
    root.add(coated, mixed, plain);
    const loaded: number[] = [];
    const count = await applyInfiniteCoatings(THREE, root, async index => {
      loaded.push(index);
      if (failing) throw new Error('The picture would not decode');
      return new THREE.Texture(await createImageBitmap(new ImageData(side, side)));
    }, { warn: (_message, cause) => warned.push(cause) }, 4, later);
    return { THREE, root, coated, mixed, plain, coatedMaterial, plainMaterial, baked, shared, count, loaded, warned };
  }

  const uniformsOf = (material: unknown) => (material as { uniforms: Record<string, { value: never }> }).uniforms;

  it('draws a coated material with the coating, once for every mesh that shares it, and leaves the rest alone', async () => {
    const { THREE, coated, mixed, plain, plainMaterial, count } = await setup(coating());

    expect(count).toBe(1);
    const material = coated.material as InstanceType<typeof THREE.MeshStandardMaterial>;
    expect(material).toBeInstanceOf(THREE.MeshStandardMaterial);
    expect(material.userData['coated']).toBeTrue();
    expect((mixed.material as unknown[])[1]).toBe(material);
    expect((mixed.material as unknown[])[0]).toBe(plainMaterial);
    expect(plain.material as unknown).toBe(plainMaterial);
    // It keeps the name (the coating it wears) and its sides
    expect([material.name, material.side]).toEqual(['armor|coating:0', THREE.DoubleSide]);
  });

  it('turns the coating\'s normals by its own UV set: its meshes lose the bake unwrap\'s tangents, the rest keep theirs', async () => {
    const { coated, mixed, plain } = await setup(coating());

    expect(coated.geometry.getAttribute('tangent')).toBeUndefined();
    expect(mixed.geometry.getAttribute('tangent')).toBeUndefined();
    expect(plain.geometry.getAttribute('tangent')).toBeDefined();
    const material = coated.material as InstanceType<typeof import('three').MeshStandardMaterial>;
    expect(material.normalMap?.channel).toBe(1);
  });

  it('repeats the swatches over the coating\'s own UV set, or the one it names for them (a court\'s Forge block: UV0, its pictures UV1)', async () => {
    const part = (await setup(coating())).coated.material as InstanceType<typeof import('three').MeshStandardMaterial>;
    const block = (await setup(coating({ texCoord: 1, swatchTexCoord: 0 }))).coated.material as InstanceType<typeof import('three').MeshStandardMaterial>;

    expect([part.map?.channel, part.normalMap?.channel]).toEqual([1, 1]);
    expect([block.map?.channel, block.normalMap?.channel]).toEqual([0, 1]);
    expect((uniformsOf(block)['cAsg'].value as { channel: number }).channel).toBe(1);
    // The block's swatches turn their normals in the frame of the set they repeat over; a part has one set, one frame
    const frames = (material: unknown) => uniformsOf(material)['cFrames'].value as number;
    expect([frames(part), frames(block)]).toEqual([0, 1]);
    expect(frames((await setup(coating({ texCoord: 1, swatchTexCoord: 1 }))).coated.material)).toBe(0);
  });

  it('reads the part\'s pictures as data through the coating\'s UV set, and each zone\'s numbers', async () => {
    const { THREE, coated } = await setup(coating());
    const u = uniformsOf(coated.material);
    const asg = u['cAsg'].value as InstanceType<typeof THREE.Texture>;

    expect([asg.channel, asg.colorSpace, asg.anisotropy]).toEqual([1, THREE.NoColorSpace, 4]);
    expect((u['cDensity'].value as InstanceType<typeof THREE.Vector2>).toArray()).toEqual([4, 2]);
    expect((u['cGlobal'].value as InstanceType<typeof THREE.Vector4>).toArray()).toEqual([0.85, 0.8, 1, 1]);
    const scale = u['cScale'].value as InstanceType<typeof THREE.Vector4>[];
    expect(scale).toHaveSize(ZONES);
    expect(scale[0].toArray()).toEqual([2, 3, 5, 6]);
    const mid = (u['cMid'].value as InstanceType<typeof THREE.Vector3>[])[0];
    expect(mid.toArray()).toEqual([0.2, 0.4, 0.6]);
    const extra = (u['cExtra'].value as InstanceType<typeof THREE.Vector4>[]).map(v => v.w);
    expect(extra).toEqual([1, 0, 0, 0, 0, 0, 0, 1]);
  });

  it('stacks the zones\' swatches in two arrays, patterns and normal maps, each picture once at the pictures\' side', async () => {
    const { THREE, coated, loaded } = await setup(coating(), { side: 16 });
    const u = uniformsOf(coated.material);
    const layers = (u['cLayers'].value as InstanceType<typeof THREE.Vector2>[]).map(v => v.toArray());
    const gradients = u['cGradients'].value as InstanceType<typeof THREE.DataArrayTexture>;

    expect(layers.slice(0, 2)).toEqual([[0, 0], [1, 1]]);
    expect(layers[7]).toEqual([2, 2]);
    expect([gradients.image.width, gradients.image.depth]).toEqual([16, 3]);
    expect(gradients.wrapS).toBe(THREE.RepeatWrapping);
    expect([...new Set(loaded)].sort((a, b) => a - b)).toEqual([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    expect(loaded).toHaveSize(10);
  });

  it('stacks the normal maps of materials of unlike picture sides apart, so one large picture does not enlarge the rest', async () => {
    const THREE = await import('three');
    const wearing = (normal: number) => {
      const material = new THREE.MeshStandardMaterial();
      material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating({ zones: [zone(4, normal), null, null, null, null, null, null, zone(4, 5)] }) };
      return new THREE.Mesh(new THREE.BufferGeometry(), material);
    };
    const small = wearing(6), also = wearing(8), large = wearing(7);

    await applyInfiniteCoatings(THREE, new THREE.Group().add(small, also, large), async index =>
      new THREE.Texture(await createImageBitmap(new ImageData(index === 7 ? 16 : 4, index === 7 ? 16 : 4))), { warn: () => undefined });

    const normals = [small, also, large].map(mesh => uniformsOf(mesh.material)['cNormals'].value as InstanceType<typeof THREE.DataArrayTexture>);
    expect(normals.map(array => [array.image.width, array.image.depth])).toEqual([[4, 3], [4, 3], [16, 2]]);
    expect(normals[0]).toBe(normals[1]);
    expect((uniformsOf(large.material)['cLayers'].value as InstanceType<typeof THREE.Vector2>[]).map(v => v.y)[7]).toBe(1);
    expect(uniformsOf(small.material)['cGradients'].value).toBe(uniformsOf(large.material)['cGradients'].value);
  });

  it('draws a part without masks or ASG as its first zone, fully lit', async () => {
    const { coated } = await setup(coating({ textures: { normal: 3 } }));
    const u = uniformsOf(coated.material);
    const pixel = (name: string) => [...((u[name].value as { image: { data: Uint8Array } }).image.data)];

    expect(pixel('cMask0')).toEqual([0, 0, 0, 255]);
    expect(pixel('cMask1')).toEqual([0, 0, 0, 255]);
    expect(pixel('cAsg')).toEqual([255, 0, 0, 255]);
  });

  it('keeps the baked look, and says so, when the coating\'s pictures fail to load', async () => {
    const { coated, coatedMaterial, count, warned } = await setup(coating(), { failing: true });

    expect(count).toBe(0);
    expect(coated.material as unknown).toBe(coatedMaterial);
    expect(coated.geometry.getAttribute('tangent')).toBeDefined();
    expect(warned).toHaveSize(1);
  });

  it('coats a model at once when asked, its pictures still to come, and puts them in the shader it was given meanwhile', async () => {
    const coming: Promise<void>[] = [];
    const { THREE, coated, mixed, count, warned } = await setup(coating({ grimeTexCoord: 2 }), { later: pictures => coming.push(pictures) });

    // There already, its shader the very one it will have: the same pictures' places, read through the same sets
    expect([count, coming.length]).toEqual([1, 1]);
    const material = coated.material as InstanceType<typeof THREE.MeshStandardMaterial>, normal = material.normalMap!;
    expect((mixed.material as unknown[])[1]).toBe(material);
    expect([material.userData['coated'], normal.channel, normal.image as unknown]).toEqual([true, 1, null]);
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: '', fragmentShader: '' }, copy = { ...shader, uniforms: {} as typeof shader.uniforms };
    material.onBeforeCompile(shader as never, null as never);
    // A copy of the material made meanwhile (a far piece's) reads them too
    const own = material.onBeforeCompile;
    own.call(material.clone(), copy as never, null as never);

    await coming[0];

    const whole = await setup(coating({ grimeTexCoord: 2 })), there = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: '', fragmentShader: '' };
    (whole.coated.material as InstanceType<typeof THREE.MeshStandardMaterial>).onBeforeCompile(there as never, null as never);
    const size = (value: unknown) => { const { image, channel } = value as InstanceType<typeof THREE.Texture>; const { width, height, depth } = image as { width: number, height: number, depth?: number }; return [width, height, depth, channel]; };
    expect(Object.keys(shader.uniforms)).toEqual(Object.keys(there.uniforms));
    for (const [name, { value }] of Object.entries(there.uniforms)) {
      const now = shader.uniforms[name].value;
      if ((value as { isTexture?: boolean } | null)?.isTexture) expect(size(now)).withContext(name).toEqual(size(value));
      else expect(now).withContext(name).toEqual(value);
      expect(copy.uniforms[name].value).withContext(name).toBe(now);
      expect(uniformsOf(material)[name].value).withContext(name).toEqual(name.startsWith('c') && !(now instanceof Float32Array) ? now as never : uniformsOf(whole.coated.material)[name].value);
    }
    // The very normal map it had, its picture now in it
    expect(material.normalMap).toBe(normal);
    expect([(normal.image as ImageBitmap).width, normal.version > 0, normal.anisotropy, warned]).toEqual([8, true, 4, []]);
  });

  it('gives a model coated at once its baked look back when the pictures do not come', async () => {
    const coming: Promise<void>[] = [];
    const { THREE, root, coated, mixed, coatedMaterial, plainMaterial, warned } = await setup(coating(), { failing: true, later: pictures => coming.push(pictures) });
    // A far piece wears a copy of its look by then
    const far = new THREE.Mesh(new THREE.BufferGeometry(), (coated.material as InstanceType<typeof THREE.MeshStandardMaterial>).clone());
    root.add(far);
    expect(coated.material as unknown).not.toBe(coatedMaterial);

    await coming[0];

    expect([coated.material, (mixed.material as unknown[])[1], far.material] as unknown[]).toEqual([coatedMaterial, coatedMaterial, coatedMaterial]);
    expect((mixed.material as unknown[])[0]).toBe(plainMaterial);
    expect(warned).toHaveSize(1);
  });

  it('changes nothing in a model without coatings', async () => {
    const { coated, coatedMaterial, count, loaded } = await setup(null);

    expect([count, loaded]).toEqual([0, []]);
    expect(coated.material as unknown).toBe(coatedMaterial);
  });

  it('lets go of the baked pictures only the coated materials showed, and keeps the ones others still show', async () => {
    const THREE = await import('three');
    const baked = new THREE.Texture(), shared = new THREE.Texture();
    const freed: string[] = [];
    baked.addEventListener('dispose', () => freed.push('baked'));
    shared.addEventListener('dispose', () => freed.push('shared'));
    const coatedMaterial = new THREE.MeshStandardMaterial({ map: baked, normalMap: shared });
    coatedMaterial.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating() };
    const root = new THREE.Group().add(
      new THREE.Mesh(new THREE.BufferGeometry(), coatedMaterial),
      new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ normalMap: shared })));

    await applyInfiniteCoatings(THREE, root, async () => new THREE.Texture(await createImageBitmap(new ImageData(4, 4))), { warn: () => undefined });

    expect(freed).toEqual(['baked']);
  });

  it('frees the coating\'s arrays with the model', async () => {
    const { THREE, root, coated } = await setup(coating());
    const scene = new THREE.Scene();
    scene.add(root);
    let freed = 0;
    (uniformsOf(coated.material)['cGradients'].value as InstanceType<typeof THREE.Texture>).addEventListener('dispose', () => freed++);

    releaseModel(THREE, scene, root);

    expect(freed).toBeGreaterThan(0);
  });

  it('gives the shader its uniforms and its coating code when three.js compiles it', async () => {
    const { coated } = await setup(coating({ detailNormals: false }));
    const material = coated.material as InstanceType<typeof import('three').MeshStandardMaterial>;
    const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '', fragmentShader: '#include <common>\n#include <map_fragment>' };

    material.onBeforeCompile(shader as never, undefined as never);

    expect(shader.uniforms['cGradients']).toBe(uniformsOf(material)['cGradients']);
    // Its zones' numbers in one row, which three.js sends as they are
    const tops = (shader.uniforms['cTop'] as { value: Float32Array }).value;
    expect([tops.constructor, tops.length, [...tops.slice(0, 6)]]).toEqual([Float32Array, ZONES * 3, [1, 1, 1, 1, 1, 1]]);
    expect(shader.fragmentShader).toContain('co = coating(vNormalMapUv, vMapUv);');
    expect(material.customProgramCacheKey()).toBe(INFINITE_COATING_EXTENSION);
    // Without its swatches' normal maps: the part's own alone
    expect((uniformsOf(material)['cGlobal'].value as { w: number }).w).toBe(0);
  });

  it('stacks pictures at the largest swatch side unless told, leaving a missing one\'s layer empty', async () => {
    const THREE = await import('three');
    const full = await createImageBitmap(new ImageData(new Uint8ClampedArray(4 * 4 * 4).fill(255), 4, 4));

    const array = pictureArray(THREE, [null, full]);
    const { width, depth, data } = array.image as unknown as { width: number, depth: number, data: Uint8Array };

    expect([width, depth]).toEqual([SWATCH_SIDE, 2]);
    const layer = SWATCH_SIDE * SWATCH_SIDE * 4;
    expect(data.subarray(0, layer).every(v => v === 0)).toBeTrue();
    expect(data[layer]).toBe(255);
  });

  it('keeps a material\'s own glow (the theater\'s team tint) beside the coating\'s', () => {
    const patched = patchCoatingShader('#include <emissivemap_fragment>');

    expect(patched).toContain('totalEmissiveRadiance += co.glow;');
  });

  it('runs a normal map\'s y the way v runs, as the frame it is turned by: down, in glTF as in the game', () => {
    expect(coatingDeclarations).toContain('float y = c.g * 2.0 - 1.0;');
    expect(coatingDeclarations).not.toContain('1.0 - c.g');
  });

  it('reads a part without its own normal map through the coating\'s UV set all the same', async () => {
    const { coated } = await setup(coating({ textures: { asg: 0, mask0: 1 } }));
    const material = coated.material as InstanceType<typeof import('three').MeshStandardMaterial>;

    // vNormalMapUv, which the shader reads every picture through, is the normal map's set
    expect(material.normalMap?.channel).toBe(1);
  });

  it('lets go of a coated part\'s decoded pictures once they are on the GPU', async () => {
    const { coated } = await setup(coating());
    const asg = uniformsOf(coated.material)['cAsg'].value as InstanceType<typeof import('three').Texture>;
    const bitmap = asg.image as ImageBitmap;

    asg.onUpdate!(asg);

    expect(bitmap.width).toBe(0);
  });

  it('keeps the baked look of a part that is see-through or cut out: the coating draws neither', async () => {
    const THREE = await import('three');
    const cutOut = new THREE.MeshStandardMaterial({ alphaTest: 0.5 });
    cutOut.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating() };
    const blended = new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.6 });
    blended.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating() };
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), cutOut), new THREE.Mesh(new THREE.BufferGeometry(), blended));

    const count = await applyInfiniteCoatings(THREE, root, async () => new THREE.Texture(await createImageBitmap(new ImageData(4, 4))), { warn: () => undefined });

    expect(count).toBe(0);
    expect((root.children[0] as InstanceType<typeof THREE.Mesh>).material as unknown).toBe(cutOut);
  });

  it('never closes a picture another material still shows, though the loader gave each its own copy of it', async () => {
    const THREE = await import('three');
    const bitmap = await createImageBitmap(new ImageData(4, 4));
    const baked = new THREE.Texture(bitmap);
    // GLTFLoader clones a texture read through another UV set: two textures, one picture
    const clone = baked.clone();
    const coatedMaterial = new THREE.MeshStandardMaterial({ map: clone });
    coatedMaterial.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating() };
    const root = new THREE.Group().add(
      new THREE.Mesh(new THREE.BufferGeometry(), coatedMaterial),
      new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ map: baked })));

    await applyInfiniteCoatings(THREE, root, async () => new THREE.Texture(await createImageBitmap(new ImageData(4, 4))), { warn: () => undefined });

    expect(bitmap.width).toBe(4);
  });

  it('gives the page its turn while it stacks the swatches, and before what comes next', async () => {
    const THREE = await import('three'), material = new THREE.MeshStandardMaterial();
    material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating() };
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), material)), pictures = await Promise.all(Array.from({ length: 10 }, () => createImageBitmap(new ImageData(4, 4))));
    // Every look at the clock finds that long gone by: a turn after each of the six swatches, and one at the end
    let now = 0;
    spyOn(performance, 'now').and.callFake(() => now += 100);
    const turns = spyOn(window, 'setTimeout').and.callThrough();
    expect(await applyInfiniteCoatings(THREE, root, async index => new THREE.Texture(pictures[index]), { warn: () => undefined })).toBe(1);
    expect(turns).toHaveBeenCalledTimes(7);
  });

  it('asks for all its pictures at once, each once, not one after another', async () => {
    const THREE = await import('three'), asked: number[] = [];
    let come = () => undefined as void;
    const here = new Promise<void>(go => { come = go; });
    const parts = [coating(), coating({ textures: { asg: 0, mask0: 1, mask1: 10, normal: 11 } })].map(ext => {
      const material = new THREE.MeshStandardMaterial();
      material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: ext };
      return new THREE.Mesh(new THREE.BufferGeometry(), material);
    });
    const coming = applyInfiniteCoatings(THREE, new THREE.Group().add(...parts), async index => {
      asked.push(index);
      await here;
      return new THREE.Texture(await createImageBitmap(new ImageData(4, 4)));
    }, { warn: () => undefined });

    // None has come yet
    expect(new Set(asked)).toEqual(new Set([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]));
    come();
    expect(await coming).toBe(2);
    expect(asked).toHaveSize(12);
  });

  it('lets go of the swatch pictures once they are in the arrays', async () => {
    const THREE = await import('three');
    const swatches: ImageBitmap[] = [];
    const material = new THREE.MeshStandardMaterial();
    material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: coating() };
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), material));

    await applyInfiniteCoatings(THREE, root, async index => {
      const bitmap = await createImageBitmap(new ImageData(4, 4));
      if (index >= 4) swatches.push(bitmap);
      return new THREE.Texture(bitmap);
    }, { warn: () => undefined });

    expect(swatches.map(b => b.width)).toEqual(swatches.map(() => 0));
  });

  it('sizes an array by its largest picture, never past the largest swatch', () => {
    expect(arraySide([{ width: 256, height: 128 }, null])).toBe(256);
    expect(arraySide([{ width: 4096, height: 4096 }])).toBe(SWATCH_SIDE);
    expect(arraySide([])).toBe(1);
  });

  it('replaces each of the standard shader\'s chunks the coating decides', () => {
    const chunks = ['common', 'map_fragment', 'roughnessmap_fragment', 'metalnessmap_fragment', 'normal_fragment_maps', 'emissivemap_fragment'];
    const patched = patchCoatingShader(chunks.map(c => `#include <${c}>`).join('\n'));

    expect(chunks.filter(c => patched.includes(`#include <${c}>`))).toEqual(['common']);
    expect(patched).toContain('if (cForge > 0.5) co = forge(vNormalMapUv, vMapUv); else co = coating(vNormalMapUv, vMapUv);');
    // One set: the part's normal and its swatches' as one, in that set's frame. Two (a Forge block): the part's in its
    // own set's frame, the swatches' in the frame of the set they repeat over, about the part's normal
    expect(patched).toContain(coatingNormal);
    expect(coatingNormal).toContain('normal = normalize( tbn * mapN );');
    expect(coatingNormal).toContain('vec3 own = normalize( tbn * ( co.base * 2.0 - 1.0 ) );');
    expect(coatingNormal).toContain('mat3 tiles = getTangentFrame( - vViewPosition, own, vMapUv );');
    expect(coatingNormal).toContain('normal = normalize( tiles * ( co.detail * 2.0 - 1.0 ) );');
  });

  describe('a court\'s Forge block, drawn as the game\'s Forge layered shader does', () => {
    const block = (changes: Partial<CoatingExtension> = {}) => coating({ texCoord: 1, swatchTexCoord: 0, ...changes });
    const numbers = (material: unknown, name: string) => (uniformsOf(material)[name].value as { toArray(): number[] }[]).map(v => v.toArray());

    it('is the coating whose swatches repeat over another set than its own pictures\'', async () => {
      expect([forgeBlock({ texCoord: 1, swatchTexCoord: 0 }), forgeBlock({ texCoord: 1, swatchTexCoord: 1 }), forgeBlock({ texCoord: 0 })]).toEqual([true, false, false]);
      const forge = (material: unknown) => uniformsOf(material)['cForge'].value as number;
      expect([forge((await setup(coating())).coated.material), forge((await setup(block())).coated.material)]).toEqual([0, 1]);
    });

    it('takes the shader\'s own defaults for what an older file does not carry', async () => {
      const { coated } = await setup(block());

      // layer opacity 1, ior 0.04, albedo tint spec 0, normal blend on; scratch ior 0.04, tint 0, color blend on
      expect(numbers(coated.material, 'cForgeSlot')[0]).toEqual([1, 0.04, 0, 1]);
      expect(numbers(coated.material, 'cForgeScratch')[0]).toEqual([0.04, 0, 1]);
      // scratch_clip and grunge_clip 255: the ASG picture's scratches and grime cut in over its whole range
      expect((uniformsOf(coated.material)['cClip'].value as { toArray(): number[] }).toArray()).toEqual([1, 1]);
    });

    it('reads the game\'s fields where the file carries them', async () => {
      const zones = [zone(4, 5, { ior: 0, albedoTintSpec: 0.5, scratchIor: 0.02, scratchAlbedoTintSpec: 0.25, layerOpacity: 0.75, colorBlend: false, normalBlend: false }), null, null, null, null, null, null, zone(8, 9)];
      const { coated } = await setup(block({ zones, scratchClip: 51, grungeClip: 102 }));

      expect(numbers(coated.material, 'cForgeSlot')[0]).toEqual([0.75, 0, 0.5, 0]);
      expect(numbers(coated.material, 'cForgeScratch')[0]).toEqual([0.02, 0.25, 0]);
      expect((uniformsOf(coated.material)['cClip'].value as { toArray(): number[] }).toArray()).toEqual([0.2, 0.4]);
    });

    it('layers the slots by their pattern\'s green, their layer opacity and their mask, the base by the first two', () => {
      expect(coatingDeclarations).toContain('float share = g.g * cForgeSlot[k].x * cExtra[k].w * (k == 0 ? 1.0 : mask[max(k - 1, 0)]);');
    });

    it('runs a slot\'s and the grime\'s roughness from black to white by the pattern\'s blue, as the game fills its registers', () => {
      expect(coatingDeclarations).toContain('float rough = mix(cSpec[k].y, cSpec[k].z, g.b) * (cSpec[k].x / 4.0);');
      expect(coatingDeclarations).toContain('r = mix(r, mix(cSpec[7].y, cSpec[7].z, gg.b), grime);');
    });

    it('adds a slot\'s normal to the last, or goes over it where its normal blend is off', () => {
      expect(coatingDeclarations).toContain('n = mix(mix(n, d, share), n + d * share, cForgeSlot[k].w);');
    });

    it('cuts the scratches and the grime in by their amounts over their clips', () => {
      expect(coatingDeclarations).toContain('float scratchMask = clamp((asg.g - 1.0 + cGlobal.y) / cClip.x, 0.0, 1.0);');
      expect(coatingDeclarations).toContain('float grungeMask = clamp((asg.b - 1.0 + cGlobal.x) / cClip.y, 0.0, 1.0);');
    });

    it('reads the grime through the block\'s own set, not the one its swatches repeat over, and adds its normal', () => {
      expect(coatingDeclarations).toContain('vec2 own = vec2(uv.x, 1.0 - uv.y);');
      expect(coatingDeclarations).toContain('vec4 gg = swatch(cGradients, swatchUv(own, cScale[7].xy), cLayers[7].x);');
      expect(coatingDeclarations).toContain('n += (gd + vec2(dFdx(asg.b), -dFdy(asg.b))) * grime;');
    });

    it('runs a normal map\'s y along v as its x along u, neither flipped: the block\'s own, its swatches\' and its grime\'s', () => {
      expect(coatingDeclarations).toContain('vec2 forgeXy(vec3 c) {\n  return c.rg * 2.0 - 1.0;\n}');
      expect(coatingDeclarations).toContain('vec2 b = forgeXy(texture2D(cBaseNormal, uv).rgb);');
      // The slope of a picture's scratches or grime is the game's screen's, which runs down: WebGL's runs up
      expect(coatingDeclarations).toContain('n = mix(n, vec2(dFdx(asg.g), -dFdy(asg.g)), scratched);');
    });

    it('reads a scaled block\'s grime through the set the file stretched for it', async () => {
      const { coated } = await setup(block({ grimeTexCoord: 3 }));
      const material = coated.material as InstanceType<typeof import('three').MeshStandardMaterial>;
      const shader = { uniforms: {}, vertexShader: '#include <common>\n#include <uv_vertex>', fragmentShader: '' };

      material.onBeforeCompile(shader as never, undefined as never);

      expect(material.defines).toEqual({ STANDARD: '', GRIME_UV: 'uv3' });
      expect(shader.vertexShader).toContain('attribute vec2 GRIME_UV;');
      expect(shader.vertexShader).toContain('vGrimeUv = GRIME_UV;');
      expect(coatingDeclarations).toContain('vec2 own = vec2(vGrimeUv.x, 1.0 - vGrimeUv.y);');
      expect(((await setup(block())).coated.material as typeof material).defines).toEqual({ STANDARD: '' });
    });

    it('gives a mesh the map does not scale its pictures\' own set for its grime, and keeps the one a scaled mesh has', async () => {
      const THREE = await import('three');
      const material = new THREE.MeshStandardMaterial();
      material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: block({ grimeTexCoord: 3 }) };
      const mesh = (...sets: string[]) => {
        const geometry = new THREE.BufferGeometry();
        for (const set of sets) geometry.setAttribute(set, new THREE.BufferAttribute(new Float32Array(6), 2));
        return new THREE.Mesh(geometry, material);
      };
      const plain = mesh('uv', 'uv1'), scaled = mesh('uv', 'uv1', 'uv3');
      const stretched = scaled.geometry.getAttribute('uv3');

      await applyInfiniteCoatings(THREE, new THREE.Group().add(plain, scaled), async () => new THREE.Texture(await createImageBitmap(new ImageData(4, 4))), { warn: () => undefined });

      expect(plain.geometry.getAttribute('uv3')).toBe(plain.geometry.getAttribute('uv1'));
      expect(scaled.geometry.getAttribute('uv3')).toBe(stretched);
    });

    it('glows by the slots\' amounts and shares, not where scratched or under grime', () => {
      expect(coatingDeclarations).toContain('e += cExtra[k].z * share;');
      expect(coatingDeclarations).toContain('vec3 glow = c * e * (1.0 - scratchMask) * (1.0 - grime);');
    });

    it('gives its occlusion to the lights, never to its albedo: the sky\'s light whole, a sun\'s by 0.3', () => {
      const patched = patchCoatingShader('#include <aomap_fragment>');

      expect(patched).toContain('#include <aomap_fragment>');
      expect(patched).toContain('#ifndef GAME_AO\n  reflectedLight.indirectDiffuse *= co.light;');
      // Where the court's contact shading is, its lights take the smaller of the two, from before they are summed
      expect(patchCoatingShader('#include <map_fragment>')).toContain('#ifdef GAME_AO\n    gameAoSeen = min(gameAoSeen, co.light);\n  #endif');
      expect(patched).toContain('reflectedLight.directDiffuse *= 1.0 + 0.3 * ( co.light - 1.0 );');
      // A Spartan's part keeps its occlusion in its albedo, and its lights whole
      expect(coatingDeclarations).toContain('mix(vec3(0.5, 0.5, 1.0), detail, cGlobal.w), 1.0, vec2(0.0), 0.04, 0.0);');
    });

    it('sums the swatches\' normals with the block\'s own in the frame of the set they repeat over', () => {
      expect(coatingNormal).toContain('mat3 tiles = getTangentFrame( - vViewPosition, normal, vMapUv );');
      expect(coatingNormal).toContain('vec2 xy = co.xy + vec2( dot( own, tiles[0] ), dot( own, tiles[1] ) );');
    });

    it('takes that frame from the set before the scale stretches it, both axes by the longer one\'s length, as the game does', () => {
      const stretched = coatingNormal.slice(coatingNormal.indexOf('#ifdef GRIME_UV'), coatingNormal.indexOf('vec2 xy ='));
      expect(stretched).toContain('tiles[0] *= length( whole.xz ) / max( length( stretched.xz ), 1e-9 );');
      expect(stretched).toContain('tiles[1] *= length( whole.yw ) / max( length( stretched.yw ), 1e-9 );');
      expect(stretched).toContain('inversesqrt( max( max( dot( tiles[0], tiles[0] ), dot( tiles[1], tiles[1] ) ), 1e-12 ) )');
    });

    for (const [what, changes] of [['a block', {}], ['a scaled block', { grimeTexCoord: 3 }]] as const) it(`compiles for ${what}, where the browser can draw WebGL`, async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const { THREE, coated } = await setup(block(changes));
      const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
      let error = '';
      renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
      const geometry = new THREE.BufferGeometry();
      for (const [name, size] of [['position', 3], ['normal', 3], ['uv', 2], ['uv1', 2], ['uv3', 2]] as const)
        geometry.setAttribute(name, new THREE.BufferAttribute(new Float32Array(size * 3), size));
      const scene = new THREE.Scene();
      scene.add(new THREE.Mesh(geometry, coated.material), new THREE.AmbientLight());

      renderer.compile(scene, new THREE.PerspectiveCamera());
      renderer.forceContextLoss();
      renderer.dispose();

      expect(error).toBe('');
    });
  });

  // Draws with WebGL: the patched standard shader is compiled, and the context is given back
  it('compiles, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { THREE, coated } = await setup(coating());
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const geometry = new THREE.BufferGeometry();
    for (const [name, size] of [['position', 3], ['normal', 3], ['uv', 2], ['uv1', 2]] as const)
      geometry.setAttribute(name, new THREE.BufferAttribute(new Float32Array(size * 3), size));
    const scene = new THREE.Scene();
    scene.add(new THREE.Mesh(geometry, coated.material), new THREE.AmbientLight());

    renderer.compile(scene, new THREE.PerspectiveCamera());
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
  });
});

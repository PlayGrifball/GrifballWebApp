import { webgl } from '@shared/testing/spartanModels';
import { releaseModel } from './spartanScene';
import { sharedPictures } from './sharedPictures';
import { coatedKind, joinCoatedParts, partsFragment, partsVertex, ROW, rowOf } from './coatedParts';
import { applyInfiniteCoatings, CoatingExtension, CoatingZone, coatingDeclarations, INFINITE_COATING_EXTENSION, patchCoatingShader } from './infiniteCoating';

describe('joinCoatedParts', () => {
  type Three = typeof import('three');
  /** A number that looks picked at random, the same one each time. */
  const some = (seed: number) => { const x = Math.sin(seed * 12.9898) * 43758.5453; return x - Math.floor(x); };
  const zone = (seed: number, gradient: number, normal: number): CoatingZone => ({
    on: some(seed) > 0.2, gradient, normal, gradientScale: [1 + some(seed + 1), 2], normalScale: [1, 1 + some(seed + 2)],
    top: [some(seed + 3), 0.5, 1], mid: [0.2, some(seed + 4), 0.6], bot: [0.1, 0, some(seed + 5)],
    roughness: 2 + some(seed + 6), roughnessBlack: 0.1, roughnessWhite: some(seed + 7), metallic: some(seed + 8),
    scratchColor: [some(seed + 9), 0.5, 0.5], scratchMetallic: 1, scratchRoughness: some(seed + 10), emissive: 0.2 * some(seed + 11),
  });
  /** Part `at`'s coating: its own pictures (four from 10 x `at` on), the swatches 100..103 all parts share. */
  const coating = (at: number, changes: Partial<CoatingExtension> = {}): CoatingExtension => ({
    texCoord: 1, textures: { asg: at * 10, mask0: at * 10 + 1, mask1: at * 10 + 2, normal: at * 10 + 3 },
    density: [4 + at, 2], offset: [0.25 * at, 0.5], grime: 0.6, scratch: 0.7, ao: 1 + 0.1 * at, detailNormals: at !== 1,
    zones: Array.from({ length: 8 }, (_, k) => zone(at * 100 + k * 20, 100 + (k % 2), 102 + (k % 2))),
    ...changes,
  });
  const picture = async (index: number, width: number, height: number) => {
    const data = new Uint8ClampedArray(width * height * 4);
    for (let i = 0; i < data.length; i++) data[i] = i % 4 === 3 ? 255 : Math.floor(64 + 128 * some(index * 1000 + i));
    return createImageBitmap(new ImageData(data, width, height));
  };

  /** Three parts side by side under a weapon's node, each a square of its own, wearing the coatings given. */
  async function weapon(coatings: CoatingExtension[], { sizes = {}, marked = true }: { sizes?: Record<number, [number, number]>, marked?: boolean } = {}) {
    const THREE = await import('three');
    const root = new THREE.Group(), node = new THREE.Group();
    if (marked) node.userData['weapon'] = 'Gravity Hammer';
    root.add(node);
    coatings.forEach((ext, at) => {
      const square = new THREE.PlaneGeometry(1, 2);
      square.translate(at - 1, 0, 0);
      square.setAttribute('uv1', square.getAttribute('uv').clone());
      const material = new THREE.MeshStandardMaterial({ name: `lite|coating:${at}` });
      material.userData['gltfExtensions'] = { [INFINITE_COATING_EXTENSION]: ext };
      node.add(new THREE.Mesh(square, material));
    });
    const pictures: InstanceType<Three['Texture']>[] = [];
    await applyInfiniteCoatings(THREE, root, async index => {
      const texture = new THREE.Texture(await picture(index, ...(sizes[index] ?? [16, 16])));
      texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
      texture.needsUpdate = true;
      pictures.push(texture);
      return texture;
    }, { warn: fail }, 1);
    return { THREE, root, node, pictures };
  }

  it('makes one mesh of a weapon\'s parts, its corners told apart, and lets go of what only the parts used', async () => {
    const { THREE, root, node, pictures } = await weapon([coating(0), coating(1), coating(2)]);
    const freed = pictures.map(texture => { const said = jasmine.createSpy('dispose'); texture.addEventListener('dispose', said); return said; });

    expect(await joinCoatedParts(THREE, root)).toBe(3);

    expect(node.children).toHaveSize(1);
    const joined = node.children[0] as InstanceType<Three['Mesh']>, look = joined.material as InstanceType<Three['MeshStandardMaterial']>;
    expect([...(joined.geometry.getAttribute('coatedPart') as InstanceType<Three['BufferAttribute']>).array]).toEqual([0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2]);
    expect(joined.geometry.index!.count).toBe(18);
    expect(Math.max(...joined.geometry.index!.array)).toBe(11);
    expect(look.userData['coatedParts']).toBe(3);
    const { uniforms } = look as unknown as { uniforms: Record<string, { value: { image: { width: number, height: number, depth: number, data: ArrayLike<number> } } }> };
    expect([uniforms['cMasks'].value.image.depth, uniforms['cBaseNormals'].value.image.depth]).toEqual([9, 3]);
    expect([uniforms['cNumbers'].value.image.width, uniforms['cNumbers'].value.image.height]).toEqual([ROW, 3]);
    // The parts' own twelve pictures are gone (the swatches' went into their arrays before)
    expect(freed.filter(said => said.calls.count() > 0).length).toBeGreaterThanOrEqual(12);
    // Nothing is left to join
    expect(await joinCoatedParts(THREE, root)).toBe(0);
  });

  it('leaves apart a part of another picture size, an unmarked model\'s weapon, a Forge block and one part alone', async () => {
    const large = await weapon([coating(0), coating(1), coating(2)], { sizes: { 23: [32, 32] } });
    expect(await joinCoatedParts(large.THREE, large.root)).toBe(2);
    expect(large.node.children).toHaveSize(2);
    const uneven = await weapon([coating(0), coating(1)], { sizes: { 1: [32, 16] } });
    expect(await joinCoatedParts(uneven.THREE, uneven.root)).toBe(0);
    const unmarked = await weapon([coating(0), coating(1)], { marked: false });
    expect(await joinCoatedParts(unmarked.THREE, unmarked.root)).toBe(0);
    const forge = await weapon([coating(0, { swatchTexCoord: 0 }), coating(1, { swatchTexCoord: 0 })]);
    expect(await joinCoatedParts(forge.THREE, forge.root)).toBe(0);
    const stopped = await weapon([coating(0), coating(1)]);
    expect(await joinCoatedParts(stopped.THREE, stopped.root, () => true)).toBe(0);
  });

  it('keeps a picture that a part left apart still shows', async () => {
    const shared = coating(2);
    const { THREE, root, node } = await weapon([coating(0), coating(1), { ...shared, textures: { ...shared.textures, asg: 0 } }], { sizes: { 23: [32, 32] } });
    const other = node.children[2] as InstanceType<Three['Mesh']>;
    const asg = (other.material as unknown as { uniforms: Record<string, { value: InstanceType<Three['Texture']> }> }).uniforms['cAsg'].value;

    expect(await joinCoatedParts(THREE, root)).toBe(2);

    expect((asg.image as ImageBitmap).width).toBe(16);
    // And two parts that share one have it in one layer
    const same = coating(1);
    const pair = await weapon([coating(0), { ...same, textures: { ...same.textures, mask0: 1 } }]);
    expect(await joinCoatedParts(pair.THREE, pair.root)).toBe(2);
    const { uniforms } = (pair.node.children[0] as InstanceType<Three['Mesh']>).material as unknown as { uniforms: Record<string, { value: { image: { depth: number } } }> };
    expect([uniforms['cMasks'].value.image.depth, uniforms['cBaseNormals'].value.image.depth]).toEqual([5, 2]);
  });

  it('joins a body on its bones', async () => {
    const { THREE, root, node } = await weapon([coating(0), coating(1)], { marked: false });
    const bone = new THREE.Bone(), skeleton = new THREE.Skeleton([bone]);
    root.add(bone);
    for (const part of [...node.children] as InstanceType<Three['Mesh']>[]) {
      part.geometry.setAttribute('skinIndex', new THREE.Uint8BufferAttribute(new Uint8Array(16), 4));
      part.geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute(new Float32Array(16), 4));
      const skinned = new THREE.SkinnedMesh(part.geometry, part.material);
      skinned.bind(skeleton);
      part.removeFromParent();
      node.add(skinned);
    }

    expect(await joinCoatedParts(THREE, root)).toBe(2);

    const joined = node.children[0] as InstanceType<Three['SkinnedMesh']>;
    expect([joined.isSkinnedMesh, joined.skeleton, (joined.geometry.getAttribute('skinIndex') as InstanceType<Three['BufferAttribute']>).array.constructor]).toEqual([true, skeleton, Uint8Array]);
  });

  it('changes the coating\'s shader only where it knows it', () => {
    const coated = patchCoatingShader('#include <common>\n#include <map_fragment>');
    const made = partsFragment(coated)!;
    expect(made).not.toContain('uniform sampler2D cAsg');
    expect(made).toContain('texture(cMasks, vec3(uv, coatedLayers.z))');
    expect(made.indexOf('texelFetch(cNumbers')).toBeLessThan(made.indexOf('co = coating('));
    expect(partsFragment(coated.replace('uniform vec4 cGlobal;', 'uniform vec4 cGlobals;'))).toBeNull();
    expect(partsFragment(coatingDeclarations)).toBeNull();
    expect(partsVertex('#include <common>\n#include <uv_vertex>')).toContain('vCoatedPart = coatedPart;');
  });

  it('fills the layer of a picture a part has not with its one color, and gives the joined parts their shader', async () => {
    const bare = coating(1);
    delete bare.textures.mask1;
    const { THREE, root, node } = await weapon([coating(0), bare]);
    expect(await joinCoatedParts(THREE, root)).toBe(2);
    const look = (node.children[0] as InstanceType<Three['Mesh']>).material as InstanceType<Three['MeshStandardMaterial']>;
    const { uniforms } = look as unknown as { uniforms: Record<string, { value: { image: { width: number, height: number, depth: number, data: Uint8Array } } }> };

    const { width, height, depth, data } = uniforms['cMasks'].value.image;
    const colors = Array.from({ length: depth }, (_, layer) => {
      const pixels = new Uint32Array(data.slice(layer * width * height * 4, (layer + 1) * width * height * 4).buffer);
      return new Set(pixels).size;
    });
    expect(colors.filter(count => count === 1)).withContext('layers of one color').toHaveSize(1);
    const shader = { uniforms: {} as Record<string, unknown>, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    look.onBeforeCompile(shader as never, null as never);
    expect(shader.uniforms['cNumbers']).toBe(uniforms['cNumbers']);
    // A list of vectors in one row, which three.js sends as it is
    const vectors = (uniforms['cForgeSlot'] as unknown as { value: { toArray(): number[] }[] }).value;
    expect(shader.uniforms['cForgeSlot']).toEqual({ value: new Float32Array(vectors.flatMap(vector => vector.toArray())) });
    expect(shader.vertexShader).toContain('vCoatedPart = coatedPart;');
    expect(shader.fragmentShader).toContain('texelFetch(cNumbers');
    expect(look.customProgramCacheKey()).toContain('|parts');
  });

  it('writes a part\'s numbers in its row', async () => {
    const { node } = await weapon([coating(1)]);
    const row = rowOf(((node.children[0] as InstanceType<Three['Mesh']>).material as unknown as { uniforms: Record<string, { value: unknown }> }).uniforms, [3, 4, 5, 1]);

    expect(row).toHaveSize(ROW * 4);
    // Its density and offset, its amounts, its layers
    expect([...row.slice((ROW - 3) * 4)].map(n => Math.round(n * 100) / 100)).toEqual([5, 2, 0.25, 0.5, 0.6, 0.7, 1.1, 0, 3, 4, 5, 1]);
  });

  it('draws the very picture the parts draw apart, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    // The last has no second mask: a layer of one color stands for it
    const bare = coating(2);
    delete bare.textures.mask1;
    const { THREE, root } = await weapon([coating(0), coating(1), bare]);
    const canvas = Object.assign(document.createElement('canvas'), { width: 96, height: 64 });
    const renderer = new THREE.WebGLRenderer({ canvas, preserveDrawingBuffer: true });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const scene = new THREE.Scene(), camera = new THREE.OrthographicCamera(-1.5, 1.5, 1, -1, 0.1, 10), sun = new THREE.DirectionalLight(0xffffff, 2);
    camera.position.z = 5;
    sun.position.set(1, 2, 3);
    scene.add(root, sun, new THREE.AmbientLight(0xffffff, 0.5));
    const drawn = () => {
      renderer.render(scene, camera);
      const pixels = new Uint8Array(96 * 64 * 4), gl = renderer.getContext();
      gl.readPixels(0, 0, 96, 64, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
      return pixels;
    };
    // Drawn before they are joined, their decoded pictures would be let go of: the pictures are kept for the joining
    root.traverse(part => {
      const { uniforms } = ((part as InstanceType<Three['Mesh']>).material ?? {}) as { uniforms?: Record<string, { value: unknown }> };
      for (const { value } of Object.values(uniforms ?? {})) if (value instanceof THREE.Texture && !(value instanceof THREE.DataArrayTexture)) value.onUpdate = null as never;
    });
    const apart = drawn(), draws = renderer.info.render.calls;

    expect(await joinCoatedParts(THREE, root)).toBe(3);
    const joined = drawn();

    expect(error).toBe('');
    // The arrays' pixels are on the card alone now
    root.traverse(part => {
      const { uniforms } = ((part as InstanceType<Three['Mesh']>).material ?? {}) as { uniforms?: Record<string, { value: { image: { data: unknown } } }> };
      if (uniforms) expect(['cMasks', 'cBaseNormals', 'cGradients', 'cNormals'].map(name => uniforms[name].value.image.data)).toEqual([null, null, null, null]);
    });
    expect([draws, renderer.info.render.calls]).toEqual([3, 1]);
    expect(new Set(apart).size).withContext('a picture with something in it').toBeGreaterThan(20);
    expect(Math.max(...joined.map((value, i) => Math.abs(value - apart[i])))).toBeLessThanOrEqual(1);
    renderer.forceContextLoss();
    renderer.dispose();
  });

  it('draws the same with the whole scene\'s arrays, as bodies come and go', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    // The second wears two of the first's coatings and one of its own; what the first alone wears goes with it
    const wears = [[0, 1, 2], [2, 1, 3], [4, 5, 0]].map(coatings => coatings.map(at => coating(at)));
    const THREE = await import('three');
    const canvas = Object.assign(document.createElement('canvas'), { width: 96, height: 64 });
    const renderer = new THREE.WebGLRenderer({ canvas, preserveDrawingBuffer: true }), camera = new THREE.OrthographicCamera(-1.5, 1.5, 1, -1, 0.1, 10);
    camera.position.z = 5;
    const drawn = (root: InstanceType<Three['Object3D']>) => {
      const scene = new THREE.Scene(), sun = new THREE.DirectionalLight(0xffffff, 2);
      sun.position.set(1, 2, 3);
      scene.add(root, sun, new THREE.AmbientLight(0xffffff, 0.5));
      renderer.render(scene, camera);
      const pixels = new Uint8Array(96 * 64 * 4), gl = renderer.getContext();
      gl.readPixels(0, 0, 96, 64, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
      return pixels;
    };
    const expected: Uint8Array[] = [];
    for (const coatings of wears) {
      const { root } = await weapon(coatings);
      await joinCoatedParts(THREE, root);
      expected.push(drawn(root));
    }
    // No room over: the arrays grow with each
    const pictures = sharedPictures(THREE, renderer, 0)!;
    const dressed = async (at: number) => {
      const { root } = await weapon(wears[at]);
      expect(await joinCoatedParts(THREE, root, () => false, pictures)).toBe(3);
      return root;
    };
    const same = (root: InstanceType<Three['Object3D']>, at: number) => {
      const now = drawn(root);
      expect(Math.max(...now.map((value, i) => Math.abs(value - expected[at][i])))).withContext(`body ${at}`).toBeLessThanOrEqual(1);
    };

    const [first, second] = await Promise.all([dressed(0), dressed(1)]);
    same(first, 0);
    same(second, 1);
    const both = pictures.megabytes();
    releaseModel(THREE, new THREE.Scene(), first as InstanceType<Three['Group']>);
    same(second, 1);
    // The third takes the layers the first left
    const third = await dressed(2);
    same(second, 1);
    same(third, 2);
    expect(pictures.megabytes()).toBeLessThan(both * 1.5);
    expect(new Set(expected.map(pixels => pixels.join())).size).toBe(3);
    expect(renderer.getContext().getError()).toBe(0);
    pictures.dispose();
    renderer.forceContextLoss();
    renderer.dispose();
  });

  it('keeps arrays of its own where the scene\'s have no room', async () => {
    const { THREE, root, node } = await weapon([coating(0), coating(1)]);
    const release = jasmine.createSpy('release');
    let asked = 0;
    const full = { place: () => Promise.resolve(asked++ ? null : { uniform: { value: new THREE.Texture() }, layers: [0, 1, 2, 3, 4, 5], release }), megabytes: () => 0, dispose: () => undefined };

    expect(await joinCoatedParts(THREE, root, () => false, full)).toBe(2);

    expect(release).toHaveBeenCalledTimes(1);
    const { uniforms } = (node.children[0] as InstanceType<Three['Mesh']>).material as unknown as { uniforms: Record<string, { value: { image: { depth: number } } }> };
    expect(uniforms['cMasks'].value.image.depth).toBe(6);
  });

  /** A graphics card that keeps the first bytes of each layer of the arrays, by array. */
  function layerCard() {
    const holds = new Map<unknown, string[]>(), first = (data: Uint8Array, from = 0) => data.slice(from, from + 32).join();
    const renderer = {
      initTexture: (texture: InstanceType<Three['Texture']>) => { const { data } = texture.image as { data: Uint8Array | null }; holds.set(texture, data ? [first(data)] : []); },
      copyTextureToTexture: (from: unknown, to: unknown, { min, max }: InstanceType<Three['Box3']>, at: InstanceType<Three['Vector3']>, level: number) => {
        if (level === 0) for (let k = 0; k < max.z - min.z; k++) holds.get(to)![at.z + k] = holds.get(from)![min.z + k];
      },
      getContext: () => ({ getParameter: () => 256 }),
    };
    return { holds, renderer, first };
  }

  it('says of each part the very pictures and swatches in the scene\'s arrays that it has in its own', async () => {
    const wears = () => [coating(0), coating(1), coating(2)];
    const alone = await weapon(wears()), shared = await weapon(wears()), { holds, renderer, first } = layerCard(), { THREE } = alone;
    const pictures = sharedPictures(THREE, renderer, 0)!;
    // Another came before, with pictures of its own: no layer has the number it has in the parts' own arrays
    expect(await joinCoatedParts(THREE, (await weapon([coating(5), coating(6)])).root, () => false, pictures)).toBe(2);
    await joinCoatedParts(THREE, alone.root);
    expect(await joinCoatedParts(THREE, shared.root, () => false, pictures)).toBe(3);

    type Uniforms = Record<string, { value: InstanceType<Three['Texture']> }>;
    const lookOf = ({ node }: typeof alone) => (node.children[0] as InstanceType<Three['Mesh']>).material as InstanceType<Three['MeshStandardMaterial']>;
    const given = (from: typeof alone): Uniforms => {
      const shader = { uniforms: {} as Uniforms, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
      lookOf(from).onBeforeCompile(shader as never, null as never);
      return shader.uniforms;
    };
    const [own, scene] = [given(alone), given(shared)];
    /** What the numbers of part `at` point at, texel by texel: its three masks, its normal map, its zones' swatches. */
    const seen = (uniforms: Uniforms, at: number, read: (array: string, layer: number) => string): string[] => {
      const { data } = uniforms['cNumbers'].value.image as unknown as { data: Float32Array }, row = data.subarray(at * ROW * 4, (at + 1) * ROW * 4), layers = row.subarray((ROW - 1) * 4);
      const zones = Array.from({ length: 8 }, (_, k) => row.subarray(k * ((ROW - 3) / 8) * 4)).flatMap(zone => [read('cGradients', zone[0]), read('cNormals', zone[1])]);
      return [...[0, 1, 2].map(k => read('cMasks', layers[k])), read('cBaseNormals', layers[3]), ...zones];
    };
    const inOwn = (array: string, layer: number) => { const { data, width, height } = own[array].value.image as unknown as { data: Uint8Array, width: number, height: number }; return first(data, layer * width * height * 4); };
    const inScene = (array: string, layer: number) => holds.get(scene[array].value)![layer];
    for (const at of [0, 1, 2]) expect(seen(scene, at, inScene)).withContext(`part ${at}`).toEqual(seen(own, at, inOwn));
    // The scene's arrays are not the material's to let go of
    expect(Object.keys((lookOf(shared) as unknown as { uniforms: Uniforms }).uniforms)).not.toContain('cMasks');
    expect(coatedKind(shared.node.children[0] as InstanceType<Three['Mesh']>)).not.toBeNull();
    expect(coatedKind(alone.node.children[0] as InstanceType<Three['Mesh']>)).toBeNull();
  });

  it('keeps arrays of its own when the swatches\' pixels are gone already', async () => {
    const { THREE, root, node } = await weapon([coating(0), coating(1)]), { renderer } = layerCard();
    for (const part of node.children) ((part as InstanceType<Three['Mesh']>).material as unknown as { uniforms: Record<string, { value: { image: { data: unknown } } }> }).uniforms['cGradients'].value.image.data = null;
    expect(await joinCoatedParts(THREE, root, () => false, sharedPictures(THREE, renderer))).toBe(2);
    expect(Object.keys(((node.children[0] as InstanceType<Three['Mesh']>).material as unknown as { uniforms: object }).uniforms)).toContain('cMasks');
  });
});

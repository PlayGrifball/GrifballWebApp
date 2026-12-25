import { webgl } from '@shared/testing/spartanModels';
import * as THREE from 'three';
import { applyInfiniteCoatings, INFINITE_COATING_EXTENSION } from '../../players';
import { setOfOne } from './gameFarCopies';
import { applyGameRocks, reliefNormals, reliefOf, ROCK_EXTENSION } from './gameRocks';
import { asBefore, canShareLooks, rowOf, SHARED_KINDS, sharedShader, shareLooks, withoutUniforms } from './gameSharedLooks';
import { joinShader } from './shaderPatch';

describe('gameSharedLooks', () => {
  /** A picture of its number's own pattern, so that no two are alike: of one pixel, `side` pixels, or as `sides` says. */
  const pictureOf = (side: number, sides: Record<number, number> = {}) => async (index: number) => {
    const across = sides[index] ?? side, data = new Uint8ClampedArray(across * across * 4).map((_, i) => (i % 4 === 3 ? 255 : 40 + (index * 37 + (i >> 2) * 53 + i % 4 * 71) % 200));
    const made = new THREE.Texture(await createImageBitmap(new ImageData(data, across, across)));
    made.wrapS = made.wrapT = THREE.RepeatWrapping;
    made.needsUpdate = true;
    return made;
  };
  /** A leaning square as a court's file keeps it, with two sets of places on its pictures. */
  const shape = () => {
    const made = new THREE.PlaneGeometry(1.6, 1.6, 4, 4).rotateY(0.4);
    made.setAttribute('uv1', new THREE.BufferAttribute(new Float32Array(made.getAttribute('uv').array).map(place => place * 0.75 + 0.1), 2));
    return made;
  };
  const rock = (n: number) => ({
    strength: 1 - n / 10,
    layers: [0, 1, 2].map(k => ({ second: k === 1, scale: [2 + n, 3 + k], offset: [n / 8, k / 4], bumpsScale: [2 + n, 3 + k], bumpsOffset: [n / 8, k / 4], colors: [[n / 5, 0.1, 0.2], [0.5, k / 3, 0.4], [0.9, 0.8, n / 4]], rough: [0.1 * n, 0.6], strength: 1 + k / 4 })),
    textures: { weights: 20 + n, control0: 1, bumps0: 2, control1: 3, bumps1: 4, control2: 5, bumps2: 6, own: 30 + n },
  });
  const zone = (n: number, k: number) => ({
    on: k !== 2, gradient: 40 + k % 3, normal: 50 + k % 3, gradientScale: [1 + n, 2 + k], normalScale: [2 + k, 1 + n], top: [0.9, n / 5, 0.7], mid: [0.5, k / 8, 0.4], bot: [0.1, 0.2, n / 6],
    roughness: 3 + n / 4, roughnessBlack: 0.2, roughnessWhite: 0.6 + n / 20, metallic: n / 6, scratchColor: [n / 4, 1, 1], scratchMetallic: 0.5, scratchRoughness: 0.3, emissive: k === 1 ? 0.2 : 0,
    ior: 0.04 + n / 50, albedoTintSpec: n / 9, layerOpacity: 1 - k / 20,
  });
  const block = (n: number, changes: object = {}) => ({
    texCoord: 1, swatchTexCoord: 0, textures: { asg: 60 + n, mask0: 70 + n, normal: 80 + n }, density: [1 + n, 2], offset: [n / 4, 0.5], grime: 0.4 + n / 10, scratch: 0.5, ao: 1, detailNormals: true, scratchClip: 200 - n * 20, grungeClip: 180,
    zones: [0, 1, 2, 3, 4, 5, 6, 7].map(k => zone(n, k)), ...changes,
  });
  const withExtension = (name: string, extension: unknown, own: object = {}) =>
    new THREE.MeshStandardMaterial({ name: `court|coating:${JSON.stringify(own).length}`, side: THREE.DoubleSide, normalMap: Object.assign(new THREE.Texture(), { channel: 1 }), userData: { gltfExtensions: { [name]: extension } }, ...own });
  const log = { warn: () => undefined };

  /** A court of three rocks and three blocks, side by side, their pictures there. */
  async function courtOf({ sides = {}, loaded = pictureOf(8, sides), blocks = [0, 1, 2].map(n => block(n)) }: { sides?: Record<number, number>, loaded?: (index: number) => Promise<THREE.Texture>, blocks?: object[] } = {}) {
    const court = new THREE.Group(), pieces = [...[0, 1, 2].map(n => withExtension(ROCK_EXTENSION, rock(n))), ...blocks.map((one, n) => withExtension(INFINITE_COATING_EXTENSION, one, { name: `block ${n}` }))].map((material, x) => {
      const mesh = new THREE.Mesh(shape(), material);
      mesh.position.set((x % 3 - 1) * 1.8, x < 3 ? 1 : -1, 0);
      mesh.updateMatrix();
      mesh.matrixAutoUpdate = false;
      court.add(mesh);
      return mesh;
    });
    await applyInfiniteCoatings(THREE, court, loaded, log);
    await applyGameRocks(THREE, court, loaded, log);
    const sets = pieces.map(piece => setOfOne(THREE, piece));
    court.updateMatrixWorld(true);
    return { court, sets, rocks: sets.slice(0, 3), blocks: sets.slice(3), own: sets.map(set => set.material as THREE.MeshStandardMaterial) };
  }
  const uniformsOf = (material: unknown) => (material as { uniforms: Record<string, { value: unknown }> }).uniforms;
  const standIn = (maxFragmentUniforms = 1024) => {
    const copied: string[] = [];
    return { copied, capabilities: { maxFragmentUniforms }, setOpaqueSort: jasmine.createSpy('setOpaqueSort'), copyTextureToTexture: (_: unknown, to: THREE.Texture, __: unknown, { z }: { z: number }) => { copied.push(`${to.name} ${z}`); } };
  };
  const rowNumbers = (sets: readonly THREE.Mesh[]) => sets.map(set => set.geometry.getAttribute('lookRow').array[0]);

  it('gives the rocks one material and the blocks another, each piece its own row, its corners the very ones it had', async () => {
    const { court, sets, rocks, blocks, own } = await courtOf(), renderer = standIn(), joined = jasmine.createSpy('joined'), corners = sets.map(set => set.geometry.getAttribute('position'));

    const shared = shareLooks(THREE, renderer, court, joined)!;
    shared.rocks();
    shared.blocks();

    expect([new Set(rocks.map(one => one.material)).size, new Set(blocks.map(one => one.material)).size, rocks[0].material === blocks[0].material]).toEqual([1, 1, false]);
    expect(joined.calls.allArgs().flat()).toEqual([rocks[0].material, blocks[0].material]);
    expect([rowNumbers(rocks), rowNumbers(blocks)]).toEqual([[0, 1, 2], [0, 1, 2]]);
    expect(sets.map(set => set.geometry.getAttribute('position'))).toEqual(corners);
    const divisor = (rocks[0].geometry.getAttribute('lookRow') as THREE.InstancedBufferAttribute).meshPerAttribute;
    expect(divisor).withContext('one number for all of a set\'s copies').toBeGreaterThan(10000);
    // A row is the material's own numbers
    const { at, layers, length } = rowOf(SHARED_KINDS.forge), looks = uniformsOf(blocks[0].material)['gameLooks'].value as Float32Array;
    expect([...looks.slice((2 * length + at.get('cDensity')!) * 4, (2 * length + at.get('cDensity')!) * 4 + 2)]).toEqual([3, 2]);
    const grime = (uniformsOf(own[4])['cSpec'].value as THREE.Vector4[])[7].toArray().map(Math.fround);
    expect([...looks.slice((length + at.get('cSpec')! + 4) * 4, (length + at.get('cSpec')! + 5) * 4)]).withContext('the fifth zone kept is the grime').toEqual(grime);
    expect([...looks.slice((length + layers) * 4, (length + layers) * 4 + 3)]).toEqual([1, 1, 1]);
    expect((uniformsOf(blocks[0].material)['gameLookMap0'].value as THREE.DataArrayTexture).image.depth).toBe(3);
  });

  it('fills the arrays with the pictures, each let go of when all have been sent, and leaves the others\' swatches where they are', async () => {
    const { court, rocks, own } = await courtOf(), renderer = standIn();
    const weights = own.slice(0, 3).map(material => uniformsOf(material)['rockWeights'].value as THREE.Texture), gone = weights.map((weight, n) => {
      const sent = jasmine.createSpy(`weights ${n}`);
      weight.onUpdate = sent;
      return sent;
    });
    const shared = shareLooks(THREE, renderer, court, () => undefined)!, jobs = shared.rocks();

    expect(jobs).toHaveSize(7);
    jobs.slice(0, 6).forEach(job => { job(); });
    expect(renderer.copied).toHaveSize(6);
    expect(gone.map(sent => sent.calls.count())).toEqual([0, 0, 0]);
    jobs[6]();
    expect(gone.map(sent => sent.calls.count())).toEqual([1, 1, 1]);
    expect(uniformsOf(rocks[0].material)['rockPictures'].value).toBe(uniformsOf(own[0])['rockPictures'].value);
  });

  it('puts pictures of another size in arrays of their own, by a second material of the same shader, and one of a single pixel in its row', async () => {
    const { court, rocks, blocks } = await courtOf({ sides: { 21: 4, 71: 1, 80: 1 } }), shared = shareLooks(THREE, standIn(), court, () => undefined)!;

    shared.rocks();
    shared.blocks();

    expect(rocks[0].material).toBe(rocks[2].material);
    const [one, other] = rocks.map(set => set.material as THREE.Material);
    expect(other).not.toBe(one);
    // What joins the first since is the second's too, and nothing is joined to that one by itself
    joinShader(one, 'later', () => undefined);
    joinShader(other, 'later', () => undefined);
    expect(other.customProgramCacheKey()).toBe(one.customProgramCacheKey());
    expect(one.customProgramCacheKey().endsWith('|shared-rocks|later')).toBeTrue();
    expect(reliefOf(other)).not.toBe(reliefOf(one));
    expect(new Set(blocks.map(set => set.material)).size).toBe(1);
    const { layers, length } = rowOf(SHARED_KINDS.forge), looks = uniformsOf(blocks[0].material)['gameLooks'].value as Float32Array, at = (row: number, n: number) => [...looks.slice((row * length + layers + n) * 4, (row * length + layers + n + 1) * 4)];
    expect([at(0, 0).slice(0, 3), at(1, 0).slice(0, 3)]).toEqual([[0, 0, -1], [1, -1, 0]]);
    expect(at(1, 2).map(part => Math.round(part * 255))).withContext('the mask\'s one color').toEqual([40 + 71 * 37 % 200, 40 + (71 * 37 + 71) % 200, 40 + (71 * 37 + 142) % 200, 255]);
  });

  it('keeps the draws in the order they had: by each piece\'s own material, then as three.js does', async () => {
    const { court, sets, own } = await courtOf(), renderer = standIn(), shared = shareLooks(THREE, renderer, court, () => undefined)!;
    shared.rocks();
    shared.blocks();
    expect(renderer.setOpaqueSort).toHaveBeenCalledOnceWith(asBefore);
    const plain = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial());
    const drawn = [...sets, plain].map((object, n) => ({ object: object as object, material: object.material as THREE.Material, groupOrder: 0, renderOrder: 0, z: 10 - n, id: n }));
    const order = [...drawn].reverse().sort(asBefore).map(({ id }) => id), was = [...own.map((material, n) => ({ id: material.id, n })), { id: plain.material.id, n: 6 }].sort((a, b) => a.id - b.id).map(({ n }) => n);
    expect(order).toEqual(was);
    const [a, b] = [drawn[0], drawn[0]].map((one, n) => ({ ...one, z: n, id: 5 - n }));
    expect([Math.sign(asBefore(a, b)), Math.sign(asBefore({ ...a, z: 1 }, b)), asBefore({ ...a, renderOrder: 1 }, b), asBefore({ ...a, groupOrder: -1 }, b)]).toEqual([-1, 1, 1, -1]);
  });

  it('leaves alone what is alone of its kind or left out, and keeps the decoded copy of a picture that something apart shows too', async () => {
    const { court, sets, blocks, own } = await courtOf(), shown = uniformsOf(own[0])['rockWeights'].value as THREE.Texture, sent = jasmine.createSpy('sent');
    const apart = new THREE.Mesh(shape(), new THREE.MeshStandardMaterial({ map: shown }));
    court.add(apart);
    shown.onUpdate = sent;

    const shared = shareLooks(THREE, standIn(), court, () => undefined, part => part === blocks[0] || part === blocks[1])!;
    shared.rocks().forEach(job => { job(); });

    expect(sets.map((set, n) => set.material === own[n])).toEqual([false, false, false, true, true, true]);
    // Sent by itself, it is still there to be sent into the array
    expect(sent).not.toHaveBeenCalled();
    expect(shown.onUpdate as unknown).toBeNull();
    expect(shareLooks(THREE, standIn(), new THREE.Group().add(apart), () => undefined)).toBeNull();
  });

  it('shares no list that a graphics card has no room for', async () => {
    const { court, blocks, own } = await courtOf();
    // Room for the rocks' 352 rows of four numbers, not for the blocks' 696
    shareLooks(THREE, standIn(700), court, () => undefined);
    expect(blocks.map((set, n) => set.material === own[3 + n])).toEqual([true, true, true]);
    for (const kind of [SHARED_KINDS.rocks, SHARED_KINDS.forge]) expect(kind.most * rowOf(kind).length + 300).withContext(kind.name).toBeLessThanOrEqual(1024);
    expect([canShareLooks(standIn()), canShareLooks({}), canShareLooks(null), canShareLooks(standIn(0))]).toEqual([true, false, false, false]);
  });

  it('gives a block its baked look back when the coatings\' pictures do not come', async () => {
    const court = new THREE.Group(), coming: Promise<void>[] = [], baked = [0, 1].map(n => withExtension(INFINITE_COATING_EXTENSION, block(n), { name: `court|coating:${n}` }));
    const meshes = baked.map(material => new THREE.Mesh(shape(), material));
    court.add(...meshes);
    await applyInfiniteCoatings(THREE, court, () => Promise.reject(new Error('gone')), log, 1, pictures => coming.push(pictures));
    const shared = shareLooks(THREE, standIn(), court, () => undefined)!;
    expect(meshes[0].material).toBe(meshes[1].material);

    await coming[0];

    expect(shared.blocks()).toHaveSize(1);
    expect(meshes.map(mesh => mesh.material)).toEqual(baked);
  });

  it('takes the uniforms out of a shader\'s text that a row stands for, and no other', () => {
    expect(withoutUniforms('uniform sampler2D cAsg, cMask0, cMask1;\nuniform vec2 cDensity;\n  uniform highp sampler2D other;', new Set(['cAsg', 'cMask0', 'cDensity']))).toBe('uniform sampler2D cMask1;\n\n  uniform highp sampler2D other;');
    expect(sharedShader(SHARED_KINDS.rocks, { vertexShader: 'void main() {}', fragmentShader: 'void main() {}' })).toBeNull();
  });

  it('reads every number and picture of a rock and of a block by its row, in the shader and in the rock\'s relief', async () => {
    const { court, rocks, blocks, own } = await courtOf({ sides: { 21: 4 } }), shared = shareLooks(THREE, standIn(), court, () => undefined)!;
    shared.rocks();
    shared.blocks();
    const compiled = (material: THREE.Material, { vertexShader, fragmentShader } = THREE.ShaderLib.standard) => {
      const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader, fragmentShader };
      material.onBeforeCompile(shader as never, null as never);
      return shader;
    };
    const materialOf = (set: THREE.Mesh) => set.material as THREE.Material;
    const relief = reliefNormals(THREE, reliefOf(rocks[0].material)!);
    for (const [kind, shader] of [[SHARED_KINDS.rocks, compiled(materialOf(rocks[0]))], [SHARED_KINDS.rocks, compiled(relief, THREE.ShaderLib.normal)], [SHARED_KINDS.forge, compiled(materialOf(blocks[0]))]] as const) {
      const code = shader.fragmentShader.replaceAll(/\/\/.*/g, '');
      expect(kind.numbers.filter(({ name }) => new RegExp(`\\b${name}\\b`).test(code)).map(({ name }) => name)).withContext(kind.name).toEqual([]);
      expect(kind.pictures.filter(name => new RegExp(`texture2D\\(\\s*${name}\\b|sampler2D[^;]*\\b${name}\\b`).test(code))).toEqual([]);
      expect(code).toContain(`uniform vec4 gameLooks[ ${kind.most * rowOf(kind).length} ];`);
      expect(shader.vertexShader).toContain('vLookRow = lookRow;');
      expect(Object.keys(shader.uniforms).filter(name => kind.pictures.includes(name))).withContext('none is sent by itself').toEqual([]);
      expect([shader.uniforms['gameLooks'], shader.uniforms['gameLookMap1']].every(uniform => uniform.value !== null)).toBeTrue();
    }
    const { at } = rowOf(SHARED_KINDS.forge), forge = compiled(materialOf(blocks[0])).fragmentShader;
    expect(forge).toContain(`gameLooks[ gameLookAt + ${at.get('cTop')} + ( k ) ].xyz`);
    expect(forge).withContext('the grime').toContain(`gameLooks[ gameLookAt + ${at.get('cTop')} + 4 ].xyz`);
    expect(forge).not.toContain('Coating coating(');
    // The second material has the first's shader, with lists and pictures of its own; one alone is as it was
    const [one, other] = [rocks[0], rocks[1]].map(set => compiled(materialOf(set)));
    expect(other.fragmentShader).toBe(one.fragmentShader);
    expect(other.uniforms['gameLooks'].value).not.toBe(one.uniforms['gameLooks'].value);
    expect(compiled(own[0]).fragmentShader).toContain('uniform sampler2D rockWeights;');
  });

  // Draws with WebGL, and gives the context back
  it('draws the very same picture, the rocks\' relief too, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    // One rock's and one block's pictures of another size, and one mask a single pixel
    const sides = { 21: 16, 81: 16, 72: 1 }, [apart, shared] = [await courtOf({ sides }), await courtOf({ sides })];
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') }), errors: string[] = [];
    renderer.debug.onShaderError = (gl, _program, vertex, fragment) => { errors.push(`${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`); };
    const target = new THREE.WebGLRenderTarget(192, 128), camera = new THREE.PerspectiveCamera(50, 1.5, 0.1, 50), scene = new THREE.Scene().add(new THREE.HemisphereLight(0xffffff, 0x334455, 2), new THREE.DirectionalLight(0xffeedd, 3));
    camera.position.z = 4.5;
    const read = () => {
      const pixels = new Uint8Array(192 * 128 * 4);
      renderer.readRenderTargetPixels(target, 0, 0, 192, 128, pixels);
      return pixels;
    };
    const draw = ({ court, rocks }: typeof apart) => {
      scene.add(court);
      renderer.setRenderTarget(target);
      renderer.render(scene, camera);
      const lit = read(), reliefs = rocks.map(one => reliefNormals(THREE, reliefOf(one.material)!)), worn = rocks.map(one => one.material);
      court.children.forEach(part => { part.visible = rocks.includes(part as never); });
      rocks.forEach((one, n) => { one.material = reliefs[n] as never; });
      renderer.render(scene, camera);
      rocks.forEach((one, n) => { one.material = worn[n]; });
      court.removeFromParent();
      return { lit, normals: read() };
    };
    const looks = shareLooks(THREE, renderer as never, shared.court, () => undefined)!;
    [...looks.rocks(), ...looks.blocks()].forEach(job => { job(); });
    const before = draw(apart), after = draw(shared);
    renderer.forceContextLoss();
    renderer.dispose();

    expect(errors).toEqual([]);
    expect(before.lit.filter((part, at) => at % 4 !== 3 && part > 0).length).toBeGreaterThan(192 * 128);
    const unlike = (a: Uint8Array, b: Uint8Array) => a.reduce((sum, part, at) => sum + Number(part !== b[at]), 0);
    expect([unlike(before.lit, after.lit), unlike(before.normals, after.normals)]).toEqual([0, 0]);
  });
});

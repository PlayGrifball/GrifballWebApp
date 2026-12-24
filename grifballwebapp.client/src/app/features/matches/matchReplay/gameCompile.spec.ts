import * as THREE from 'three';
import { CARD_MS, compileAhead, CompileRenderer, drawAhead, onePerShader, picturesOf, standIns } from './gameCompile';

describe('gameCompile', () => {
  /** A renderer that says what it was asked, whose card is done after `polls` looks. */
  const stage = (polls = 0, extensions = ['KHR_parallel_shader_compile']) => {
    const said: string[] = [];
    let target: unknown = 'canvas', left = polls;
    const read = new THREE.Texture({ width: 1 } as never);
    const renderer = {
      compileAsync: (root: THREE.Object3D) => { said.push(`compile ${root.name} for ${String(target)}`); return Promise.resolve(root); },
      compile: (root: THREE.Object3D) => { said.push(`hand over ${root.name}`); return new Set(); },
      initTexture: (texture: THREE.Texture) => { said.push(`send ${texture.name}`); },
      getRenderTarget: () => target,
      setRenderTarget: (next: unknown) => { target = next; },
      info: { programs: [{ getUniforms: () => said.push('ask') }] },
      properties: { get: () => ({ uniforms: { joined: { value: read }, number: { value: 1 } } }) },
      getContext: () => ({
        SYNC_GPU_COMMANDS_COMPLETE: 1, SYNC_STATUS: 2, SIGNALED: 3,
        getSupportedExtensions: () => extensions, fenceSync: () => ({}), flush: () => undefined, deleteSync: () => said.push('done'),
        getSyncParameter: () => (left-- > 0 ? 0 : 3),
      }),
    };
    read.name = 'joined';
    const own = new THREE.Texture({ width: 1 } as never);
    own.name = 'own';
    const root = new THREE.Group();
    root.name = 'court';
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ map: own })), new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ map: own })));
    return { renderer: renderer as unknown as CompileRenderer & typeof renderer, said, root, target: () => target };
  };
  const camera = new THREE.PerspectiveCamera();

  it('makes the shaders for the target they draw into, then asks each for its inputs, sends the pictures and waits for the card', async () => {
    const { renderer, said, root, target } = stage(2);

    await compileAhead(renderer, root, camera, new THREE.Scene(), 'float target');

    expect(said).toEqual(['compile court for float target', 'done', 'ask', 'send own', 'send joined', 'done']);
    expect(target()).toBe('canvas');
  });

  it('makes the shaders while the pictures still come, and sends those once they are there', async () => {
    const { renderer, said, root } = stage();
    let come = () => undefined as void;

    const ahead = compileAhead(renderer, root, camera, new THREE.Scene(), 'float target', undefined, undefined, new Promise<void>(done => { come = done; }));
    await new Promise(done => setTimeout(done, 30));
    expect(said).toEqual(['compile court for float target', 'done']);
    come();
    await ahead;

    expect(said).toEqual(['compile court for float target', 'done', 'ask', 'send own', 'send joined', 'done']);
  });

  it('hands the shaders over without asking for what the browser has not got', async () => {
    const { renderer, said, root } = stage(0, []);

    await compileAhead(renderer, root, camera, root, null);

    expect(said).toEqual(['hand over court', 'done', 'ask', 'send own', 'send joined', 'done']);
  });

  it('says while the card takes the shaders in: no frame should be asked for then, and any after', async () => {
    const { renderer, said, root } = stage(1);

    await compileAhead(renderer, root, camera, root, null, undefined, on => said.push(on ? 'hold' : 'go on'));

    expect(said).toEqual(['compile court for null', 'hold', 'done', 'go on', 'ask', 'send own', 'send joined', 'done']);
  });

  it('asks no shader when the renderer lists none', async () => {
    const { renderer, said, root } = stage();
    renderer.info = {} as never;

    await compileAhead(renderer, root, camera, root, null);

    expect(said).toEqual(['compile court for null', 'done', 'send own', 'send joined', 'done']);
  });

  it('waits for no card that cannot say when it is done', async () => {
    const { renderer, said, root } = stage(1);
    const context = renderer.getContext();
    renderer.getContext = (() => ({ ...context, fenceSync: () => null })) as never;

    await compileAhead(renderer, root, camera, root, null);

    expect(said).toEqual(['compile court for null', 'ask', 'send own', 'send joined']);
  });

  it('puts the target back when the shaders cannot be asked for', async () => {
    const { renderer, root, target } = stage();
    renderer.compileAsync = () => { throw new Error('lost'); };

    await expectAsync(compileAhead(renderer, root, camera, root, 'float target')).toBeRejectedWithError('lost');
    expect(target()).toBe('canvas');
  });

  it('stops once nobody waits for it, and does nothing with a renderer that cannot', async () => {
    const { renderer, said, root } = stage();

    await compileAhead(renderer, root, camera, root, null, () => true);
    expect(said).toEqual(['compile court for null', 'done']);
    await expectAsync(compileAhead({ render: () => undefined }, root, camera, root, null)).toBeResolved();
    await expectAsync(compileAhead(null, root, camera, root, null)).toBeResolved();
  });

  it('lets the page have its turn between slices of work', async () => {
    const { renderer, root } = stage();
    let now = 0;
    spyOn(performance, 'now').and.callFake(() => now += 100);
    const turns = spyOn(window, 'setTimeout').and.callThrough();

    await compileAhead(renderer, root, camera, root, null);

    // After each of the three steps
    expect(turns).toHaveBeenCalledTimes(3);
    expect(CARD_MS).toBeGreaterThan(1000);
  });

  it('draws one thing for each shader, the next once the card is done with the last, until nobody waits', async () => {
    const { renderer, said } = stage();
    const root = new THREE.Group(), [one, two, none] = [0, 1, 2].map(() => new THREE.MeshStandardMaterial());
    const add = (name: string, material: THREE.Material | THREE.Material[]) => { root.add(Object.assign(new THREE.Mesh(new THREE.BufferGeometry(), material), { name })); };
    add('first', one);
    add('again', one);
    add('other', two);
    add('unmade', none);
    add('several', [one, two]);
    const programs = new Map<unknown, object>([[one, {}], [two, {}]]);
    renderer.properties.get = ((material: unknown) => ({ currentProgram: programs.get(material) })) as never;

    expect(onePerShader(root, material => (renderer.properties.get(material) as { currentProgram?: object }).currentProgram).map(part => part.name)).toEqual(['first', 'other']);
    await drawAhead(renderer, root, part => said.push(part.name));
    expect(said).toEqual(['first', 'done', 'other', 'done']);
    // A shader drawn with before has its code
    said.length = 0;
    await drawAhead(renderer, root, part => said.push(part.name), undefined, new WeakSet([programs.get(one)!]));
    expect(said).toEqual(['other', 'done']);

    said.length = 0;
    await drawAhead(renderer, root, part => said.push(part.name), () => true);
    await drawAhead(null, root, part => said.push(part.name));
    expect(said).toEqual([]);
  });

  it('has a piece of each kind three.js draws its own way, solid and in any view', () => {
    const kinds = standIns(THREE) as (THREE.Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean })[];

    expect(kinds.map(kind => [!!kind.isInstancedMesh, !!kind.isSkinnedMesh, kind.frustumCulled])).toEqual([[false, false, false], [true, false, false], [false, true, false]]);
    expect(kinds.every(kind => !(kind.material as THREE.Material).transparent && kind.geometry.index!.count === 3)).toBeTrue();
  });

  it('finds each picture that has come once, and none the card draws itself', () => {
    const picture = new THREE.Texture({ width: 1 } as never), drawn = new THREE.WebGLRenderTarget(1, 1, { depthTexture: new THREE.DepthTexture(1, 1) }), root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [new THREE.MeshStandardMaterial({ map: picture, aoMap: new THREE.Texture() }), new THREE.MeshBasicMaterial()]));

    expect([...picturesOf(root, () => ({ a: { value: drawn.texture }, b: { value: drawn.depthTexture }, c: { value: picture }, d: { value: null } }))]).toEqual([picture]);
    expect([...picturesOf(root, () => undefined)]).toEqual([picture]);
  });
});

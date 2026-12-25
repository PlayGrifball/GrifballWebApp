import * as THREE from 'three';
import { CARD_MS, compileAhead, CompileRenderer, onePerShader, picturesOf, standIns } from './gameCompile';

describe('gameCompile', () => {
  /** A renderer that says what it was asked. Its shaders are done after so many looks at them, its card after `polls`. */
  const stage = ({ polls = 0, looks = {} }: { polls?: number, looks?: Record<string, number> } = {}) => {
    const said: string[] = [];
    let target: unknown = 'canvas', left = polls;
    const picture = (name: string) => Object.assign(new THREE.Texture({ width: 1 } as never), { name });
    const read = picture('joined'), own = picture('own');
    const root = Object.assign(new THREE.Group(), { name: 'court' });
    const shaders = new Map<unknown, { isReady(): boolean, getUniforms(): void }>();
    const look = (name: string) => {
      const material = new THREE.MeshStandardMaterial({ map: own });
      let more = looks[name] ?? 0;
      shaders.set(material, { isReady: () => more-- <= 0, getUniforms: () => { said.push(`ask ${name}`); } });
      return material;
    };
    const [one, two] = ['one', 'two'].map(look);
    const add = (name: string, material: THREE.Material | THREE.Material[]) => { root.add(Object.assign(new THREE.Mesh(new THREE.BufferGeometry(), material), { name })); };
    add('first', one);
    add('again', one);
    add('other', two);
    add('unmade', new THREE.MeshStandardMaterial({ map: own }));
    add('several', [one, two]);
    const renderer = {
      compile: (compiled: THREE.Object3D) => { said.push(`compile ${compiled.name} for ${String(target)}`); },
      initTexture: (texture: THREE.Texture) => { said.push(`send ${texture.name}`); },
      getRenderTarget: () => target,
      setRenderTarget: (next: unknown) => { target = next; },
      properties: { get: (material: unknown) => ({ currentProgram: shaders.get(material), uniforms: { joined: { value: read }, number: { value: 1 } } }) },
      getContext: () => ({
        SYNC_GPU_COMMANDS_COMPLETE: 1, SYNC_STATUS: 2, SIGNALED: 3,
        fenceSync: () => ({}), flush: () => undefined, deleteSync: () => said.push('done'), getSyncParameter: () => (left-- > 0 ? 0 : 3),
      }),
    };
    return { renderer: renderer as unknown as CompileRenderer & typeof renderer, said, root, shaders: [shaders.get(one)!, shaders.get(two)!], target: () => target };
  };
  const camera = new THREE.PerspectiveCamera();

  it('makes the shaders for the target they draw into, asks each once for its inputs, sends the pictures and waits for the card', async () => {
    const { renderer, said, root, target } = stage({ polls: 2 });

    await compileAhead(renderer, root, camera, new THREE.Scene(), 'float target');

    expect(said).toEqual(['compile court for float target', 'done', 'ask one', 'ask two', 'send own', 'send joined', 'done']);
    expect(target()).toBe('canvas');
  });

  it('asks for a few shaders at a time where it is told to, the card done with those before the next', async () => {
    const { renderer, said, root, target } = stage();

    await compileAhead(renderer, root, camera, new THREE.Scene(), 'float target', { few: 1 });

    // 'again' wears the first's material, and 'several' has nothing new; one that has no shader yet does not count
    expect(said.slice(0, 6)).toEqual(['compile first for float target', 'done', 'compile other for float target', 'done', 'compile unmade for float target', 'done']);
    expect(said.filter(line => line.startsWith('ask'))).toEqual(['ask one', 'ask two']);
    expect(target()).toBe('canvas');

    said.length = 0;
    await compileAhead(renderer, root, camera, new THREE.Scene(), null, { few: 1, gone: () => true });
    expect(said.filter(line => line.startsWith('compile'))).withContext('nobody waits').toEqual([]);
  });

  it('draws one thing for each shader as it is done, the next once the card is, and sends pictures while none is', async () => {
    const { renderer, said, root } = stage({ looks: { one: 3, two: 1 } });

    await compileAhead(renderer, root, camera, root, null, { draw: part => said.push(`draw ${part.name}`) });

    // Three looks go by before the first shader is done: a picture is sent, then the second shader is, then the other picture
    expect(said).toEqual(['compile court for null', 'done', 'send own', 'ask two', 'draw other', 'done', 'send joined', 'ask one', 'draw first', 'done', 'done']);
  });

  it('makes the shaders of what waits for its pictures meanwhile, and draws with them once those have come', async () => {
    const { renderer, said, root } = stage(), one = (root.children[0] as THREE.Mesh).material, late = Object.assign(new THREE.Texture({ width: 1 } as never), { name: 'late' });
    let come = () => undefined as void;

    const making = compileAhead(renderer, root, camera, root, null, { draw: part => said.push(`draw ${part.name}`), later: { come: new Promise<void>(done => { come = done; }), waits: material => material === one } });
    await new Promise(done => setTimeout(done, 40));
    // The other's done with, its pictures sent; the one waits
    expect(said).toEqual(['compile court for null', 'done', 'ask two', 'draw other', 'done', 'send own', 'send joined']);
    (one as THREE.MeshStandardMaterial).map = late;
    said.length = 0;
    come();
    await making;

    expect(said).toEqual(['ask one', 'draw first', 'done', 'send late', 'send joined', 'done']);
  });

  it('asks what else is to be done once those pictures have come, and does it after they are sent', async () => {
    const { renderer, said, root } = stage(), one = (root.children[0] as THREE.Mesh).material;

    await compileAhead(renderer, root, camera, root, null, { jobs: [() => said.push('job')], later: {
      come: Promise.resolve().then(() => said.push('come')), waits: material => material === one,
      jobs: () => {
        said.push('jobs asked');
        return [() => said.push('late job')];
      },
    } });

    expect(said.indexOf('jobs asked')).toBeGreaterThan(said.indexOf('come'));
    expect(said.indexOf('late job')).toBeGreaterThan(said.lastIndexOf('send joined'));
    expect(said.filter(line => line.endsWith('job'))).toEqual(['job', 'late job']);
    // So does a renderer that makes no shaders ahead
    const plain: string[] = [];
    await compileAhead({}, root, camera, root, null, { jobs: [() => plain.push('job')], later: { come: Promise.resolve().then(() => plain.push('come')), waits: () => false, jobs: () => [() => plain.push('late job')] } });
    expect(plain).toEqual(['job', 'come', 'late job']);
  });

  it('has the shaders of other passes made with its own, each for what it is drawn into, and never draws those', async () => {
    const { renderer, said, root } = stage(), pass = Object.assign(new THREE.Group(), { name: 'pass' });
    pass.add(Object.assign(new THREE.Mesh(new THREE.BufferGeometry(), (root.children[2] as THREE.Mesh).material), { name: 'screen' }));

    await compileAhead(renderer, root, camera, root, 'float target', { draw: part => said.push(`draw ${part.name}`), passes: [{ root: pass, target: null }] });

    // Handed over together, before the card is waited for
    expect(said.slice(0, 3)).toEqual(['compile pass for null', 'compile court for float target', 'done']);
    expect(said.filter(line => line.startsWith('draw'))).toEqual(['draw first', 'draw other']);
  });

  it('does the other jobs once the pictures are sent, one after another, before the card is waited for', async () => {
    const { renderer, said, root } = stage();

    await compileAhead(renderer, root, camera, root, null, { jobs: [() => said.push('job 1'), () => said.push('job 2')] });

    expect(said.slice(-5)).toEqual(['send own', 'send joined', 'job 1', 'job 2', 'done']);
    // A renderer that can make nothing ahead is still to have them done
    said.length = 0;
    await compileAhead({}, root, camera, root, null, { jobs: [() => said.push('job')] });
    expect(said).toEqual(['job']);
  });

  it('is done with the shader it asked for, whatever its material was drawn with since', async () => {
    const { renderer, said, root } = stage({ polls: 1 }), one = (root.children[0] as THREE.Mesh).material, get = renderer.properties.get;
    let plain = false;
    const other = { isReady: () => true, getUniforms: () => said.push('ask plain') }, seen = new WeakSet<object>([other]);
    renderer.properties.get = (material => (plain && material === one ? { uniforms: {}, currentProgram: other } : get(material))) as typeof get;

    const making = compileAhead(renderer, root, camera, root, null, { draw: part => said.push(`draw ${part.name}`), seen });
    // A frame of the plain court, while the card is at them
    plain = true;
    await making;

    expect(said.filter(line => /^(ask|draw)/.test(line))).toEqual(['ask one', 'draw first', 'ask two', 'draw other']);
  });

  it('draws as many as it asks for at a time before it waits for the card, and works as long as it is told between two turns of the page', async () => {
    const { renderer, said, root } = stage();
    let now = 0;
    spyOn(performance, 'now').and.callFake(() => now += 10);
    const making = compileAhead(renderer, root, camera, root, null, { draw: part => said.push(`draw ${part.name}`), few: 2, slice: 1000 });
    await making;

    expect(said.slice(said.indexOf('ask one'))).toEqual(['ask one', 'draw first', 'ask two', 'draw other', 'done', 'send own', 'send joined', 'done']);
  });

  it('leaves a shader done with before, and has its own among them once each is done', async () => {
    const { renderer, said, root, shaders: [one, two] } = stage(), seen = new WeakSet<object>([one]);

    const making = compileAhead(renderer, root, camera, root, null, { draw: part => { said.push(`draw ${part.name} ${seen.has(two)}`); }, seen });
    await making;

    expect(said.filter(line => line.startsWith('draw'))).toEqual(['draw other false']);
    expect(seen.has(two)).toBeTrue();
    expect(onePerShader(root, () => two, seen)).toEqual([]);
  });

  it('says so when a drawing fails', async () => {
    const { renderer, root } = stage();
    await expectAsync(compileAhead(renderer, root, camera, root, null, { draw: () => { throw new Error('lost'); } })).toBeRejectedWithError('lost');
  });

  it('waits for no card that cannot say when it is done', async () => {
    const { renderer, said, root } = stage({ polls: 1 });
    const context = renderer.getContext();
    renderer.getContext = (() => ({ ...context, fenceSync: () => null })) as never;

    await compileAhead(renderer, root, camera, root, null);

    expect(said).not.toContain('done');
  });

  it('puts the target back when the shaders cannot be asked for', async () => {
    const { renderer, root, target } = stage();
    renderer.compile = () => { throw new Error('lost'); };

    await expectAsync(compileAhead(renderer, root, camera, root, 'float target')).toBeRejectedWithError('lost');
    expect(target()).toBe('canvas');
  });

  it('stops once nobody waits for it, and does nothing with a renderer that cannot', async () => {
    const { renderer, said, root } = stage();

    await compileAhead(renderer, root, camera, root, null, { gone: () => true });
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

    // After each of the four steps
    expect(turns).toHaveBeenCalledTimes(4);
    expect(CARD_MS).toBeGreaterThan(1000);
  });

  it('has a piece of each kind three.js draws its own way, solid and in any view', () => {
    const kinds = standIns(THREE) as (THREE.Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean, isBatchedMesh?: boolean })[];

    const each = ['alone', 'set', 'bones', 'batch'];
    expect(kinds.map(kind => each[(kind.isInstancedMesh && 1) || (kind.isSkinnedMesh && 2) || (kind.isBatchedMesh && 3) || 0])).toEqual([...each, ...each]);
    expect(kinds.some(kind => kind.frustumCulled)).toBeFalse();
    // The contact shading draws those seen from their front alone with materials of their own
    expect(kinds.map(kind => (kind.material as THREE.Material).side)).toEqual([...Array(4).fill(THREE.DoubleSide), ...Array(4).fill(THREE.FrontSide)]);
    expect(kinds.every(kind => !(kind.material as THREE.Material).transparent && kind.geometry.index!.count === 3)).toBeTrue();
  });

  it('finds each picture that has come once, and none the card draws itself', () => {
    const picture = new THREE.Texture({ width: 1 } as never), drawn = new THREE.WebGLRenderTarget(1, 1, { depthTexture: new THREE.DepthTexture(1, 1) }), root = new THREE.Group();
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), [new THREE.MeshStandardMaterial({ map: picture, aoMap: new THREE.Texture() }), new THREE.MeshBasicMaterial()]));

    expect([...picturesOf(root, () => ({ a: { value: drawn.texture }, b: { value: drawn.depthTexture }, c: { value: picture }, d: { value: null } }))]).toEqual([picture]);
    expect([...picturesOf(root, () => undefined)]).toEqual([picture]);
  });
});

import { webgl } from '@shared/testing/spartanModels';
import { releaseModel } from './spartanScene';
import { applyEnergySwords, BLADE_DAY_NIGHT, BLADE_EXPOSURE, bladeDayNight, BladeView, ENERGY_SWORD_EXTENSION, EnergySwordExtension } from './energySword';

describe('applyEnergySwords', () => {
  // The default blade's slots and a few of its values, as the render service writes them
  const blade = (changes: Partial<EnergySwordExtension> = {}): EnergySwordExtension => ({
    textures: { AlphaMap: 0, EnergyLayer1: 1, EnergyLayer2: 2, Flowmap: 3, FlowmapOffset: 4, Palette: 5, RevealGradient: 6, UvDistort: 7 },
    values: { emissive_strength: 30, noon_exposure_mult: 1, base_intensity: 1.25, sword_idle_override: 0, flip_alpha_v: true, tex_02_transform: [2, 1, 0.5, 0], palette_hue: [1, 1, 1] },
    ...changes,
  });

  async function setup(ext: EnergySwordExtension | null, failing = false, view?: () => BladeView) {
    const warned: unknown[] = [];
    const THREE = await import('three');
    const root = new THREE.Group();
    const bladeMaterial = new THREE.MeshStandardMaterial();
    if (ext) bladeMaterial.userData['gltfExtensions'] = { [ENERGY_SWORD_EXTENSION]: ext };
    const armor = new THREE.MeshStandardMaterial();
    const geometry = new THREE.BufferGeometry();
    const halfA = new THREE.Mesh(geometry, bladeMaterial);
    const halfB = new THREE.Mesh(geometry, [armor, bladeMaterial]);
    const plain = new THREE.Mesh(geometry, armor);
    root.add(halfA, halfB, plain);
    const loaded: number[] = [];
    const blades = await applyEnergySwords(THREE, root, async index => {
      loaded.push(index);
      if (failing) throw new Error('The texture would not decode');
      return new THREE.Texture();
    }, { warn: (_message, cause) => warned.push(cause) }, view);
    return { THREE, root, halfA, halfB, plain, armor, bladeMaterial, blades, loaded, warned };
  }

  it('draws a blade material with its shader, once for every mesh that shares it, and leaves the armor alone', async () => {
    const { THREE, halfA, halfB, plain, armor, blades } = await setup(blade());

    expect(blades).toHaveSize(1);
    const shader = blades[0];
    expect(halfA.material as unknown).toBe(shader);
    expect((halfB.material as unknown[])[0]).toBe(armor);
    expect((halfB.material as unknown[])[1]).toBe(shader);
    expect(plain.material as unknown).toBe(armor);
    expect(shader).toBeInstanceOf(THREE.ShaderMaterial);
    expect(shader.transparent).toBeTrue();
    expect(shader.depthWrite).toBeFalse();
    expect(shader.side).toBe(THREE.DoubleSide);
  });

  it('carries the blade\'s values: its glow at the renders\' exposure, lit, its flips and transforms', async () => {
    const { blades } = await setup(blade());
    const u = blades[0].uniforms;

    expect(u['emissive'].value).toBeCloseTo(30 * BLADE_EXPOSURE);
    expect(u['alphaMultiplier'].value).toBeCloseTo(BLADE_DAY_NIGHT);
    expect(u['baseIntensity'].value).toBe(1.25);
    expect(u['fade'].value).toBe(0);
    expect(u['flipAlphaV'].value).toBeTrue();
    expect(u['flipFlowV'].value).toBeFalse();
    expect(u['energyTransform2'].value.toArray()).toEqual([2, 1, 0.5, 0]);
    expect(u['uvDistortTransform'].value.toArray()).toEqual([1, 1, 0, 0]);
    expect(u['time'].value).toBe(0);
  });

  it('is lit, each time it is drawn, as the frame it is drawn into: at the renders\' exposure, or in the game\'s own light, and flows on', async () => {
    const values = { ...blade().values, noon_exposure: -1.25, midnight_exposure: 1, noon_exposure_mult: 1, midnight_exposure_mult: 0.4, alpha_multiplier: 0.5 };
    let view: BladeView = { seconds: 3, exposure: null };
    const { halfA, halfB, plain, blades } = await setup(blade({ values }), false, () => view);
    const draw = (mesh: typeof halfB | typeof plain) => { mesh.onBeforeRender(null as never, null as never, null as never, null as never, null as never, null as never); };
    const now = () => ['time', 'emissive', 'alphaMultiplier'].map(name => blades[0].uniforms[name].value as number);

    draw(halfA);
    expect(now()).toEqual([3, 30 * BLADE_EXPOSURE, 0.5 * BLADE_DAY_NIGHT]);
    // The game's frame takes the camera's exposure whole, after: the blade's strength as its material has it, by the time of day alone
    view = { seconds: 4, exposure: 0.5 };
    draw(halfB);
    const day = 1 - 0.6 / 9;
    [4, 30 * day, 0.5 * day].forEach((value, i) => expect(now()[i]).toBeCloseTo(value, 10));
    view = { seconds: 5, exposure: 2 };
    draw(plain);
    expect(now()[0]).withContext('armor is no blade').toBe(4);
  });

  it('lets go of the file its textures came from: eight Spartans\' files are hundreds of megabytes', async () => {
    const THREE = await import('three');
    const root = new THREE.Group();
    const view = (): BladeView => ({ seconds: 0, exposure: null });
    // What is loaded, and something nobody holds: once the browser has cleared that away, it had its chance at the file too
    const load = async () => {
      const material = new THREE.MeshStandardMaterial();
      material.userData['gltfExtensions'] = { [ENERGY_SWORD_EXTENSION]: blade() };
      root.add(new THREE.Mesh(new THREE.BufferGeometry(), material));
      const file = { bytes: new ArrayBuffer(1024) }, nobodys = { bytes: new ArrayBuffer(1024) };
      await applyEnergySwords(THREE, root, async () => (file.bytes.byteLength > 0 ? new THREE.Texture() : Promise.reject(new Error('empty'))), { warn: () => undefined }, view);
      return [new WeakRef(file), new WeakRef(nobodys)];
    };
    const [file, nobodys] = await load();

    // The browser clears away when much was asked for: in a turn of its own, as what was looked at is kept to the turn's end
    const turn = () => new Promise(resolve => setTimeout(resolve));
    const asked: number[][] = [];
    for (let i = 0; i < 100 && nobodys.deref(); i++) {
      await turn();
      asked[i % 8] = new Array<number>(4e6).fill(i);
      await turn();
    }

    if (nobodys.deref()) { pending(`This browser cleared nothing away, asked for ${asked.length} large arrays.`); return; }
    expect(file.deref()).toBeUndefined();
    expect((root.children[0] as InstanceType<typeof THREE.Mesh>).material).toBeInstanceOf(THREE.ShaderMaterial);
  });

  it('dims a blade from its noon strength to its midnight one as the camera\'s exposure rises, and one without the two not at all', () => {
    const values = { noon_exposure: -1.25, midnight_exposure: 1, noon_exposure_mult: 1, midnight_exposure_mult: 0.4 };

    // The shader's measure is -1 up to an exposure of a half, 1.25 from two on
    [[0.25, 1 - 0.6 / 9], [0.5, 1 - 0.6 / 9], [1, 1 - 0.6 * (2.25 / 3 + 0.25) / 2.25], [2, 0.4], [8, 0.4]]
      .forEach(([exposure, strength]) => expect(bladeDayNight(values, exposure)).withContext(String(exposure)).toBeCloseTo(strength, 10));
    expect(bladeDayNight({ noon_exposure: 0, midnight_exposure: 0, noon_exposure_mult: 1, midnight_exposure_mult: 1 }, 0.5)).toBe(1);
    expect(bladeDayNight({}, 0.5)).toBe(1);
  });

  it('reads the palette as color and the masks and flow maps as data', async () => {
    const { THREE, blades } = await setup(blade());
    const u = blades[0].uniforms;

    expect(u['paletteMap'].value.colorSpace).toBe(THREE.SRGBColorSpace);
    expect(u['alphaMap'].value.colorSpace).toBe(THREE.NoColorSpace);
    expect(u['energyMap2'].value.colorSpace).toBe(THREE.NoColorSpace);
  });

  it('keeps the fallback glow for a blade missing a texture, and for a model without blades', async () => {
    const missing = await setup(blade({ textures: { Palette: 5 } }));
    const none = await setup(null);

    expect(missing.blades).toEqual([]);
    expect(missing.halfA.material as unknown).toBe(missing.bladeMaterial);
    expect(missing.loaded).toEqual([]);
    expect(none.blades).toEqual([]);
  });

  it('keeps the fallback glow, and the rest of the model, when a blade\'s texture fails to load', async () => {
    const failed = await setup(blade(), true);

    expect(failed.blades).toEqual([]);
    expect(failed.halfA.material as unknown).toBe(failed.bladeMaterial);
    expect(failed.plain.material as unknown).toBe(failed.armor);
    expect(failed.warned).toHaveSize(1);
  });

  it('frees the blade\'s textures with the model', async () => {
    const { THREE, root, blades } = await setup(blade());
    const scene = new THREE.Scene();
    scene.add(root);
    let freed = 0;
    blades[0].uniforms['paletteMap'].value.addEventListener('dispose', () => freed++);

    releaseModel(THREE, scene, root);

    expect(freed).toBeGreaterThan(0);
  });

  // The one test here that draws with WebGL: only the blade's own shader is compiled, and the context is given back
  it('compiles, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { THREE, blades } = await setup(blade());
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error = `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const scene = new THREE.Scene();
    scene.add(new THREE.Mesh(new THREE.BufferGeometry(), blades[0]));

    renderer.compile(scene, new THREE.PerspectiveCamera());
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
  });
});

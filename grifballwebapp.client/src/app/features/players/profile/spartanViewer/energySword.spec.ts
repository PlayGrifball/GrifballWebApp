import { webgl } from '@shared/testing/spartanModels';
import { releaseModel } from './spartanScene';
import { applyEnergySwords, BLADE_DAY_NIGHT, BLADE_EXPOSURE, ENERGY_SWORD_EXTENSION, EnergySwordExtension } from './energySword';

describe('applyEnergySwords', () => {
  // The default blade's slots and a few of its values, as the render service writes them
  const blade = (changes: Partial<EnergySwordExtension> = {}): EnergySwordExtension => ({
    textures: { AlphaMap: 0, EnergyLayer1: 1, EnergyLayer2: 2, Flowmap: 3, FlowmapOffset: 4, Palette: 5, RevealGradient: 6, UvDistort: 7 },
    values: { emissive_strength: 30, noon_exposure_mult: 1, base_intensity: 1.25, sword_idle_override: 0, flip_alpha_v: true, tex_02_transform: [2, 1, 0.5, 0], palette_hue: [1, 1, 1] },
    ...changes,
  });

  async function setup(ext: EnergySwordExtension | null, failing = false) {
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
    }, { warn: (_message, cause) => warned.push(cause) });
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

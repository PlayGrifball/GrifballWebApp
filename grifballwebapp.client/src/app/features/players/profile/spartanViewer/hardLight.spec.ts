import { webgl } from '@shared/testing/spartanModels';
import { applyHardLights, HARD_LIGHT_EXTENSION, HARD_LIGHT_EXPOSURE, HARD_LIGHT_FIELDS, HARD_LIGHT_SLOTS, HARD_LIGHT_SORT_OFFSET, HardLightExtension, exposeLightBeams, hardLightSort, LIGHT_BEAM_SLOTS, SortedDraw, STAND_IN_SIDE } from './hardLight';

describe('applyHardLights', () => {
  // As the render service writes them: a panel's hard light read through sets 0, 1 and 2, its six pictures 0..5; a beam
  // read through set 0 alone, its five pictures 6..10
  const panel = (changes: Partial<HardLightExtension> = {}): HardLightExtension => ({
    shader: 'hardLight', texCoord: 0, texCoord1: 1, scaleTexCoord: 2,
    values: { Global_Opacity: [1], Color_Emissive: [0, 0.38, 0.78], Pattern_Tile: [2, 4], Energy_transform: [1, 1, 0, 0] },
    textures: Object.fromEntries(HARD_LIGHT_SLOTS.map((slot, i) => [slot, i])),
    ...changes,
  });
  const beam = (): HardLightExtension => ({
    shader: 'lightBeam', texCoord: 0, texCoord1: 0, scaleTexCoord: 0,
    values: { diffuse_texture2_intensity: [100], use_alpha_map_red: [1] },
    textures: Object.fromEntries(LIGHT_BEAM_SLOTS.map((slot, i) => [slot, 6 + i])),
  });

  async function setup(exts: (HardLightExtension | null)[], { failing = false, exposures = [] as [] | [number, number], sides = {} as Record<number, number> } = {}) {
    const THREE = await import('three');
    const warned: unknown[] = [];
    const loaded: number[] = [];
    const root = new THREE.Group();
    const meshes = exts.map((ext, i) => {
      const material = new THREE.MeshStandardMaterial({ name: `bridge-${i}`, side: THREE.DoubleSide, transparent: true });
      if (ext) material.userData['gltfExtensions'] = { [HARD_LIGHT_EXTENSION]: ext };
      // Two units long, as a panel whose places are held in whole numbers is read
      const mesh = new THREE.Mesh(new THREE.PlaneGeometry(2, 0.3), material);
      root.add(mesh);
      return mesh;
    });
    let now = 3;
    const count = await applyHardLights(THREE, root, async index => {
      loaded.push(index);
      if (failing) throw new Error('The picture would not decode');
      return Object.assign(new THREE.Texture(), { image: { width: sides[index] ?? 512, height: sides[index] ?? 512 } });
    }, { warn: (_message, cause) => warned.push(cause) }, () => now, ...exposures);
    return { THREE, root, meshes, count, loaded, warned, tick: (t: number) => { now = t; } };
  }

  const uniformsOf = (material: unknown) => (material as { uniforms: Record<string, { value: never }> }).uniforms;

  it('draws a panel with its hard light, its fields as uniforms and its pictures as data', async () => {
    const { THREE, meshes, count, loaded } = await setup([panel()]);
    const material = meshes[0].material as unknown as InstanceType<typeof THREE.ShaderMaterial>;
    const u = uniformsOf(material);

    expect(count).toBe(1);
    expect(material).toBeInstanceOf(THREE.ShaderMaterial);
    // Front faces only, whatever the file says: the game draws nothing of a panel from behind it
    expect([material.name, material.side, material.transparent, material.depthWrite]).toEqual(['bridge-0', THREE.FrontSide, true, false]);
    expect((u['Color_Emissive'].value as InstanceType<typeof THREE.Vector3>).toArray()).toEqual([0, 0.38, 0.78]);
    expect((u['Pattern_Tile'].value as InstanceType<typeof THREE.Vector2>).toArray()).toEqual([2, 4]);
    expect(u['Global_Opacity'].value).toBe(1);
    // A field the file does not have is 0, never undefined in the shader
    expect(u['Density_Add'].value).toBe(0);
    expect(Object.keys(HARD_LIGHT_FIELDS).every(name => name in u)).toBeTrue();
    expect(u['hlExposure'].value).toBe(HARD_LIGHT_EXPOSURE);
    // Each picture in its bitmap tag's curve: the game samples the sRGB ones as linear light, the distortion as it is
    const spaces = ['hlPattern', 'hlCircuits', 'hlEnergy', 'hlUvd', 'hlEdgeNoise', 'hlBorder'].map(name => (u[name].value as InstanceType<typeof THREE.Texture>).colorSpace);
    expect(spaces).toEqual([THREE.SRGBColorSpace, THREE.SRGBColorSpace, THREE.SRGBColorSpace, THREE.NoColorSpace, THREE.SRGBColorSpace, THREE.SRGBColorSpace]);
    expect([...loaded].sort((a, b) => a - b)).toEqual([0, 1, 2, 3, 4, 5]);
  });

  it('reads each set through the attribute three.js names it, and asks for the ones past the first', async () => {
    const { meshes } = await setup([panel()]);
    const defines = (meshes[0].material as unknown as { defines: Record<string, string> }).defines;

    expect([defines['HL_UV0'], defines['HL_UV1'], defines['HL_SCALE']]).toEqual(['uv', 'uv1', 'uv2']);
    expect('USE_UV1' in defines && 'USE_UV2' in defines).toBeTrue();
  });

  it('adds the light beam to what is behind it, as much as its alpha says, through its own pictures', async () => {
    const { THREE, meshes, loaded } = await setup([beam()]);
    const material = meshes[0].material as unknown as InstanceType<typeof THREE.ShaderMaterial>;

    expect([material.blending, material.blendSrc, material.blendDst]).toEqual([THREE.CustomBlending, THREE.SrcAlphaFactor, THREE.OneFactor]);
    expect(uniformsOf(material)['diffuse_texture2_intensity'].value).toBe(100);
    expect(uniformsOf(material)['use_alpha_map_red'].value).toBe(1);
    expect(material.fragmentShader).toContain('fresnel_power');
    // Its first picture, mask and alpha picture are sRGB in the game; its second picture and its distortion are linear
    const spaces = ['hlDiffuse1', 'hlDiffuse2', 'hlMask', 'hlAlpha', 'hlUvd'].map(name => (uniformsOf(material)[name].value as InstanceType<typeof THREE.Texture>).colorSpace);
    expect(spaces).toEqual([THREE.SRGBColorSpace, THREE.NoColorSpace, THREE.SRGBColorSpace, THREE.SRGBColorSpace, THREE.NoColorSpace]);
    expect([...loaded].sort((a, b) => a - b)).toEqual([6, 7, 8, 9, 10]);
  });

  it('takes the camera\'s exposure in the beam\'s opacity too, whoever multiplies its color by it', async () => {
    const own = await setup([beam()]);
    expect(uniformsOf(own.meshes[0].material)['hlCamera'].value).toBe(HARD_LIGHT_EXPOSURE);

    // Through the game's display: the frame's end multiplies the color, the beam's opacity still takes the exposure here
    const { meshes } = await setup([panel(), beam()], { exposures: [1, 0.25] });
    const fragment = (meshes[1].material as unknown as { fragmentShader: string }).fragmentShader;
    expect(['hlExposure', 'hlCamera'].map((name): number => uniformsOf(meshes[1].material)[name].value)).toEqual([1, 0.25]);
    expect(fragment).toContain('* alpha_multiplier, 0.0, 1.0) * hlCamera);');
    // The hard light's own opacity does not
    expect('hlCamera' in uniformsOf(meshes[0].material)).toBeFalse();
  });

  it('reads the game\'s stand-in picture as the one gray it is, without its black corner, and any other picture whole', async () => {
    const definesOf = (material: unknown) => (material as { defines: Record<string, string> }).defines;
    const [first, , mask] = LIGHT_BEAM_SLOTS.map((_, i) => 6 + i);
    const { meshes } = await setup([panel(), beam()], { sides: { [first]: STAND_IN_SIDE, [mask]: STAND_IN_SIDE } });
    expect(definesOf(meshes[1].material)['HL_IN_DIFFUSE1(at)']).toBe('vec2( 0.25 )');
    expect(definesOf(meshes[1].material)['HL_IN_MASK(at)']).toBe('vec2( 0.25 )');
    expect(Object.keys(definesOf(meshes[0].material)).some(name => name.startsWith('HL_IN'))).toBeFalse();

    const whole = await setup([beam()]);
    expect(definesOf(whole.meshes[0].material)['HL_IN_DIFFUSE1(at)']).toBe('( at )');
    // The distortion's signed values, less a half
    expect((whole.meshes[0].material as unknown as { fragmentShader: string }).fragmentShader).toContain('.rg * 2.0 - 1.5;');
  });

  it('has the beams take the camera\'s exposure as it moves, and nothing else', async () => {
    const THREE = await import('three');
    const { meshes } = await setup([panel(), beam()], { exposures: [1, 0.5] });
    const exposed = { value: 0.5 };
    exposeLightBeams(new THREE.Group().add(...meshes), exposed);
    exposed.value = 0.75;
    expect(uniformsOf(meshes[1].material)['hlCamera'] === exposed).toBeTrue();
    expect('hlCamera' in uniformsOf(meshes[0].material)).toBeFalse();
  });

  describe('hardLightSort', () => {
    /** A thing at a place, its own x axis along the world's. */
    const at = (x: number, y: number, z: number) => ({ matrixWorld: { elements: [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1] } });
    const draw = (z: number, userData: Record<string, unknown> = {}, more: Partial<SortedDraw> = {}, x = 0): SortedDraw => ({
      groupOrder: 0, renderOrder: 0, id: 1, object: { ...at(x, 0, z), userData: {} }, material: { userData }, ...more,
    });
    // At the world's middle, looking down -z
    const sort = hardLightSort(at(0, 0, 0));
    const depths = (all: SortedDraw[]) => [...all].sort(sort).map(d => -d.object.matrixWorld.elements[14]);

    it('draws a panel\'s hard light before the glass pane inside it, whichever is nearer, and its beam by its own depth', async () => {
      const { meshes } = await setup([panel(), beam()]);
      const [light, glow] = meshes.map(m => (m.material as { userData: Record<string, unknown> }).userData);
      const pane = draw(-20);

      expect(light['sortOffset']).toBe(HARD_LIGHT_SORT_OFFSET);
      expect(depths([pane, draw(-19.92, light)])).toEqual([19.92, 20]);
      expect(depths([pane, draw(-20.08, light)])).toEqual([20.08, 20]);
      expect(depths([draw(-19.92, glow), pane])).toEqual([20, 19.92]);
      expect(depths([pane, draw(-20.08, glow)])).toEqual([20.08, 20]);
      // A pane as much farther as the offset, and more, is still drawn first
      expect(depths([draw(-20, light), draw(-21 - HARD_LIGHT_SORT_OFFSET)])).toEqual([21 + HARD_LIGHT_SORT_OFFSET, 20]);
    });

    it('keeps the farthest first for everything else, by the depth along the view', () => {
      // The one far to the side is the farther of the two, and the less deep
      expect(depths([draw(-5, {}, {}, 40), draw(-9)])).toEqual([9, 5]);
      expect(depths([draw(-20), draw(-60)])).toEqual([60, 20]);
    });

    it('takes an effect where it says it stands, not where its mesh does', () => {
      // Written in the court's axes on a mesh at the court's middle, 20 away; the effect is behind the pane at 45, or before it
      const effect = (place: number[]): SortedDraw => ({ ...draw(-20, {}, { id: 2 }), object: { ...at(0, 0, -20), userData: { sortPlace: place } } });
      expect([draw(-45), effect([0, 3, -100])].sort(sort).map(d => d.id)).toEqual([2, 1]);
      expect([effect([0, 3, -10]), draw(-45)].sort(sort).map(d => d.id)).toEqual([1, 2]);
    });

    it('lays each of a court\'s four beams over or under its pane as the game\'s own pictures of Sigma Stadium show it', async () => {
      const { THREE, meshes } = await setup([beam()]);
      const glow = (meshes[0].material as { userData: Record<string, unknown> }).userData;
      // Where the middles of the beams and the panes are, as the court's file has them (units: along the court, up, across it)
      const walls: Record<string, [number[], number[]]> = {
        near: [[15.1338, 53.00005, 0.00012], [15.1025, 53.02498, 0]], far: [[-15.1233, 52.99293, -0.00014], [-15.0875, 52.99998, 0]],
        left: [[0.00016, 53, -11.3662], [0, 53, -11.3725]], right: [[0.00016, 53, 11.3738], [0, 53, 11.3775]],
      };
      // The pictures' cameras: where they stand and what they look at, and the walls whose beam is over its pane, and under it
      const pictures: [string, number[], number[], string[], string[]][] = [
        ['5', [19.2, 61.42, -14.45], [12.44, 57.91, -8.22], ['near'], ['left']],
        ['8', [-14.68, 50.18, 0.02], [-5.17, 52.74, 0.19], [], ['right']],
        ['9', [-14.86, 50.82, 8.07], [-5.95, 53.34, 4.73], ['left'], ['right']],
        ['10', [0.06, 51.35, 11.13], [-0.07, 53.8, 1.6], ['near', 'far'], []],
        ['12', [14.05, 51.35, -0.04], [4.42, 53.35, 0.39], ['right'], ['left']],
        ['22', [29.21, 82.14, -21.03], [23.03, 75.97, -16.51], ['near', 'right'], ['left']],
      ];
      for (const [name, eye, target, over, under] of pictures) {
        const camera = new THREE.PerspectiveCamera();
        camera.position.set(...eye as [number, number, number]);
        camera.lookAt(...target as [number, number, number]);
        camera.updateMatrixWorld(true);
        const order = (wall: string) => {
          const [light, pane] = walls[wall].map(([x, y, z], i) => ({ ...draw(0, i ? {} : glow, { id: i }), object: { ...at(x, y, z), userData: i ? {} : meshes[0].userData } }));
          return [light, pane].sort(hardLightSort(camera)).map(d => d.id);
        };
        // The one drawn last is over the other
        for (const wall of over) expect(order(wall)).withContext(`picture ${name}, ${wall} wall`).toEqual([1, 0]);
        for (const wall of under) expect(order(wall)).withContext(`picture ${name}, ${wall} wall`).toEqual([0, 1]);
      }
    });

    it('keeps three.js\'s group and render orders first, and its order of two at one depth', () => {
      expect(depths([draw(-1, {}, { renderOrder: 1 }), draw(-9)])).toEqual([9, 1]);
      expect(depths([draw(-9, {}, { renderOrder: 1 }), draw(-1)])).toEqual([1, 9]);
      expect(depths([draw(-9, {}, { groupOrder: 1 }), draw(-1)])).toEqual([1, 9]);
      expect([draw(-4, {}, { id: 7 }), draw(-4, {}, { id: 3 })].sort(sort).map(d => d.id)).toEqual([3, 7]);
    });
  });

  it('moves the shared clock on as a panel is drawn', async () => {
    const { THREE, meshes, tick } = await setup([panel(), beam()]);
    const time = uniformsOf(meshes[0].material)['hlTime'];

    tick(42);
    // What three.js passes it is not read: no renderer is needed (CI's browser has no WebGL)
    meshes[1].onBeforeRender(null as never, new THREE.Scene(), new THREE.Camera(), meshes[1].geometry, meshes[1].material as never, null as never);

    expect(time.value).toBe(42);
    expect(uniformsOf(meshes[1].material)['hlTime']).toBe(time);
  });

  it('swaps a light bridge among a mesh\'s materials and leaves the rest, and the meshes without one, as they were', async () => {
    const THREE = await import('three');
    const lit = new THREE.MeshStandardMaterial({ name: 'bridge' });
    lit.userData['gltfExtensions'] = { [HARD_LIGHT_EXTENSION]: panel() };
    const plain = new THREE.MeshStandardMaterial({ name: 'base' });
    const mixed = new THREE.Mesh(new THREE.BufferGeometry(), [plain, lit]);
    const other = new THREE.Mesh(new THREE.BufferGeometry(), plain);
    const root = new THREE.Group().add(mixed, other);

    // The shader's clock is the page's by default
    const count = await applyHardLights(THREE, root, async () => new THREE.Texture(), { warn: () => undefined });

    const materials = mixed.material as unknown as InstanceType<typeof THREE.Material>[];
    expect(count).toBe(1);
    expect(materials[0]).toBe(plain);
    expect(materials[1]).toBeInstanceOf(THREE.ShaderMaterial);
    expect(other.material).toBe(plain);
    expect(other.onBeforeRender).toBe(THREE.Object3D.prototype.onBeforeRender);
    mixed.onBeforeRender(null as never, new THREE.Scene(), new THREE.Camera(), mixed.geometry, plain, null as never);
    expect(uniformsOf(materials[1])['hlTime'].value).toBeGreaterThan(0);
  });

  it('keeps the flat panels, and says so, when the pictures fail to load', async () => {
    const { THREE, meshes, count, warned } = await setup([panel()], { failing: true });

    expect(count).toBe(0);
    expect(meshes[0].material).toBeInstanceOf(THREE.MeshStandardMaterial);
    expect(warned).toHaveSize(1);
  });

  it('changes nothing in a model without light bridges', async () => {
    const { THREE, meshes, count, loaded } = await setup([null]);

    expect([count, loaded]).toEqual([0, []]);
    expect(meshes[0].material).toBeInstanceOf(THREE.MeshStandardMaterial);
  });

  // Draws with WebGL: both shaders are compiled, and the context is given back
  it('compiles both shaders, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { THREE, meshes } = await setup([panel(), beam()]);
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const scene = new THREE.Scene();
    for (const mesh of meshes) {
      const geometry = new THREE.BufferGeometry();
      for (const [name, size] of [['position', 3], ['normal', 3], ['uv', 2], ['uv1', 2], ['uv2', 2]] as const)
        geometry.setAttribute(name, new THREE.BufferAttribute(new Float32Array(size * 3), size));
      scene.add(new THREE.Mesh(geometry, mesh.material));
    }

    renderer.compile(scene, new THREE.PerspectiveCamera());
    renderer.forceContextLoss();
    renderer.dispose();

    expect(error).toBe('');
  });
});

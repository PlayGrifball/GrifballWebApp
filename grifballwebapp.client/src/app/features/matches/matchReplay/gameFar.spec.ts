import { FOG_PATCH, withGameFog } from './gameFog';
import { FAR_DEPTH, farMeshes, isFarPiece, keepFarMeshes, withFarDepth, withoutShadowMaps } from './gameFar';

describe('gameFar', () => {
  /** A court: a small box at the origin and a ring-sized one high above it, sharing a material. */
  async function court() {
    const THREE = await import('three');
    const material = new THREE.MeshStandardMaterial();
    const root = new THREE.Group();
    const near = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material);
    near.castShadow = near.receiveShadow = true;
    const ring = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material);
    ring.castShadow = ring.receiveShadow = true;
    ring.scale.set(600, 34000, 34000);
    ring.position.set(0, 14000, 0);
    root.add(near, ring);
    return { THREE, root, near, ring, material };
  }

  it('finds the meshes that reach beyond a distance of the origin, wherever their parents put them', async () => {
    const { THREE, root, near, ring } = await court();

    expect(farMeshes(THREE, root, 3000)).toEqual([ring]);
    // A near mesh under a parent that carries it away is far too
    const carried = new THREE.Group();
    carried.position.set(5000, 0, 0);
    root.add(carried);
    carried.add(near);
    expect(farMeshes(THREE, root, 3000)).toEqual([ring, near]);
    expect(farMeshes(THREE, root, 100000)).toEqual([]);
  });

  it('leaves a piece that only reaches past the distance (a cliff beside the court) among the near ones, its shadow kept', async () => {
    const { THREE, root, ring } = await court();
    const cliff = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshStandardMaterial());
    cliff.scale.setScalar(1000);
    cliff.position.set(2500, 0, 0);
    cliff.castShadow = true;
    root.add(cliff);

    expect(keepFarMeshes(THREE, root, 3000).meshes).toEqual([ring]);
    expect([cliff.castShadow, cliff.frustumCulled]).toEqual([true, true]);
  });

  it('leaves a far mesh drawn by its own shader (an effect) as it is', async () => {
    const { THREE, root, ring } = await court();
    const effect = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), new THREE.ShaderMaterial());
    effect.position.set(0, 9000, 0);
    root.add(effect);

    expect(farMeshes(THREE, root, 3000)).toEqual([ring]);
    expect(keepFarMeshes(THREE, root, 3000).meshes).toEqual([ring]);
    expect(effect.frustumCulled).toBeTrue();
  });

  it('puts the far depth last in a vertex shader\'s main, once', () => {
    const shader = 'void main() {\n  gl_Position = vec4(0.0);\n}';
    const patched = withFarDepth(shader);

    expect(patched).toBe(`uniform float farBias;\nvoid main() {\n  gl_Position = vec4(0.0);\n  ${FAR_DEPTH}\n}`);
    expect(withFarDepth(patched)).toBe(patched);
    expect(withFarDepth('no main here')).toBe('no main here');
  });

  it('gives a far mesh its own material with the far depth, and leaves the near mesh sharing the first', async () => {
    const { THREE, root, near, ring, material } = await court();
    const seen: string[] = [];
    material.onBeforeCompile = shader => { seen.push('court'); shader.vertexShader = shader.vertexShader.replace('vec4(0.0)', 'vec4(1.0)'); };
    material.customProgramCacheKey = () => 'court';
    // As the shadow cascades leave a material
    material.defines = { ...material.defines, USE_CSM: 1, CSM_CASCADES: 4 };
    // As a coating keeps what its shader reads
    const uniforms = {};
    Object.assign(material, { uniforms });

    const kept = keepFarMeshes(THREE, root, 3000, 0.5);

    expect(kept.meshes).toEqual([ring]);
    expect(kept.materials).toEqual([ring.material as InstanceType<typeof THREE.Material>]);
    // The copy keeps the defines put on the first (clone() alone would not), in an object of its own
    expect((ring.material as InstanceType<typeof THREE.MeshStandardMaterial>).defines).toEqual(material.defines);
    expect((ring.material as InstanceType<typeof THREE.MeshStandardMaterial>).defines).not.toBe(material.defines);
    expect((ring.material as unknown as { uniforms: object }).uniforms).toBe(uniforms);
    expect(near.material).toBe(material);
    const made = ring.material as InstanceType<typeof THREE.MeshStandardMaterial>;
    expect(made).not.toBe(material);
    expect(made.customProgramCacheKey()).toBe('court|far-depth');
    expect(material.customProgramCacheKey()).toBe('court');
    // The court's own change runs first, then the far depth
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: 'void main() {\n  gl_Position = vec4(0.0);\n}', fragmentShader: '#include <shadowmap_pars_fragment>\nvoid main() {}' };
    (made.onBeforeCompile as unknown as (shader: unknown, renderer: unknown) => void)(shader, null);
    expect(seen).toEqual(['court']);
    expect(shader.vertexShader).toContain('vec4(1.0)');
    expect(shader.vertexShader).toContain(FAR_DEPTH);
    expect(shader.uniforms['farBias']).toBe(kept.uniforms.farBias);
    expect(kept.uniforms.farBias.value).toBe(0.5);
    // Never culled, and out of the shadows
    expect(ring.frustumCulled).toBeFalse();
    expect([isFarPiece(ring), isFarPiece(new THREE.Mesh())]).toEqual([true, false]);
    expect(ring.castShadow).toBeFalse();
    expect(ring.receiveShadow).toBeFalse();
    expect(shader.fragmentShader).toBe(withoutShadowMaps('#include <shadowmap_pars_fragment>\nvoid main() {}'));
    expect(near.castShadow).toBeTrue();
  });

  it('has a far piece\'s shader look at no shadow map, by the very call three.js\'s own chunks make', async () => {
    const { ShaderChunk } = await import('three');
    const patched = withoutShadowMaps(ShaderChunk.meshphysical_frag), [, names] = /#define getShadow\((.*?)\) 1\.0/.exec(patched)!;

    // After the function itself, which the macro would else rename, and before what calls it
    expect(patched.indexOf('#define getShadow')).toBeGreaterThan(patched.indexOf('#include <shadowmap_pars_fragment>'));
    expect(patched.indexOf('#define getShadow')).toBeLessThan(patched.indexOf('#include <lights_fragment_begin>'));
    // As many as the function takes: a macro called with more or fewer does not compile
    const [, own] = /float getShadow\((.*?)\)/.exec(ShaderChunk.shadowmap_pars_fragment)!;
    expect(names.split(',')).toHaveSize(own.split(',').length);
    expect(withoutShadowMaps('void main() {}')).toBe('void main() {}');
  });

  it('is called before the fog: the fog then patches the copy like any other material, once, and keeps the far depth', async () => {
    const { THREE, root, ring, material } = await court();
    const kept = keepFarMeshes(THREE, root, 3000);
    const ready = new WeakSet<InstanceType<typeof THREE.Material>>();
    const fog = { gameFogExposure: { value: 1 } };

    withGameFog(root, fog, ready);
    // A scene that looks for new materials now and then finds none
    withGameFog(root, fog, ready);

    const made = ring.material as InstanceType<typeof THREE.MeshStandardMaterial>;
    expect(ready.has(made)).toBeTrue();
    const shader = {
      uniforms: {} as Record<string, { value: unknown }>,
      vertexShader: 'void main() {\n  #include <worldpos_vertex>\n}',
      fragmentShader: 'void main() {\n  #include <opaque_fragment>\n}',
    };
    (made.onBeforeCompile as unknown as (shader: unknown, renderer: unknown) => void)(shader, null);
    expect(shader.vertexShader.split(FAR_DEPTH)).toHaveSize(2);
    expect(shader.vertexShader.split('vGameFog = gameFog(')).toHaveSize(2);
    expect(shader.uniforms['farBias']).toBe(kept.uniforms.farBias);
    expect(shader.uniforms['gameFogExposure']).toBe(fog.gameFogExposure);
    // The far depth is still the last line of main
    expect(shader.vertexShader.trimEnd().endsWith(FAR_DEPTH + '\n}')).toBeTrue();
    // Its program cache key says what its shader has, in order: the first's key as it was when copied (not the fog
    // the first took since: that is the copy's own, named after the far depth)
    const plain = new THREE.MeshStandardMaterial().customProgramCacheKey();
    expect(made.customProgramCacheKey()).toBe(`${plain}|far-depth|${FOG_PATCH}`);
    expect(material.customProgramCacheKey()).toBe(`${plain}|${FOG_PATCH}`);
  });

  it('works the fog a far piece already has out by pixel, but a coated one\'s, whose shader has no room for its tables', async () => {
    for (const [name, byPixel] of [['court-ffffff-r34-m100-p5', true], ['court-ffffff-r73-m00-t6|coating:4', false]] as const) {
      const { THREE, root, near, ring, material } = await court();
      material.name = name;
      withGameFog(root, { gameFogExposure: { value: 1 } }, new WeakSet<InstanceType<typeof THREE.Material>>());
      keepFarMeshes(THREE, root, 3000);
      const shaderOf = (mesh: typeof ring) => {
        const shader = { uniforms: {}, vertexShader: 'void main() {\n  #include <worldpos_vertex>\n}', fragmentShader: 'void main() {\n  #include <opaque_fragment>\n}' };
        ((mesh.material as InstanceType<typeof THREE.Material>).onBeforeCompile as unknown as (shader: unknown, renderer: unknown) => void)(shader, null);
        return shader;
      };
      expect(shaderOf(ring).fragmentShader.includes('gameFog(vGameFogAt')).withContext(name).toBe(byPixel);
      expect(shaderOf(near).fragmentShader).withContext(name).not.toContain('gameFog(vGameFogAt');
    }
  });

  it('copies a shared material once, each of a mesh\'s several materials, and releases the copies', async () => {
    const { THREE, root, ring, material } = await court();
    const other = new THREE.MeshBasicMaterial();
    (ring as InstanceType<typeof THREE.Mesh>).material = [material, other];
    const second = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material);
    second.position.set(0, 20000, 0);
    root.add(second);

    const kept = keepFarMeshes(THREE, root, 3000);

    const made = ring.material as unknown as InstanceType<typeof THREE.Material>[];
    expect(made).toHaveSize(2);
    expect(made[0]).not.toBe(material);
    expect(made[1]).not.toBe(other);
    expect(second.material as unknown).toBe(made[0]);
    expect(kept.uniforms.farBias.value).toBeCloseTo(0.2, 9);
    const disposed: unknown[] = [];
    for (const copy of made) copy.addEventListener('dispose', () => disposed.push(copy));
    kept.dispose();
    expect(disposed).toHaveSize(2);
  });
});

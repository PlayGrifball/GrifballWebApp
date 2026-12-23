import { FAR_DEPTH, farMeshes, keepFarMeshes, withFarDepth } from './gameFar';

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

    const kept = keepFarMeshes(THREE, root, 3000, 0.5);

    expect(kept.meshes).toEqual([ring]);
    expect(near.material).toBe(material);
    const made = ring.material as InstanceType<typeof THREE.MeshStandardMaterial>;
    expect(made).not.toBe(material);
    expect(made.customProgramCacheKey()).toBe('court|far-depth');
    expect(material.customProgramCacheKey()).toBe('court');
    // The court's own change runs first, then the far depth
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: 'void main() {\n  gl_Position = vec4(0.0);\n}' };
    (made.onBeforeCompile as unknown as (shader: unknown, renderer: unknown) => void)(shader, null);
    expect(seen).toEqual(['court']);
    expect(shader.vertexShader).toContain('vec4(1.0)');
    expect(shader.vertexShader).toContain(FAR_DEPTH);
    expect(shader.uniforms['farBias']).toBe(kept.uniforms.farBias);
    expect(kept.uniforms.farBias.value).toBe(0.5);
    // Never culled, and out of the shadows
    expect(ring.frustumCulled).toBeFalse();
    expect(ring.castShadow).toBeFalse();
    expect(ring.receiveShadow).toBeFalse();
    expect(near.castShadow).toBeTrue();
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

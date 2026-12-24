import * as THREE from 'three';
import { DRAWN_AS, joinShader, programKeyOf } from './shaderPatch';

describe('shaderPatch', () => {
  type Shader = THREE.WebGLProgramParametersWithUniforms;
  const shaderOf = (material: THREE.Material) => {
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: '', fragmentShader: '' };
    material.onBeforeCompile(shader as unknown as Shader, null as never);
    return shader;
  };
  const fog = (shader: Shader) => { shader.uniforms['gameFogTransmittance'] = { value: null }; shader.vertexShader += 'fog;'; };
  const shade = (shader: Shader) => { shader.uniforms['gameAoMap'] = { value: null }; shader.vertexShader += 'shade;'; };

  it('joins a patch after the material\'s own shader, and asks for the material to be built again', () => {
    const material = new THREE.MeshStandardMaterial();
    const order: string[] = [];
    material.onBeforeCompile = () => { order.push('own'); };
    const version = material.version;

    joinShader(material, 'fog', shader => { order.push('fog'); fog(shader); });
    joinShader(material, 'shade', function (this: THREE.Material, shader) { order.push(this === material ? 'shade' : 'lost'); shade(shader); });

    const shader = shaderOf(material);
    expect(order).toEqual(['own', 'fog', 'shade']);
    expect(shader.vertexShader).toBe('fog;shade;');
    expect(Object.keys(shader.uniforms)).toEqual(['gameFogTransmittance', 'gameAoMap']);
    expect(material.version).toBe(version + 2);
  });

  it('joins nothing to a material that is drawn as another is: it has what joins that one', () => {
    const material = new THREE.MeshStandardMaterial(), key = material.customProgramCacheKey(), patch = jasmine.createSpy('patch');
    material.userData[DRAWN_AS] = true;

    joinShader(material, 'fog', patch);
    material.onBeforeCompile(null as never, null as never);

    expect(patch).not.toHaveBeenCalled();
    expect(material.customProgramCacheKey()).toBe(key);
  });

  it('names every patch in the program cache key, in order: only materials patched alike share a program', () => {
    const court = new THREE.MeshStandardMaterial(), spartan = new THREE.MeshStandardMaterial(), other = new THREE.MeshStandardMaterial();
    const plain = court.customProgramCacheKey();

    // The court's piece has the fog, then the shading; a Spartan's the shading alone: the same last patch
    joinShader(court, 'fog', fog);
    joinShader(court, 'shade', shade);
    joinShader(spartan, 'shade', shade);
    joinShader(other, 'fog', fog);
    joinShader(other, 'shade', shade);

    expect(court.customProgramCacheKey()).toBe(`${plain}|fog|shade`);
    expect(spartan.customProgramCacheKey()).toBe(`${plain}|shade`);
    // The shaders differ (the Spartan's has no fog sampler to give a texture unit), so must the keys
    expect(Object.keys(shaderOf(spartan).uniforms)).toEqual(['gameAoMap']);
    expect(spartan.customProgramCacheKey()).not.toBe(court.customProgramCacheKey());
    expect(other.customProgramCacheKey()).toBe(court.customProgramCacheKey());
    // The order is part of it: a patch may read what the one before wrote
    const turned = new THREE.MeshStandardMaterial();
    joinShader(turned, 'shade', shade);
    joinShader(turned, 'fog', fog);
    expect(turned.customProgramCacheKey()).not.toBe(court.customProgramCacheKey());
  });

  it('keeps a material\'s own key (a coating\'s) and its own shader\'s text in the key', () => {
    const coated = new THREE.MeshStandardMaterial(), written = new THREE.MeshStandardMaterial(), plain = new THREE.MeshStandardMaterial();
    coated.customProgramCacheKey = () => 'coating';
    written.onBeforeCompile = shader => { shader.vertexShader += 'written;'; };
    const text = written.onBeforeCompile.toString();

    for (const material of [coated, written, plain]) joinShader(material, 'fog', fog);

    expect(coated.customProgramCacheKey()).toBe('coating|fog');
    // three.js's default key is the text of the onBeforeCompile of the moment: the one before the patch stays in it
    expect(written.customProgramCacheKey()).toBe(`${text}|fog`);
    expect(written.customProgramCacheKey()).not.toBe(plain.customProgramCacheKey());
  });

  it('gives a material\'s key as it is now, whatever replaces its shader later', () => {
    const material = new THREE.MeshStandardMaterial();
    const now = material.customProgramCacheKey();
    const key = programKeyOf(material);

    material.onBeforeCompile = shader => { shader.vertexShader += 'later;'; };

    expect(material.customProgramCacheKey()).not.toBe(now);
    expect(key()).toBe(now);
    // A key of its own is asked each time (it may change with the material)
    let own = 'a';
    material.customProgramCacheKey = () => own;
    const kept = programKeyOf(material);
    own = 'b';
    expect(kept()).toBe('b');
  });
});

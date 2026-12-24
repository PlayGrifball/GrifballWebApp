import * as THREE from 'three';
import { GAME_NORMAL, NORMALS_PATCH, withGameNormals } from './gameNormals';

describe('gameNormals', () => {
  const compiled = (material: THREE.Material) => {
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };

  it('turns every lit piece\'s normals by its object\'s whole matrix, in the place of three.js\'s chunk', () => {
    const one = new THREE.MeshStandardMaterial(), two = new THREE.MeshStandardMaterial(), glass = new THREE.ShaderMaterial();
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), [one, glass]), new THREE.Mesh(new THREE.BufferGeometry(), two), new THREE.Mesh(new THREE.BufferGeometry(), one), new THREE.Object3D());
    const left = glass.onBeforeCompile;

    withGameNormals(root);

    for (const material of [one, two]) {
      const shader = compiled(material);
      expect(shader.vertexShader).toContain(GAME_NORMAL);
      expect(shader.vertexShader).not.toContain('#include <defaultnormal_vertex>');
      expect(shader.fragmentShader).toBe(THREE.ShaderLib.standard.fragmentShader);
      expect(material.customProgramCacheKey().split(NORMALS_PATCH)).withContext('patched once').toHaveSize(2);
    }
    expect(glass.onBeforeCompile).withContext('a material with a shader of its own').toBe(left);
  });

  it('names what three.js\'s own chunk hands on', () => {
    const handedOn = [...THREE.ShaderChunk.defaultnormal_vertex.matchAll(/vec3 (transformed\w+) =/g)].map(m => m[1]);

    expect(handedOn).toEqual(['transformedNormal', 'transformedTangent']);
    for (const name of handedOn) expect(GAME_NORMAL).toContain(`vec3 ${name} = gameTurn * object`);
    expect(GAME_NORMAL).withContext('an instance\'s own matrix').toContain('mat3( instanceMatrix )');
  });
});

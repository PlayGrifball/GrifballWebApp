import * as THREE from 'three';
import { meteredFragment } from './gameMeter';
import { covers, glowingPane, litPane, meterPanes } from './gameMeterPanes';
import { DRAWN_AS } from './shaderPatch';

describe('gameMeterPanes', () => {
  const metered = (fragment: string) => meteredFragment(fragment, THREE.ShaderChunk.lights_fragment_begin);
  const geometry = () => new THREE.BufferGeometry();
  const compiled = (material: THREE.Material, fragmentShader = THREE.ShaderLib.standard.fragmentShader) => {
    const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '', fragmentShader };
    material.onBeforeCompile(shader as never, null as never);
    return shader;
  };
  const twinsOf = (mesh: THREE.Object3D) => mesh.children.filter(child => child.name === 'meter-pane') as THREE.Mesh[];
  /** A hard light's material, as far as this reads it. */
  const hardLight = () => new THREE.ShaderMaterial({ transparent: true, uniforms: { hlExposure: { value: 1 } }, fragmentShader: 'void main() {\n  gl_FragColor = vec4(1.0, 0.0, 0.0, 0.5);\n}' });

  it('takes what lies over the picture by its opacity, not what adds to it or is solid', () => {
    expect(covers(THREE, new THREE.MeshStandardMaterial({ transparent: true }))).toBeTrue();
    expect(covers(THREE, new THREE.MeshStandardMaterial({ transparent: true, blending: THREE.CustomBlending, blendDst: THREE.OneMinusSrcAlphaFactor }))).toBeTrue();
    expect(covers(THREE, new THREE.MeshStandardMaterial({ transparent: true, blending: THREE.CustomBlending, blendDst: THREE.OneFactor }))).toBeFalse();
    expect(covers(THREE, new THREE.MeshStandardMaterial({ transparent: true, blending: THREE.AdditiveBlending }))).toBeFalse();
    expect(covers(THREE, new THREE.MeshStandardMaterial())).toBeFalse();
  });

  it('gives a pane\'s own light times its opacity: from the cubemap, with what it mirrors, and no color', () => {
    const lit = litPane(metered(`float gameKept( int a ) { return 1.0; }\n${THREE.ShaderLib.standard.fragmentShader}`)!);

    expect(lit).toContain('vec3 meterCube = getIBLIrradiance( geometryNormal );');
    expect(lit).toMatch(/float meterLight = dot\( meterCube, vec3\([^)]*\) \) \* meterOcclusion \* \( 1\.0 - meterF \) \+ gameMeterDirect;/);
    expect(lit).toMatch(/gl_FragColor = vec4\( 0\.0, 0\.0, 0\.0, diffuseColor\.a \* \( meterLight \* RECIPROCAL_PI \+ dot\( .*reflectedLight\.directSpecular \+ reflectedLight\.indirectSpecular, vec3\([^)]*\) \) \) \);/);
    expect(lit).not.toContain('gl_FragColor.a =');
    expect(glowingPane(hardLight().fragmentShader, 'vec3(1.0)')).toMatch(/vec4\(1\.0, 0\.0, 0\.0, 0\.5\);\s+gl_FragColor = vec4\( 0\.0, 0\.0, 0\.0, gl_FragColor\.a \* dot\( gl_FragColor\.rgb, vec3\(1\.0\) \) \);\n\}$/);
  });

  it('draws each pane once more for its light, sharing what changes, and hides it with its pane', () => {
    const exposure = { value: 0.5 }, scene = new THREE.Scene(), glass = new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.66 }), bridge = hardLight();
    glass.defines = { ...glass.defines, USE_CSM: 1 };
    const [pane, other, light] = [new THREE.Mesh(geometry(), glass), new THREE.Mesh(geometry(), glass), new THREE.Mesh(geometry(), bridge)];
    pane.renderOrder = 3;
    const wall = new THREE.Mesh(geometry(), new THREE.MeshStandardMaterial()), beam = new THREE.Mesh(geometry(), new THREE.ShaderMaterial({ transparent: true })), several = new THREE.Mesh(geometry(), [glass]);
    scene.add(pane, other, light, wall, beam, several);
    const panes = meterPanes(THREE, 'vec3(1.0)', metered, { gameMeterExposure: exposure });

    panes.join(scene);
    panes.join(scene);

    expect([pane, other, light, wall, beam, several].map(mesh => twinsOf(mesh).length)).toEqual([1, 1, 1, 0, 0, 0]);
    const [twin] = twinsOf(pane), material = twin.material as THREE.MeshStandardMaterial, glowing = twinsOf(light)[0].material as THREE.ShaderMaterial;
    expect(twinsOf(other)[0].material).withContext('one for a material').toBe(material);
    expect([twin.geometry, twin.renderOrder, material.opacity, material.depthWrite]).toEqual([pane.geometry, 3, 0.66, false]);
    for (const of of [material, glowing]) expect([of.blending, of.blendSrc, of.blendDst, of.blendSrcAlpha, of.blendDstAlpha]).toEqual([THREE.CustomBlending, THREE.ZeroFactor, THREE.OneFactor, THREE.OneFactor, THREE.OneFactor]);
    expect(material.userData[DRAWN_AS]).toBeTrue();
    // What was put on its pane's material, or its shaders would be made again when it is given that too
    expect(material.defines).toEqual({ STANDARD: '', USE_CSM: 1 });
    expect(material.defines).not.toBe(glass.defines);
    expect([glowing.uniforms, bridge.uniforms['hlExposure']]).toEqual([bridge.uniforms, { value: 1 }]);
    expect(glowing.uniforms).toBe(bridge.uniforms);
    const shader = compiled(material);
    expect(shader.fragmentShader).toContain('meterCube');
    expect(shader.uniforms['gameMeterExposure']).toBe(exposure);
    expect(compiled(material, 'void main() {}').fragmentShader).withContext('a shader it does not know').toBe('void main() {}');
    expect(material.customProgramCacheKey()).toBe(`${glass.customProgramCacheKey()}|meter-pane`);
    const hits: THREE.Intersection[] = [];
    twin.raycast(new THREE.Raycaster(), hits);
    expect(hits).toEqual([]);

    pane.layers.set(5);
    panes.follow();
    expect(twin.layers.mask).toBe(pane.layers.mask);

    const gone = spyOn(material, 'dispose');
    panes.dispose();
    expect([twinsOf(pane).length, twinsOf(light).length]).toEqual([0, 0]);
    expect(gone).toHaveBeenCalledTimes(1);
  });

  it('takes what joins a pane later, and its opacity\'s picture', () => {
    const scene = new THREE.Scene(), glass = new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.66 }), pane = new THREE.Mesh(geometry(), glass);
    scene.add(pane);
    const panes = meterPanes(THREE, 'vec3(1.0)', metered, {});
    panes.join(scene);
    const material = twinsOf(pane)[0].material as THREE.MeshStandardMaterial, before = material.version;

    glass.needsUpdate = true;
    panes.join(scene);
    expect([material.version, material.opacity, material.alphaMap]).toEqual([before + 1, 0.66, null]);

    glass.alphaMap = new THREE.Texture();
    glass.opacity = 1;
    glass.needsUpdate = true;
    panes.join(scene);
    panes.join(scene);
    expect([material.version, material.opacity, material.alphaMap]).toEqual([before + 2, 1, glass.alphaMap]);
    panes.dispose();
  });
});

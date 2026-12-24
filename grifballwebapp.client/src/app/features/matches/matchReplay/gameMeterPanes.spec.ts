import * as THREE from 'three';
import { meteredFragment } from './gameMeter';
import { covers, glowingPane, litPane, meterPanes, PANE_LAYER } from './gameMeterPanes';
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

  /** A renderer that keeps how it stood at each drawing. */
  const fakeRenderer = () => {
    const drawn: { target: unknown, layers: number, background: unknown, clears: boolean | undefined, shadows: boolean, seen: string[] }[] = [];
    let target: unknown = null;
    const renderer = {
      autoClear: false, shadowMap: { autoUpdate: true },
      setRenderTarget: (to: unknown) => { target = to; },
      render: (scene: THREE.Object3D, camera: THREE.Camera) => {
        const seen: string[] = [];
        scene.traverseVisible(part => { if ((part as THREE.Mesh).isMesh && part.layers.test(camera.layers)) seen.push(part.parent!.name); });
        drawn.push({ target, layers: camera.layers.mask, background: (scene as THREE.Scene).background, clears: renderer.autoClear, shadows: renderer.shadowMap.autoUpdate, seen });
      },
    };
    return { renderer, drawn };
  };
  const made = (depth: THREE.Texture | null = null, uniforms = {}) => {
    const { renderer, drawn } = fakeRenderer();
    return { renderer, drawn, panes: meterPanes(THREE, renderer, [8, 4], { luminance: 'vec3(1.0)', metered, uniforms, depth }) };
  };

  it('gives a pane\'s own light and its opacity: the sun\'s and the lamps\', nothing from all round', () => {
    const solid = metered(`float gameKept( int a ) { return 1.0; }\n${THREE.ShaderLib.standard.fragmentShader}`)!, lit = litPane(solid);

    expect(lit).toMatch(/gl_FragColor = vec4\( vec3\( gameMeterDirect \* RECIPROCAL_PI \+ dot\( reflectedLight\.directSpecular, vec3\([^)]*\) \) \) \* diffuseColor\.a, diffuseColor\.a \);\s+return;/);
    expect(lit).not.toContain('gl_FragColor.a =');
    expect(lit).not.toContain('meterHidden');
    expect(glowingPane(hardLight().fragmentShader, 'vec3(1.0)')).toMatch(/gl_FragColor = vec4\( vec3\( gl_FragColor\.a \* dot\( gl_FragColor\.rgb, vec3\(1\.0\) \) \), gl_FragColor\.a \);\n\}$/);
    // Behind a solid piece it has none
    for (const hidden of [litPane(solid, true), glowingPane(hardLight().fragmentShader, 'vec3(1.0)', true)]) expect(hidden).toContain('void main() {\n\tmeterHidden();');
  });

  it('draws the panes\' light alone into a picture of its own, and leaves scene, camera and renderer as they were', () => {
    const exposure = { value: 0.5 }, depth = new THREE.Texture(), scene = new THREE.Scene(), glass = new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.66 }), bridge = hardLight();
    const named = (name: string, material: THREE.Material | THREE.Material[]) => Object.assign(new THREE.Mesh(geometry(), material as THREE.Material), { name });
    const [pane, other, light] = [named('pane', glass), named('other', glass), named('light', bridge)], sun = new THREE.DirectionalLight();
    pane.renderOrder = 3;
    const wall = named('wall', new THREE.MeshStandardMaterial()), beam = named('beam', new THREE.ShaderMaterial({ transparent: true })), several = named('several', [glass]), plate = named('plate', new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.25 }));
    scene.add(pane, other, light, wall, beam, several, plate, sun);
    const sky = scene.background = new THREE.Color('blue'), camera = new THREE.PerspectiveCamera();
    const { panes, renderer, drawn } = made(depth, { gameMeterExposure: exposure });

    panes.join(scene);
    panes.join(scene);
    // Hidden from the camera
    other.layers.set(5);
    panes.draw(scene, camera);

    expect(drawn).toEqual([jasmine.objectContaining({ layers: 1 << PANE_LAYER, clears: true, shadows: false, seen: ['pane', 'light'] })]);
    expect((drawn[0].target as THREE.WebGLRenderTarget).texture).toBe(panes.texture);
    expect((drawn[0].background as THREE.Color).getHex()).toBe(0);
    expect([camera.layers.mask, scene.background, renderer.autoClear, renderer.shadowMap.autoUpdate]).toEqual([1, sky, false, true]);
    expect(sun.layers.isEnabled(PANE_LAYER)).withContext('the lights shine on them').toBeTrue();

    const [twin] = twinsOf(pane), material = twin.material as THREE.MeshStandardMaterial, glowing = twinsOf(light)[0].material as THREE.ShaderMaterial;
    expect(twinsOf(other)[0].material).withContext('one for a material').toBe(material);
    expect([twin.geometry, twin.renderOrder, material.opacity]).toEqual([pane.geometry, 3, 0.66]);
    for (const of of [material, glowing]) expect([of.blending, of.blendSrc, of.blendDst, of.blendSrcAlpha, of.depthTest, of.depthWrite]).toEqual([THREE.CustomBlending, THREE.OneFactor, THREE.OneMinusSrcAlphaFactor, null, false, false]);
    expect(material.userData[DRAWN_AS]).toBeTrue();
    // What moves it is shared, not copied
    expect(glowing.uniforms['hlExposure']).toBe(bridge.uniforms['hlExposure']);
    expect(Object.keys(bridge.uniforms)).toEqual(['hlExposure']);
    const shader = compiled(material);
    expect(shader.fragmentShader).toContain('gameMeterDirect * RECIPROCAL_PI');
    expect([shader.uniforms['gameMeterExposure'], shader.uniforms['gameMeterDepth'], glowing.uniforms['gameMeterDepth']]).toEqual([exposure, { value: depth }, { value: depth }]);
    expect(compiled(material, 'void main() {}').fragmentShader).withContext('a shader it does not know').toBe('void main() {}');
    expect(material.customProgramCacheKey()).toBe(`${glass.customProgramCacheKey()}|meter-pane`);
    const hits: THREE.Intersection[] = [];
    twin.raycast(new THREE.Raycaster(), hits);
    expect(hits).toEqual([]);

    const gone = spyOn(material, 'dispose');
    panes.dispose();
    expect([twinsOf(pane).length, twinsOf(light).length]).toEqual([0, 0]);
    expect(gone).toHaveBeenCalledTimes(1);
  });

  it('draws with a renderer that has no shadow maps, and puts the camera back when a drawing fails', () => {
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(), render = jasmine.createSpy('render').and.throwError('lost');
    const bare = { setRenderTarget: () => undefined, render };
    const panes = meterPanes(THREE, bare, [8, 4], { luminance: 'vec3(1.0)', metered, uniforms: {}, depth: null });

    panes.draw(scene, camera);
    expect(render).withContext('no pane, no drawing').not.toHaveBeenCalled();
    scene.add(new THREE.Mesh(geometry(), hardLight()));
    panes.join(scene);
    expect(() => panes.draw(scene, camera)).toThrowError('lost');
    expect([camera.layers.mask, scene.background]).toEqual([1, null]);
    panes.dispose();
  });

  it('takes what joins a pane later, and its opacity\'s picture', () => {
    const scene = new THREE.Scene(), glass = new THREE.MeshStandardMaterial({ transparent: true, opacity: 0.66 }), pane = new THREE.Mesh(geometry(), glass);
    scene.add(pane);
    const { panes } = made();
    glass.defines = { ...glass.defines, CSM_CASCADES: 4 };
    panes.join(scene);
    const material = twinsOf(pane)[0].material as THREE.MeshStandardMaterial, before = material.version;
    expect(material.defines).withContext('those it has already').toEqual(glass.defines);

    glass.defines = { ...glass.defines, USE_CSM: 1 };
    glass.needsUpdate = true;
    panes.join(scene);
    expect([material.version, material.opacity, material.alphaMap]).toEqual([before + 1, 0.66, null]);
    expect(material.defines).withContext('the sun\'s cascades').toEqual(glass.defines);

    glass.alphaMap = new THREE.Texture();
    glass.opacity = 1;
    glass.needsUpdate = true;
    panes.join(scene);
    panes.join(scene);
    expect([material.version, material.opacity, material.alphaMap]).toEqual([before + 2, 1, glass.alphaMap]);
    panes.dispose();
  });
});

import * as THREE from 'three';
import { BAKED_GLSL } from './gameBakedMirrors';
import { FACE_AT, FACE_GLSL, gameScreenMirrors, HALVED_FRAGMENT, HIGHEST, MIRRORED_LEVEL, RAY_FRAGMENT, SCREEN_MIRRORED_GLSL, SCREEN_MIRRORS, SPREAD_FRAGMENT } from './gameScreenMirrors';

describe('gameScreenMirrors', () => {
  /** The passes a frame draws, by name, with where they are drawn to. */
  const mirroring = (width = 801, height = 450) => {
    const last = new THREE.WebGLRenderTarget(width, height), camera = new THREE.PerspectiveCamera(50, width / height, 0.2, 500);
    const drawn: { name: string, target: unknown, layer: number | undefined }[] = [], target = {};
    const mirrors = gameScreenMirrors(THREE, last), materials = new Map<string, THREE.ShaderMaterial>();
    const screen = (material: THREE.Material, to: unknown, layer?: number) => {
      materials.set(material.name, material as THREE.ShaderMaterial);
      drawn.push({ name: material.name, target: to, layer });
    };
    const pass = { depth: new THREE.DepthTexture(1, 1), normals: new THREE.Texture(), width, height, camera, screen, target, layer: 2 };
    const frame = (more: Partial<typeof pass> = {}) => {
      drawn.length = 0;
      camera.updateMatrixWorld();
      mirrors.draw({ ...pass, ...more });
      return drawn.map(d => d.name);
    };
    return { last, camera, drawn, target, mirrors, materials, pass, frame };
  };

  it('has the level\'s settings, and trusts a ray as the game does', () => {
    expect(SCREEN_MIRRORS).toEqual({ near: 5, far: 15, fadeToCubemap: 0.2, border: 0.1, roughness: 0.5, blurByDistance: 0.6, thickness: 0.08 });
    expect(RAY_FRAGMENT).toContain('float far = 1.0 - smoothstep( 5.0, 15.0, length( P ) / 3.048 );');
    expect(RAY_FRAGMENT).toContain('float sure = far * far * 0.8 * clamp( 3.5 * ( 1.0 - clamp( 2.8 * nv * nv, 0.0, 1.0 ) ), 0.0, 1.0 );');
    expect(RAY_FRAGMENT).toContain('min( sure, min( inside.x, inside.y ) )');
    expect(RAY_FRAGMENT).toContain(MIRRORED_LEVEL);
    expect(HALVED_FRAGMENT).toContain('vec3( 50.0 )');
    expect(SPREAD_FRAGMENT).toContain('light.rgb * light.a');
  });

  it('puts the last frame\'s light in the cubemaps\' place in a baked map\'s materials, where the contact shading\'s picture is', () => {
    expect(BAKED_GLSL).toContain(SCREEN_MIRRORED_GLSL);
    expect(SCREEN_MIRRORED_GLSL).toContain('#ifdef GAME_AO');
    expect(SCREEN_MIRRORED_GLSL).toContain('max( gameScreen.a, 0.0 ) * ( 1.0 - smoothstep( 0.4, 0.5, roughness - 0.05 ) )');
  });

  it('mirrors nothing before there is a frame, nor of one of another size, and looks for the last frame\'s place from this one\'s camera', () => {
    const { last, camera, drawn, target, mirrors, materials, frame } = mirroring();

    expect(frame()).toEqual(['game-mirrors-none']);
    expect(drawn[0]).toEqual({ name: 'game-mirrors-none', target, layer: 2 });
    const was = new THREE.Matrix4().multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse);
    camera.position.set(3, 2, 1);
    expect(frame()).toEqual(['game-mirrors-halved', 'game-mirrors', 'game-mirrors-spread']);
    expect([(drawn[1].target as THREE.WebGLRenderTarget).width, (drawn[1].target as THREE.WebGLRenderTarget).height]).toEqual([401, 225]);
    expect(drawn[2]).toEqual({ name: 'game-mirrors-spread', target, layer: 2 });
    const uniforms = materials.get('game-mirrors')!.uniforms;
    expect(uniforms['toLast'].value.toArray()).toEqual(was.multiply(camera.matrixWorld).toArray());
    expect(uniforms['range'].value.toArray()).toEqual([0.2, 500]);
    expect(materials.get('game-mirrors-halved')!.uniforms['frame'].value).toBe(last.texture);

    // The canvas has another size now: the last frame has not yet
    expect(frame({ width: 640, height: 360 })).toEqual(['game-mirrors-none']);
    last.setSize(640, 360);
    expect(frame({ width: 640, height: 360 })).toEqual(['game-mirrors-halved', 'game-mirrors', 'game-mirrors-spread']);
    mirrors.dispose();
  });

  it('is not looked for from so high up that no floor could show any, and says so to the materials once', () => {
    const { camera, frame } = mirroring();
    expect(HIGHEST).toBeCloseTo(27.4, 1);
    frame();
    camera.position.y = HIGHEST - 0.1;
    expect(frame()).toHaveSize(3);
    camera.position.y = HIGHEST + 0.1;
    expect(frame()).toEqual(['game-mirrors-none']);
    expect(frame()).toEqual([]);
    // Another size is another picture to clear, and down again it is looked for
    expect(frame({ width: 640, height: 360 })).toEqual(['game-mirrors-none']);
    frame();
    camera.position.y = 2;
    expect(frame()).toHaveSize(3);
  });

  it('is looked up where the pixel\'s own normal sends the light: the piece\'s face kept before its normal map', () => {
    expect(THREE.ShaderLib.standard.fragmentShader).toContain(FACE_AT);
    expect(FACE_GLSL).toBe(FACE_AT + '\n\tgameFace = normal;');
    expect(SCREEN_MIRRORED_GLSL).toContain('reflect( reflect( - viewDir, normal ), gameFace )');
  });

  it('leaves a cubemap\'s face without', () => {
    const { drawn, target, mirrors, pass, frame } = mirroring();
    mirrors.leave(pass);
    expect(drawn).toEqual([{ name: 'game-mirrors-none', target, layer: 2 }]);
    // What the frames have cleared before does not stand for it
    expect(frame()).toEqual(['game-mirrors-none']);
    mirrors.leave(pass);
    expect(frame({ width: 802 })).toEqual(['game-mirrors-none']);
    mirrors.dispose();
  });
});

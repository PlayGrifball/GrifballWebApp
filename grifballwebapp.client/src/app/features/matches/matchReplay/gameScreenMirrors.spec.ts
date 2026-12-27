import * as THREE from 'three';
import { BAKED_GLSL } from './gameBakedMirrors';
import { gameScreenMirrors, HALVED_FRAGMENT, HIGHEST, MIRRORED_LEVEL, RAY_FRAGMENT, SCATTER, SCREEN_MIRRORED_GLSL, SCREEN_MIRRORS, SMEARED_FRAGMENT, SPREAD_FRAGMENT } from './gameScreenMirrors';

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
    expect(frame()).toEqual(['game-mirrors-halved', 'game-mirrors', 'game-mirrors-smeared', 'game-mirrors-spread']);
    expect([(drawn[1].target as THREE.WebGLRenderTarget).width, (drawn[1].target as THREE.WebGLRenderTarget).height]).toEqual([401, 225]);
    // The smear reads the rays' picture, and the whole picture the smear
    const reads = (name: string) => materials.get(name)!.uniforms['mirrored'].value;
    expect(reads('game-mirrors-smeared')).toBe((drawn[1].target as THREE.WebGLRenderTarget).texture);
    expect(reads('game-mirrors-spread')).toBe((drawn[2].target as THREE.WebGLRenderTarget).texture);
    expect(reads('game-mirrors-spread')).not.toBe(reads('game-mirrors-smeared'));
    expect((drawn[2].target as THREE.WebGLRenderTarget).width).toBe(401);
    expect(drawn[3]).toEqual({ name: 'game-mirrors-spread', target, layer: 2 });
    const uniforms = materials.get('game-mirrors')!.uniforms;
    expect(uniforms['toLast'].value.toArray()).toEqual(was.multiply(camera.matrixWorld).toArray());
    expect(uniforms['range'].value.toArray()).toEqual([0.2, 500]);
    expect(materials.get('game-mirrors-halved')!.uniforms['frame'].value).toBe(last.texture);

    // The canvas has another size now: the last frame has not yet
    expect(frame({ width: 640, height: 360 })).toEqual(['game-mirrors-none']);
    last.setSize(640, 360);
    expect(frame({ width: 640, height: 360 })).toEqual(['game-mirrors-halved', 'game-mirrors', 'game-mirrors-smeared', 'game-mirrors-spread']);
    mirrors.dispose();
  });

  it('mirrors a frame as it was taken, without what was drawn over it after, and the one after that whole', () => {
    const { last, drawn, mirrors, materials, frame, pass } = mirroring();
    frame();

    drawn.length = 0;
    mirrors.take(pass.screen);
    expect(drawn.map(d => d.name)).toEqual(['game-mirrors-halved']);
    expect([(drawn[0].target as THREE.WebGLRenderTarget).width, (drawn[0].target as THREE.WebGLRenderTarget).height]).toEqual([401, 225]);
    expect(materials.get('game-mirrors-halved')!.uniforms['frame'].value).toBe(last.texture);
    expect(frame()).toEqual(['game-mirrors', 'game-mirrors-smeared', 'game-mirrors-spread']);
    expect(frame()).toEqual(['game-mirrors-halved', 'game-mirrors', 'game-mirrors-smeared', 'game-mirrors-spread']);
  });

  it('is not looked for from so high up that no floor could show any, and says so to the materials once', () => {
    const { camera, frame } = mirroring();
    expect(HIGHEST).toBeCloseTo(27.4, 1);
    frame();
    camera.position.y = HIGHEST - 0.1;
    expect(frame()).toHaveSize(4);
    camera.position.y = HIGHEST + 0.1;
    expect(frame()).toEqual(['game-mirrors-none']);
    expect(frame()).toEqual([]);
    // Another size is another picture to clear, and down again it is looked for
    expect(frame({ width: 640, height: 360 })).toEqual(['game-mirrors-none']);
    frame();
    camera.position.y = 2;
    expect(frame()).toHaveSize(4);
  });

  it('smears what it found as the floor\'s normals throw it, the wider the farther the ray went, and only over the same face', () => {
    expect(SCATTER).toBeCloseTo(0.02, 9);
    // The ray's share of the way comes with its confidence, in one number
    expect(RAY_FRAGMENT).toContain('packed( min( sure, min( inside.x, inside.y ) ), share )');
    expect(SMEARED_FRAGMENT).toContain('vec2 deviation = 0.04 * share');
    expect(SMEARED_FRAGMENT).toContain('< 0.9 ) continue;');
    const packed = (sure: number, share: number) => Math.floor(sure * 64 + 0.5) + Math.min(share, 0.95);
    expect(RAY_FRAGMENT).toContain('return floor( sure * 64.0 + 0.5 ) + min( share, 0.95 );');
    // As a half float keeps it, at the most confidence there is: neither takes from the other
    const kept = THREE.DataUtils.fromHalfFloat(THREE.DataUtils.toHalfFloat(packed(0.8, 1))), whole = Math.floor(kept);
    expect(whole / 64).toBeCloseTo(0.8, 2);
    expect(kept - whole).toBeCloseTo(0.95, 1);
  });

  it('has something with each pass\'s material, for their shaders to be made before a frame draws with them', () => {
    const { mirrors, materials, frame } = mirroring();
    frame();
    const passes = frame();

    expect(passes).toHaveSize(4);
    expect(mirrors.looks.children.map(look => (look as THREE.Mesh).material as THREE.ShaderMaterial)).toEqual(passes.map(name => materials.get(name)!));
    mirrors.dispose();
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

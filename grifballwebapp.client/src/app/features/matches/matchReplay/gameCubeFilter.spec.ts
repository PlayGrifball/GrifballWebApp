import * as THREE from 'three';
import { CUBE_FILTER_FRAGMENT, CUBE_LEVEL_GLSL, CUBE_LEVELS, CUBE_SAMPLES, CUBE_SIZE, CUBE_SOLID_ANGLE, cubeFilter, filteredCubeInSteps, gameFilteredCube, levelRoughness } from './gameCubeFilter';

/** A renderer that draws nothing and tells what it was asked to: the target, face, level, viewport and, for the filter, the roughness. */
function recorder(fails = false) {
  const draws: { target: THREE.WebGLCubeRenderTarget, face: number, level: number, width: number, roughness: number | null, source: THREE.Texture | null, scene: THREE.Object3D, cleared: boolean }[] = [];
  let target: THREE.WebGLCubeRenderTarget | null = null, face = 0, level = 0;
  const renderer = {
    isWebGLRenderer: true, coordinateSystem: THREE.WebGLCoordinateSystem, autoClear: false, xr: { enabled: false },
    state: { buffers: { depth: { getReversed: () => false } } },
    getRenderTarget: () => target, getActiveCubeFace: () => face, getActiveMipmapLevel: () => level,
    setRenderTarget: (to: THREE.WebGLCubeRenderTarget | null, side = 0, mip = 0) => { target = to; face = side; level = mip; },
    render: (scene: THREE.Object3D) => {
      const material = (scene as THREE.Mesh).material as THREE.ShaderMaterial | undefined;
      const roughness = material?.uniforms?.['roughness']?.value as number | undefined;
      if (fails && roughness !== undefined) throw new Error('no cube targets');
      draws.push({ target: target!, face, level, width: target!.viewport.z, roughness: roughness ?? null, source: (material?.uniforms?.['source']?.value as THREE.Texture | undefined) ?? null, scene, cleared: renderer.autoClear });
    },
  };
  return { renderer, draws, use: renderer as unknown as THREE.WebGLRenderer };
}

describe('the game\'s cubemap filter', () => {
  it('has the game\'s levels: 128 pixels down to 4, blurred for roughness 0 to 1 in even steps', () => {
    expect(CUBE_SIZE >> (CUBE_LEVELS - 1)).toBe(4);
    expect(Array.from({ length: CUBE_LEVELS }, (_, level) => levelRoughness(level))).toEqual([0, 0.2, 0.4, 0.6, 0.8, 1]);
    // The texels of faces of 512 pixels, shared among the directions
    expect(CUBE_SOLID_ANGLE).toBeCloseTo(6 * 512 ** 2 / (CUBE_SAMPLES * Math.PI), 3);
  });

  it('weights each direction down by its brightness, and reads ten times the roughness', () => {
    expect(CUBE_FILTER_FRAGMENT).toContain('float weight = nl / ( 1.0 + dot( vec3( 0.2125, 0.7154, 0.0721 ), light ) );');
    expect(CUBE_FILTER_FRAGMENT).toContain('i < 32u;');
    expect(CUBE_LEVEL_GLSL).toBe('max( 10.0 * min( roughness, 0.99 ), 0.05 )');
  });

  it('draws the court into six faces from its place, then every level of the cubemap from them', () => {
    const { renderer, draws, use } = recorder();
    const scene = new THREE.Scene();

    const made = gameFilteredCube(THREE, use, scene, { position: [1, 2, 3], near: 0.2, far: 500 });

    const court = draws.slice(0, 6), filtered = draws.slice(6);
    expect(court.map(draw => [draw.scene, draw.face, draw.level, draw.cleared])).toEqual([0, 1, 2, 3, 4, 5].map(face => [scene, face, 0, true]));
    expect(court[0].target.width).toBe(CUBE_SIZE);
    expect(court[0].target.texture.generateMipmaps).toBeTrue();
    expect(filtered).toHaveSize(6 * CUBE_LEVELS);
    expect(filtered.filter(draw => draw.face === 0).map(draw => [draw.level, draw.width, draw.roughness])).toEqual([
      [0, 128, 0], [1, 64, 0.2], [2, 32, 0.4], [3, 16, 0.6], [4, 8, 0.8], [5, 4, 1],
    ]);
    expect(filtered.every(draw => draw.source === court[0].target.texture)).toBeTrue();
    expect(filtered[0].target.texture as THREE.Texture).toBe(made.texture);
    expect(made.texture.mipmaps).toHaveSize(CUBE_LEVELS);
    // The renderer is left as it was
    expect(renderer.autoClear).toBeFalse();
    expect(renderer.getRenderTarget()).toBeNull();

    const freed = spyOn(filtered[0].target, 'dispose').and.callThrough();
    made.dispose();
    expect(freed).toHaveBeenCalledTimes(1);
  });

  it('draws a face each time it is asked and then all levels, and frees what is half drawn', () => {
    const { draws, use } = recorder(), view = { position: [0, 0, 0], near: 0.1, far: 10 } as const, freed = spyOn(THREE.WebGLCubeRenderTarget.prototype, 'dispose').and.callThrough();
    const made = filteredCubeInSteps(THREE, use, new THREE.Scene(), view), counts: [boolean, number][] = [];
    expect(draws).toEqual([]);

    for (let step = 0; step < 8; step++) counts.push([made.step(), draws.length]);

    expect(counts).toEqual([[true, 1], [true, 2], [true, 3], [true, 4], [true, 5], [true, 6], [false, 6 + 6 * CUBE_LEVELS], [false, 6 + 6 * CUBE_LEVELS]]);
    // The picture it was blurred from goes with the last step, the cubemap when it is let go of
    expect(freed).toHaveBeenCalledTimes(1);
    made.dispose();
    expect(freed).toHaveBeenCalledTimes(2);

    const half = filteredCubeInSteps(THREE, use, new THREE.Scene(), view);
    half.step();
    half.dispose();
    expect(freed).toHaveBeenCalledTimes(4);
    expect(half.step()).toBeFalse();
  });

  it('has each face worked out for its own camera before it is drawn, whatever that draws into', () => {
    const { renderer, draws, use } = recorder();
    const scene = new THREE.Scene(), faces: [THREE.PerspectiveCamera, number][] = [], elsewhere = {} as THREE.WebGLCubeRenderTarget, automatic: boolean[] = [];
    const drawing = renderer.render;
    renderer.render = drawn => {
      if (drawn === scene) automatic.push(renderer.getRenderTarget()!.texture.mipmapsAutoUpdate);
      drawing(drawn);
    };

    gameFilteredCube(THREE, use, scene, {
      position: [1, 2, 3], near: 0.2, far: 500,
      beforeFace: (camera, side) => {
        faces.push([camera, side]);
        renderer.setRenderTarget(elsewhere);
      },
    }).dispose();

    expect(draws.slice(0, 6).map(draw => [draw.scene, draw.face, draw.target === elsewhere])).toEqual([0, 1, 2, 3, 4, 5].map(face => [scene, face, false]));
    expect(new Set(faces.map(([camera]) => camera)).size).toBe(6);
    expect(faces.every(([camera, side]) => side === CUBE_SIZE && camera.getWorldPosition(new THREE.Vector3()).equals(new THREE.Vector3(1, 2, 3)))).toBeTrue();
    // The levels are made once, from all six
    expect(automatic).toEqual([false, false, false, false, false, true]);
    expect(renderer.getRenderTarget()).toBeNull();
  });

  it('blurs any number of cubemaps with one filter, which is let go of apart', () => {
    const { draws, use } = recorder(), filter = cubeFilter(THREE), view = { position: [0, 0, 0], near: 0.1, far: 10 } as const, freed = [spyOn(filter.box.geometry, 'dispose'), spyOn(filter.box.material as THREE.Material, 'dispose')];

    const made = [1, 2].map(() => gameFilteredCube(THREE, use, new THREE.Scene(), view, filter));

    const filtered = draws.filter(draw => draw.roughness !== null);
    expect(filtered).toHaveSize(2 * 6 * CUBE_LEVELS);
    expect(filtered.every(draw => draw.scene === filter.box)).toBeTrue();
    expect(new Set(filtered.map(draw => draw.source)).size).toBe(2);
    // It holds on to neither
    expect(filter.uniforms['source'].value).toBeNull();
    expect(freed.map(free => free.calls.count())).toEqual([0, 0]);
    filter.dispose();
    expect(freed.map(free => free.calls.count())).toEqual([1, 1]);
    made.forEach(one => one.dispose());
  });

  it('gives back what it took when the cubemap cannot be drawn', () => {
    const { renderer, use } = recorder(true);
    const freed = spyOn(THREE.WebGLCubeRenderTarget.prototype, 'dispose').and.callThrough();

    expect(() => gameFilteredCube(THREE, use, new THREE.Scene(), { position: [0, 0, 0], near: 0.1, far: 10 })).toThrowError('no cube targets');

    expect(freed).toHaveBeenCalledTimes(2);
    expect(renderer.autoClear).toBeFalse();
  });
});

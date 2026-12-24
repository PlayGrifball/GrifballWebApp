import * as THREE from 'three';
import { canShareDepth, depthFirst, firstInDepth, overDepth, SharedDepthRenderer, startWithDepth, withSamePositions } from './gameDepthFirst';

describe('gameDepthFirst', () => {
  const VERTEX_TOP = 'clipping_planes_pars_vertex';
  let chunk: string;
  beforeEach(() => chunk = THREE.ShaderChunk[VERTEX_TOP]);
  afterEach(() => THREE.ShaderChunk[VERTEX_TOP] = chunk);

  const material = (settings: THREE.MeshStandardMaterialParameters = {}) => new THREE.MeshStandardMaterial({ side: THREE.DoubleSide, ...settings });
  const piece = (look: THREE.Material | THREE.Material[] = material()) => new THREE.Mesh(new THREE.BoxGeometry(), look);

  it('has every mesh shader give the same position to the bit, once', () => {
    expect(withSamePositions(THREE)).toBeTrue();
    expect(withSamePositions(THREE)).toBeTrue();

    expect(THREE.ShaderChunk[VERTEX_TOP].split('invariant gl_Position;')).toHaveSize(2);
    // The depth's own shader and the pieces' both have the chunk, outside their main()
    for (const shader of [THREE.ShaderLib.basic.vertexShader, THREE.ShaderLib.standard.vertexShader]) {
      expect(shader).toContain(`#include <${VERTEX_TOP}>`);
      expect(shader.indexOf(`#include <${VERTEX_TOP}>`)).toBeLessThan(shader.indexOf('void main()'));
    }
  });

  it('draws nothing first where three.js has no such chunk', () => {
    const chunks = { ...THREE.ShaderChunk } as Record<string, string>;
    delete chunks[VERTEX_TOP];
    const other = { ...THREE, ShaderChunk: chunks } as unknown as typeof THREE;

    expect(depthFirst(other, { render: () => undefined, autoClear: true }, new THREE.Group())).toBeNull();
  });

  it('takes the solid pieces drawn one by one, and leaves every kind whose depth is not theirs or not wanted', () => {
    const none = new Set<THREE.Object3D>();
    const first = (part: THREE.Object3D, left: ReadonlySet<THREE.Object3D> = none) => firstInDepth(part, left, THREE);
    const solid = piece();
    expect(first(solid)).toBeTrue();
    expect(first(solid, new Set([solid]))).toBeFalse();
    expect(first(new THREE.Group())).toBeFalse();
    expect(first(new THREE.InstancedMesh(new THREE.BoxGeometry(), material(), 2))).toBeFalse();
    expect(first(new THREE.SkinnedMesh(new THREE.BoxGeometry(), material()))).toBeFalse();
    expect(first(piece([material()]))).toBeFalse();
    expect(first(piece(new THREE.ShaderMaterial()))).toBeFalse();
    const unlike: THREE.MeshStandardMaterialParameters[] = [
      { transparent: true }, { alphaTest: 0.5 }, { alphaHash: true }, { alphaToCoverage: true }, { depthWrite: false }, { depthTest: false },
      { displacementMap: new THREE.Texture() }, { polygonOffset: true }, { side: THREE.FrontSide },
    ];
    for (const settings of unlike) expect(first(piece(material(settings)))).withContext(Object.keys(settings)[0]).toBeFalse();
    const morphed = piece();
    morphed.geometry.morphAttributes['position'] = [new THREE.Float32BufferAttribute([0, 0, 0], 3)];
    expect(first(morphed)).toBeFalse();
  });

  it('draws the depth into the cleared target, then the scene over it uncleared, and leaves all as it was', () => {
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(), solid = piece(), glass = piece(material({ transparent: true })), group = new THREE.Group();
    scene.add(group.add(solid), glass, new THREE.PointLight());
    const said: unknown[] = [];
    // What the camera sees, as gameFrameView lists it
    const seenOf = (...children: THREE.Object3D[]) => ({ children }) as THREE.Object3D;
    const renderer = {
      autoClear: true, shadowMap: { autoUpdate: true },
      render: (drawn: THREE.Object3D, eye: THREE.Camera) => {
        const over = (drawn as THREE.Scene).overrideMaterial;
        said.push({
          clears: renderer.autoClear, shadows: renderer.shadowMap.autoUpdate, colors: over ? over.colorWrite : true,
          seen: drawn === scene ? 'the scene' : [...drawn.children], as: eye.layers.mask,
        });
      },
    };
    const first = depthFirst(THREE, renderer, scene)!;
    expect([...first.pieces]).toEqual([solid]);

    first.draw(seenOf(solid, glass), camera, () => renderer.render(scene, camera));
    expect(said).toEqual([
      { clears: true, shadows: false, colors: false, seen: [solid], as: 1 },
      { clears: false, shadows: true, colors: true, seen: 'the scene', as: 1 },
    ]);
    expect([scene.overrideMaterial, renderer.autoClear, solid.parent]).toEqual([null, true, group]);
    // A piece out of the view has no depth drawn
    said.length = 0;
    first.draw(seenOf(glass), camera, () => undefined);
    expect((said[0] as { seen: unknown }).seen).toEqual([]);
    // A set of near pieces is taken when it is given: drawn after the others, by a material of its own, over their depth
    const rocks = new THREE.InstancedMesh(new THREE.BoxGeometry(), material(), 2), leaves = new THREE.InstancedMesh(new THREE.BoxGeometry(), material({ alphaTest: 0.5 }), 2);
    first.add(rocks);
    first.add(leaves);
    said.length = 0;
    first.draw(seenOf(rocks, solid, leaves), camera, () => undefined);
    expect((said as { seen: unknown, clears: boolean }[]).map(({ seen, clears }) => [seen, clears])).toEqual([[[solid], true], [[rocks], false]]);
    expect(renderer.autoClear).toBeTrue();
    // And so is a batch, by another
    const batch = new THREE.BatchedMesh(1, 3, 3, material());
    first.add(batch);
    said.length = 0;
    first.draw(seenOf(rocks, batch), camera, () => undefined);
    expect((said as { seen: unknown }[]).map(({ seen }) => seen)).toEqual([[], [rocks], [batch]]);
    first.remove(rocks);
    expect(first.pieces.has(rocks)).toBeFalse();
    expect(() => first.dispose()).not.toThrow();
    // What is hidden takes nothing from what is shown beside it
    const shown = piece();
    scene.add(shown);
    said.length = 0;
    depthFirst(THREE, renderer, scene)!.draw(seenOf(shown), camera, () => undefined);
    expect((said[0] as { seen: unknown }).seen).toEqual([shown]);
    // A renderer without shadow maps
    const bare = { autoClear: true, render: jasmine.createSpy('render') };
    depthFirst(THREE, bare, scene)!.draw(scene, camera, () => undefined);
    expect(bare.render).toHaveBeenCalledTimes(1);
  });

  it('starts a target with a depth drawn before, its old picture still there, and draws over that depth alone', () => {
    const said: string[] = [], target = { depthTexture: 'its depth' };
    const renderer: SharedDepthRenderer & { autoClear: boolean } = {
      autoClear: true, clear: (...what) => said.push(`clear ${what.join()}`),
      copyTextureToTexture: (from, to) => said.push(`${String(from)} to ${String(to)}`),
      setRenderTarget: next => said.push(next === target ? 'into it' : 'elsewhere'),
    };

    startWithDepth(renderer, 'the depth', target);
    expect(said).toEqual(['into it', 'the depth to its depth', 'into it']);
    said.length = 0;
    overDepth(renderer, () => { said.push(`frame, ${renderer.autoClear ? 'cleared' : 'kept'}`); });
    expect(said).toEqual(['clear true,false,false', 'frame, kept']);
    expect(() => overDepth(renderer, () => { throw new Error('lost'); })).toThrowError('lost');
    expect(renderer.autoClear).toBeTrue();
    expect([canShareDepth(renderer), canShareDepth({ ...renderer, clear: undefined }), canShareDepth(null)]).toEqual([true, false, false]);
  });
});

import * as THREE from 'three';
import { AO_AMBIENT, AO_FRAGMENT_TOP, AO_PATCH, AO_INTENSITY, AO_LAYERS, AO_LIGHTS, AO_POWER, AO_TUNABLES, AoRenderer, ARC_COSINE, GAME_UNIT, gameAo, joinLayers, layerPixels, occludedFragment, OCCLUSION, shares, solidPiece, stepOnScreen } from './gameAo';
import { FOG_PATCH, withGameFog } from './gameFog';
import { GAME_NORMAL } from './gameNormals';
import { applyGameRocks, ROCK_EXTENSION } from './gameRocks';
import { castMoving } from './gameShadowKeep';
import { joinShapes, shapeOf } from './gameWhole';

describe('gameAo', () => {
  const lit = '#include <lights_physical_pars_fragment>\nvoid main() {\n#include <lights_fragment_begin>\n#include <lights_fragment_end>\n#include <aomap_fragment>\n}';

  /** A renderer that keeps what was drawn into which target, as WebGL's would. */
  const fakeRenderer = () => {
    let current: unknown = null;
    const drawn: { name: string, target: unknown, override: unknown, hidden: boolean[], shadows: boolean | undefined }[] = [];
    const watched: THREE.Object3D[] = [];
    const renderer = {
      shadowMap: { autoUpdate: true },
      getRenderTarget: () => current,
      setRenderTarget: (target: unknown) => { current = target; },
      getDrawingBufferSize: (size: THREE.Vector2) => size.set(800, 450),
      clear: jasmine.createSpy('clear'),
      render: (scene: THREE.Object3D) => {
        drawn.push({
          name: scene.name, target: current, override: (scene as THREE.Scene).overrideMaterial,
          hidden: watched.map(part => part.layers.mask === 0), shadows: renderer.shadowMap.autoUpdate,
        });
      },
    };
    return { renderer: renderer as AoRenderer & typeof renderer, drawn, watched };
  };

  it('holds the level\'s settings and the game\'s tunables as the game has them', () => {
    expect(AO_INTENSITY).toBe(0.75);
    expect(AO_LIGHTS).toEqual({ sun: 0.3, spot: 0.5, omni: 0.98 });
    expect(AO_AMBIENT).toBe(1);
    expect(GAME_UNIT).toBeCloseTo(3.048, 9);
    expect([AO_TUNABLES.outerWorldRadius, AO_TUNABLES.innerWorldRadius, AO_TUNABLES.strideMultiplier, AO_TUNABLES.strideNoiseIntensity]).toEqual([0.177, 0, 0.03, 1]);
    expect(AO_TUNABLES.steps).toEqual([50, 100]);
    expect([AO_TUNABLES.maxStepWorldDistance, AO_TUNABLES.minStepWorldDistance, AO_TUNABLES.minRadiusWorldDistance, AO_TUNABLES.maxRadiusWorldDistance]).toEqual([400, 800, 4, 1000]);
    // A step on screen: step x multiplier x 2, the occlusion's picture being half the screen (then 2 / 400 of it for all that is near)
    expect(stepOnScreen(50)).toBeCloseTo(3, 9);
    // Three pictures, a half, a quarter and an eighth of the screen, each reaching twice as far as the last
    expect(AO_LAYERS).toBe(3);
    expect([0, 1, 2].map(layerPixels)).toEqual([2, 4, 8]);
    expect([0, 1, 2].map(layer => stepOnScreen(100, layer))).toEqual([6, 12, 24]);
    // Their product's power: 3 / layers x 0.75 x the 1.35 that goes with 2 slices of 2 steps
    expect(AO_POWER).toBeCloseTo(1.0125, 9);
  });

  it('takes the arc cosine as the game\'s polynomial does', () => {
    const arcCosine = (x: number) => {
      const a = Math.abs(x);
      const r = (ARC_COSINE[0] + ARC_COSINE[1] * a + ARC_COSINE[2] * a * a + ARC_COSINE[3] * a * a * a) * Math.sqrt(1 - a);
      return x >= 0 ? r : Math.PI - r;
    };
    for (const x of [-1, -0.7, -0.2, 0, 0.3, 0.9, 1]) expect(arcCosine(x)).toBeCloseTo(Math.acos(x), 3);
    for (const c of ARC_COSINE) expect(OCCLUSION).toContain(String(c));
  });

  it('works a slice out as the game\'s shader does: an open flat floor seen from above is fully seen', () => {
    // The shader's own sum for one slice, with the horizons as far down as they go
    const slice = (cosN: number, g: number, before: number, after: number, length: number) => {
      const h1 = g + Math.max(before - g, -Math.PI / 2), h2 = g + Math.min(after - g, Math.PI / 2);
      return (cosN + (h1 + h2) * Math.sin(g) - Math.cos(h1 - h2) * Math.cos(h1 + h2 - g)) * length;
    };
    expect((slice(1, 0, -Math.PI, Math.PI, 1) + slice(1, 0, -Math.PI, Math.PI, 1)) * 0.25).toBeCloseTo(1, 9);
    // A wall straight up on one side hides half of a slice's cosine-weighted arc
    expect(slice(1, 0, -Math.PI, 0, 1) * 0.5).toBeCloseTo(0.5, 9);
    expect(OCCLUSION).toContain('(cosN + (h1 + h2) * sin(g) - cos(h1 - h2) * cos(h1 + h2 - g)) * length_');
    expect(OCCLUSION).toContain('float h = (max(-1.0, c1) + 1.0) * w1 - 1.0;');
    expect(OCCLUSION).toContain('return h + (max(h, c2) - h) * w2;');
    expect(OCCLUSION).toContain('angle + HALF_PI');
    expect(OCCLUSION).toContain('* 0.25');
    // The coarser picture is multiplied by the finer one's own; over the screen, the whole to its power
    expect(joinLayers(false)).toContain('vec2 own = texture2D(fine, vUv).rg;');
    expect(joinLayers(false)).toContain('seen = own.r * sum / weight;');
    expect(joinLayers(false)).toContain('gl_FragColor = vec4(seen, own.g, 0.0, 1.0);');
    expect(joinLayers(true)).toContain('vec4(vec3(pow(max(seen, 0.0), power)), 1.0)');
    expect(joinLayers(true)).not.toContain('texture2D(fine');
  });

  it('gives each kind of light\'s diffuse its share and the sky\'s the whole, leaving three.js\'s light loops as they are', () => {
    const fragment = occludedFragment(lit)!;

    expect(fragment.startsWith(AO_FRAGMENT_TOP)).toBeTrue();
    // Before main(), after three.js's own definitions: each kind of light sets its share as its loop reads it
    const before = fragment.slice(0, fragment.indexOf('void main() {'));
    expect(before).toContain('#include <lights_physical_pars_fragment>');
    expect(before).toContain('#define getDirectionalLightInfo( light, lit ) getDirectionalLightInfo( light, lit ); gameAoLight = gameAoLights.x; gameAoHighlight = gameAoLights.x');
    expect(before).toContain('#define getSpotLightInfo( light, at, lit ) getSpotLightInfo( light, at, lit ); gameAoLight = gameAoLights.y; gameAoHighlight = 0.0');
    expect(before).toContain('#define getPointLightInfo( light, at, lit ) getPointLightInfo( light, at, lit ); gameAoLight = gameAoLights.z; gameAoHighlight = 0.0');
    // Each direct light: its diffuse by what is left of it (gameAoLeft), and the sun's highlight by the sun's share (a spot's and a
    // point's highlights stay whole), as one statement (an `if` before it still holds)
    expect(before).toContain('#undef RE_Direct\n#define RE_Direct( lit, at, normal, view, coat, surface, reflected ) { vec3 gameAoBefore = reflected.directDiffuse, gameAoShine = reflected.directSpecular; RE_Direct_Physical( lit, at, normal, view, coat, surface, reflected );');
    expect(before).toContain('reflected.directDiffuse = gameAoBefore + ( reflected.directDiffuse - gameAoBefore ) * gameAoLeft( gameAoLight, normal, lit.direction );');
    expect(before).toContain('reflected.directSpecular = gameAoShine + ( reflected.directSpecular - gameAoShine ) * gameAoLeft( gameAoHighlight, normal, lit.direction ); }');
    expect(AO_FRAGMENT_TOP).toContain('float gameAoHighlight = 0.0;');
    expect(fragment).toContain('void main() {\n\tgameAoSeen = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 0.0 ) ).r;\n\tgameAoScreen = gameAoSeen;\n\tgameProbeLight = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 1.0 ) );');
    // The loops themselves stay, for the cascades and any other patch to replace
    expect(fragment).toContain('#include <lights_fragment_begin>');
    // The sky's light after three.js's own baked occlusion: min(the material's, the screen's)
    expect(fragment).toContain('float gameAoBoth = min( gameAoSeen, gameAoOwn ) / gameAoOwn;');
    expect(fragment).toContain('reflectedLight.indirectDiffuse *= min( gameAoBoth, gameAoGrain / gameAoOwn );');
    // The mirrors take 0.8 of the screen's alone, none of a Forge block's own (which its shader puts in gameAoSeen: the define tells it to)
    expect(fragment).toContain('1.0 + 0.8 * ( gameAoScreen - 1.0 )');
    expect(AO_FRAGMENT_TOP).toContain('#define GAME_AO\n');
    expect(fragment.indexOf('#include <aomap_fragment>')).toBeLessThan(fragment.indexOf('gameAoBoth'));
  });

  it('takes a rock\'s grain from every light, the more the flatter it comes in, and nothing more from a surface without one', () => {
    expect(AO_FRAGMENT_TOP).toContain('float gameAoGrain = 1.0;');
    expect(AO_FRAGMENT_TOP).toContain('float left = gameAoGrain + share * ( min( gameAoSeen, gameAoGrain ) - gameAoGrain );');
    expect(AO_FRAGMENT_TOP).toContain('return left * clamp( 2.0 * gameAoGrain * gameAoGrain - 1.0 + clamp( dot( normal, toward ), 0.0, 1.0 ), 0.0, 1.0 );');
    // The shader's own sum
    const clamp = (value: number) => Math.min(Math.max(value, 0), 1);
    const left = (grain: number, seen: number, share: number, facing: number) =>
      (grain + share * (Math.min(seen, grain) - grain)) * clamp(2 * grain * grain - 1 + clamp(facing));
    // Without a grain it is 1 + share x (ao - 1), at any angle
    for (const facing of [0, 0.2, 1]) expect(left(1, 0.5, 0.3, facing)).toBeCloseTo(0.85, 9);
    // In a hollow the light from straight above loses the occlusion, and a flat one is gone
    expect(left(0.8, 1, 0.3, 1)).toBeCloseTo(0.8, 9);
    expect(left(0.8, 1, 0.3, 0.3)).toBeCloseTo(0.8 * 0.58, 9);
    expect(left(0.6, 1, 0.3, 0.2)).toBe(0);
  });

  it('names each of three.js\'s lighting models\' own direct light, and joins loops another patch has already written out', () => {
    expect(occludedFragment(THREE.ShaderLib.standard.fragmentShader)).toContain('RE_Direct_Physical( lit,');
    expect(occludedFragment(THREE.ShaderLib.phong.fragmentShader)).toContain('RE_Direct_BlinnPhong( lit,');
    expect(occludedFragment(THREE.ShaderLib.lambert.fragmentShader)).toContain('RE_Direct_Lambert( lit,');
    expect(occludedFragment(THREE.ShaderLib['toon'].fragmentShader)).toContain('RE_Direct_Toon( lit,');
    expect(shares('RE_Direct_Toon')).toContain('RE_Direct_Toon( lit, at, normal, view, coat, surface, reflected );');
    // The light loops written out in place of their include (the map's own ambient light does that)
    const written = THREE.ShaderLib.standard.fragmentShader.replace('#include <lights_fragment_begin>', THREE.ShaderChunk.lights_fragment_begin);
    expect(occludedFragment(written)).toContain('gameAoBoth');
    // What the macros rename is still what three.js's loops call
    for (const call of ['getDirectionalLightInfo( directionalLight, directLight );', 'getSpotLightInfo( spotLight, geometryPosition, directLight );',
      'getPointLightInfo( pointLight, geometryPosition, directLight );',
      'RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );']) {
      expect(THREE.ShaderChunk.lights_fragment_begin).toContain(call);
    }
  });

  it('leaves a shader without lights as it is, and one already joined', () => {
    expect(occludedFragment('void main() {\n#include <aomap_fragment>\n}')).toBeNull();
    expect(occludedFragment(THREE.ShaderLib.basic.fragmentShader)).toBeNull();
    expect(occludedFragment(occludedFragment(lit)!)).toBeNull();
  });

  it('takes as solid only what writes depth and lets nothing through', () => {
    const mesh = (material: THREE.Material | THREE.Material[]) => new THREE.Mesh(new THREE.BufferGeometry(), material);
    expect(solidPiece(mesh(new THREE.MeshStandardMaterial()))).toBeTrue();
    expect(solidPiece(mesh(new THREE.MeshStandardMaterial({ transparent: true })))).toBeFalse();
    expect(solidPiece(mesh(new THREE.MeshStandardMaterial({ alphaTest: 0.5 })))).toBeFalse();
    expect(solidPiece(mesh(new THREE.MeshStandardMaterial({ depthWrite: false })))).toBeFalse();
    expect(solidPiece(mesh(new THREE.ShaderMaterial()))).toBeFalse();
    expect(solidPiece(mesh([new THREE.MeshStandardMaterial(), new THREE.MeshStandardMaterial({ transparent: true })]))).toBeFalse();
    expect(solidPiece(new THREE.Group())).toBeFalse();
  });

  it('draws the solid pieces\' normals and depth, then the three pictures of the occlusion and their product, and leaves the scene as it was', () => {
    const { renderer, drawn, watched } = fakeRenderer();
    const scene = new THREE.Scene();
    const wall = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ side: THREE.DoubleSide }));
    const glass = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ transparent: true }));
    const sky = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.ShaderMaterial());
    glass.layers.set(3);
    scene.add(wall, glass, sky);
    watched.push(wall, glass, sky);
    const before = { isWebGLRenderTarget: true };
    renderer.setRenderTarget(before);
    const camera = new THREE.PerspectiveCamera(50, 16 / 9, 0.2, 500);
    const ao = gameAo(THREE, renderer);

    ao.draw(scene, camera);

    // Three pictures, two products, the whole; the last says that there are no light probes, in the second layer of what the materials read
    expect(drawn.map(d => d.name)).toEqual(['', ...Array<string>(7).fill('game-ao')]);
    expect(drawn[7].target).toBe(drawn[6].target);
    const sizes = drawn.map(d => d.target as THREE.WebGLRenderTarget).map(({ width, height }) => [width, height]);
    expect(sizes.slice(1, 7)).toEqual([[400, 225], [200, 113], [100, 57], [200, 113], [400, 225], [800, 450]]);
    // The pieces: every material the normals', the see-through ones unseen, the shadow maps not drawn for it
    expect(drawn[0].override).toEqual(jasmine.objectContaining({ isMeshNormalMaterial: true }));
    expect(drawn[0].hidden).toEqual([false, true, true]);
    expect(drawn[0].shadows).toBeFalse();
    expect(drawn[0].target).toEqual(jasmine.objectContaining({ isWebGLRenderTarget: true, width: 800, height: 450 }));
    expect(renderer.clear).toHaveBeenCalledTimes(1);
    // The pieces', the three pictures', the two products' and the one the materials read
    expect(new Set(drawn.map(d => d.target)).size).toBe(7);
    expect((drawn[6].target as THREE.WebGLRenderTarget).texture).toBe(ao.uniforms.gameAoMap.value as THREE.Texture);
    expect(ao.uniforms.gameAoTexel.value.toArray()).toEqual([1 / 800, 1 / 450]);
    expect(ao.uniforms.gameAoLights.value.toArray()).toEqual([0.3, 0.5, 0.98]);
    // As it was
    expect(scene.overrideMaterial).toBeNull();
    expect([wall.layers.mask, glass.layers.mask, sky.layers.mask]).toEqual([1, 8, 1]);
    expect(renderer.shadowMap.autoUpdate).toBeTrue();
    expect(renderer.getRenderTarget()).toBe(before);
    ao.dispose();
  });

  it('has what is mirrored on the screen worked out from its pictures for each frame, and none of it for a cubemap\'s face', () => {
    const { renderer, drawn } = fakeRenderer();
    const scene = new THREE.Scene(), ao = gameAo(THREE, renderer), camera = new THREE.PerspectiveCamera(50, 16 / 9, 0.2, 500);
    // Nothing to take before they are looked for
    ao.takeMirrored();
    const mirrors = { take: jasmine.createSpy('take', () => renderer.setRenderTarget({} as never)).and.callThrough(), draw: jasmine.createSpy('draw'), leave: jasmine.createSpy('leave'), looks: new THREE.Group(), dispose: jasmine.createSpy('dispose') };
    ao.mirror(mirrors);

    ao.draw(scene, camera);

    const read = drawn.find(d => (d.target as THREE.WebGLRenderTarget).texture === ao.uniforms.gameAoMap.value)!.target;
    const pieces = drawn[0].target as THREE.WebGLRenderTarget;
    expect(mirrors.draw).toHaveBeenCalledOnceWith(jasmine.objectContaining({ depth: pieces.depthTexture, normals: pieces.texture, width: 800, height: 450, camera, target: read, layer: 2 }));
    expect(mirrors.leave).not.toHaveBeenCalled();
    ao.draw(scene, camera, 128);
    expect(mirrors.draw).toHaveBeenCalledTimes(1);
    expect(mirrors.leave).toHaveBeenCalledOnceWith(jasmine.objectContaining({ width: 128, target: read, layer: 2 }));
    // A frame taken before more is drawn over it: what comes after is drawn where it would have been
    const canvas = renderer.getRenderTarget();
    ao.takeMirrored();
    expect(mirrors.take).toHaveBeenCalledTimes(1);
    expect(renderer.getRenderTarget()).toBe(canvas);
    ao.dispose();
    expect(mirrors.dispose).toHaveBeenCalledTimes(1);
  });

  it('works a picture of its own size out for another drawing than the canvas\'s, and the canvas\'s again after it', () => {
    const { renderer, drawn } = fakeRenderer();
    const scene = new THREE.Scene(), ao = gameAo(THREE, renderer), camera = new THREE.PerspectiveCamera(-90, 1, 0.2, 500);

    ao.draw(scene, camera, 128);
    expect((drawn[1].target as THREE.WebGLRenderTarget).width).toBe(64);
    expect(ao.uniforms.gameAoTexel.value.toArray()).toEqual([1 / 128, 1 / 128]);
    ao.draw(scene, camera);
    expect(ao.uniforms.gameAoTexel.value.toArray()).toEqual([1 / 800, 1 / 450]);
    expect(ao.lit()).toBeFalse();
    ao.dispose();
  });

  it('draws pieces of a kind together, each kind with a material of its own, over one cleared picture', () => {
    const { renderer, drawn } = fakeRenderer();
    const shown: string[] = [], own = renderer.render.bind(renderer);
    renderer.autoClear = true;
    renderer.render = ((drawing: THREE.Object3D) => {
      if (drawing.name === '') shown.push(`${drawing.children.map(part => part.name).join()} ${renderer.autoClear ? 'cleared' : 'kept'}`);
      own(drawing);
    }) as never;
    const scene = new THREE.Scene(), named = <T extends THREE.Object3D>(name: string, part: T): T => Object.assign(part, { name });
    const material = new THREE.MeshStandardMaterial({ side: THREE.DoubleSide });
    scene.add(named('rocks', new THREE.InstancedMesh(new THREE.BufferGeometry(), material, 2)), named('wall', new THREE.Mesh(new THREE.BufferGeometry(), material)),
      named('spartan', new THREE.SkinnedMesh(new THREE.BufferGeometry(), material)), named('floor', new THREE.Mesh(new THREE.BufferGeometry(), material)),
      named('batch', new THREE.BatchedMesh(1, 3, 3, material)));
    const ao = gameAo(THREE, renderer);

    ao.draw(scene, new THREE.PerspectiveCamera());

    expect(shown).toEqual(['wall,floor kept', 'rocks kept', 'spartan kept', 'batch kept']);
    expect(new Set(drawn.slice(0, 4).map(d => d.override)).size).toBe(4);
    expect(renderer.clear).toHaveBeenCalledTimes(1);
    expect(renderer.autoClear).toBeTrue();
    expect(scene.children).toHaveSize(5);
    ao.dispose();
  });

  it('draws rocks with their relief, all of one kind together, and every other piece with its own normals square to it', async () => {
    const { renderer, drawn } = fakeRenderer();
    const shown: string[] = [], own = renderer.render.bind(renderer);
    renderer.render = ((drawing: THREE.Object3D) => {
      if (drawing.name === '') shown.push(drawing.children.map(part => part.name).join());
      own(drawing);
    }) as never;
    const layer = { colors: [[0, 0, 0], [0, 0, 0], [0, 0, 0]], rough: [0, 1], strength: 1, second: false, scale: [1, 1], offset: [0, 0], bumpsScale: [1, 1], bumpsOffset: [0, 0] };
    const textures = { weights: 0, control0: 1, bumps0: 2, control1: 3, bumps1: 4, control2: 5, bumps2: 6 };
    const scene = new THREE.Scene(), geometry = new THREE.BufferGeometry(), standard = () => new THREE.MeshStandardMaterial({ normalMap: new THREE.Texture() });
    const kind = (picture: number) => Object.assign(standard(), { userData: { gltfExtensions: { [ROCK_EXTENSION]: { strength: 1, layers: [layer, layer, layer], textures: { ...textures, own: picture } } } } });
    const cliff = kind(7), stone = kind(8), piece = (name: string, material: THREE.Material) => Object.assign(new THREE.Mesh(geometry, material), { name });
    scene.add(piece('cliff', cliff), piece('wall', standard()), piece('stone', stone), piece('cliff 2', cliff));
    expect(await applyGameRocks(THREE, scene, () => Promise.resolve(new THREE.Texture()), { warn: () => undefined } as never)).toBe(2);
    const ao = gameAo(THREE, renderer);

    ao.draw(scene, new THREE.PerspectiveCamera());
    ao.draw(scene, new THREE.PerspectiveCamera());

    expect(shown).toEqual(['wall', 'cliff,cliff 2', 'stone', 'wall', 'cliff,cliff 2', 'stone']);
    const materials = drawn.filter(d => d.name === '').map(d => d.override as THREE.MeshNormalMaterial);
    expect(materials.slice(0, 3).map(material => material.normalMap)).toEqual([null, cliff.normalMap, stone.normalMap]);
    expect(materials.slice(3).every((material, i) => material === materials[i])).withContext('made once').toBeTrue();
    // Not leaned as the lit materials' are: the ribs of the floor's cyan lines, drawn out 35 times, lay dark
    expect(materials[0].customProgramCacheKey()).toBe(new THREE.MeshNormalMaterial().customProgramCacheKey());
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.normal.vertexShader, fragmentShader: THREE.ShaderLib.normal.fragmentShader };
    materials[1].onBeforeCompile(shader as never, null as never);
    expect(shader.vertexShader).withContext('a rock leans').toContain(GAME_NORMAL);
    const gone = materials.slice(0, 3).map(material => spyOn(material, 'dispose'));
    ao.dispose();
    for (const dispose of gone) expect(dispose).toHaveBeenCalledTimes(1);
  });

  it('joins each lit solid material once, after its own shader, and not the see-through ones', () => {
    const { renderer } = fakeRenderer();
    const scene = new THREE.Scene();
    const solid = new THREE.MeshStandardMaterial();
    const own = jasmine.createSpy('own');
    solid.onBeforeCompile = own;
    const glass = new THREE.MeshStandardMaterial({ transparent: true });
    const untouched = glass.onBeforeCompile;
    scene.add(new THREE.Mesh(new THREE.BufferGeometry(), solid), new THREE.Mesh(new THREE.BufferGeometry(), glass));
    const camera = new THREE.PerspectiveCamera();
    const ao = gameAo(THREE, renderer);

    ao.draw(scene, camera);
    const joined = solid.onBeforeCompile;
    ao.draw(scene, camera);

    expect(solid.onBeforeCompile).toBe(joined);
    expect(glass.onBeforeCompile).toBe(untouched);
    const shader = { uniforms: {}, vertexShader: '', fragmentShader: lit } as unknown as THREE.WebGLProgramParametersWithUniforms;
    solid.onBeforeCompile(shader, null as never);
    expect(own).toHaveBeenCalledTimes(1);
    expect(shader.fragmentShader).toContain('gameAoBoth');
    expect(shader.uniforms['gameAoMap']).toBe(ao.uniforms.gameAoMap);
    // A Spartan that comes later is joined when it is first seen
    const late = new THREE.MeshStandardMaterial();
    const lateOwn = late.onBeforeCompile;
    scene.add(new THREE.Mesh(new THREE.BufferGeometry(), late));
    ao.draw(scene, camera);
    expect(late.onBeforeCompile).not.toBe(lateOwn);
    ao.dispose();
  });

  it('draws a piece seen from its front alone so, and no shell seen from behind: their backs would leave a depth where nothing is seen', () => {
    const { renderer } = fakeRenderer(), scene = new THREE.Scene(), drawn: [string, unknown][] = [];
    renderer.render = ((drawing: THREE.Scene) => { if (drawing.name === '') drawn.push([drawing.children.map(part => part.name).join(), drawing.overrideMaterial?.side]); }) as never;
    for (const [name, side] of [['wall', THREE.DoubleSide], ['ring', THREE.FrontSide], ['outline', THREE.BackSide]] as const)
      scene.add(Object.assign(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ side })), { name }));
    const ao = gameAo(THREE, renderer);

    ao.draw(scene, new THREE.PerspectiveCamera());

    expect(drawn).toEqual([['wall', THREE.DoubleSide], ['ring', THREE.FrontSide]]);
    ao.dispose();
  });

  it('hands its depth on once every solid piece is in it', () => {
    const { renderer } = fakeRenderer(), scene = new THREE.Scene(), said: string[] = [];
    renderer.render = ((drawing: THREE.Scene) => { if (drawing.name === '') said.push(drawing.children.map(part => part.name).join()); }) as never;
    const [floor, ring] = ['floor', 'ring'].map(name => Object.assign(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ side: THREE.DoubleSide })), { name }));
    scene.add(ring, floor);
    const ao = gameAo(THREE, renderer), camera = new THREE.PerspectiveCamera();

    ao.draw(scene, camera, undefined, () => said.push('taken'));
    expect(said).toEqual(['ring,floor', 'taken']);
    // Its own again the next time
    said.length = 0;
    ao.draw(scene, camera);
    expect(said).toEqual(['ring,floor']);
    ao.dispose();
  });

  it('draws a Spartan\'s shape once in place of its parts, seen for that alone', () => {
    const { renderer } = fakeRenderer();
    const root = new THREE.Group(), bone = new THREE.Bone(), skeleton = new THREE.Skeleton([bone]);
    const parts = [1, 2].map(() => {
      const mesh = new THREE.SkinnedMesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
      mesh.geometry.setAttribute('skinIndex', new THREE.Uint8BufferAttribute(new Uint8Array(96), 4)).setAttribute('skinWeight', new THREE.Float32BufferAttribute(new Float32Array(96), 4));
      mesh.bind(skeleton);
      return mesh;
    });
    root.add(bone, ...parts);
    castMoving(root);
    joinShapes(THREE, root);
    const shape = shapeOf(parts[0])!, camera = new THREE.PerspectiveCamera(), drawn: unknown[] = [];
    renderer.render = ((drawing: THREE.Object3D) => { if (drawing.name === '' && drawing.children.length > 0) drawn.push([[...drawing.children], shape.layers.test(camera.layers)]); }) as never;
    const ao = gameAo(THREE, renderer);

    ao.draw(root, camera);
    ao.draw(root, camera);

    expect(drawn).toEqual([[[shape], true], [[shape], true]]);
    expect(shape.layers.test(camera.layers)).toBeFalse();
    ao.dispose();
  });

  it('joins all there is when asked, seen or not, so that its shaders can be made before it is drawn', () => {
    const { renderer, drawn } = fakeRenderer();
    const root = new THREE.Group(), solid = new THREE.MeshStandardMaterial(), glass = new THREE.MeshStandardMaterial({ transparent: true });
    const [own, untouched] = [solid.onBeforeCompile, glass.onBeforeCompile];
    root.visible = false;
    const water = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial()), still = water.material.onBeforeCompile;
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), solid), new THREE.Mesh(new THREE.BufferGeometry(), glass), water);
    const ao = gameAo(THREE, renderer);

    ao.join(root, new Set([water]));
    expect(water.material.onBeforeCompile).withContext('left out').toBe(still);

    expect(solid.onBeforeCompile).not.toBe(own);
    expect(glass.onBeforeCompile).toBe(untouched);
    expect(drawn).toEqual([]);
    // A piece that comes later with a material joined already: once is enough
    const once = solid.onBeforeCompile;
    root.add(new THREE.Mesh(new THREE.BufferGeometry(), solid));
    ao.join(root);
    expect(solid.onBeforeCompile).toBe(once);
    ao.dispose();
  });

  it('names itself in a joined material\'s program cache key: a piece joined before it has the fog keeps a program of its own', () => {
    // As in the scene: the court's pieces have the fog when they are first drawn; a Spartan that was there before the
    // court has not, until the scene's next look for new materials. Both are joined here when first seen, last of all
    const { renderer } = fakeRenderer();
    const scene = new THREE.Scene();
    const court = new THREE.MeshStandardMaterial(), spartan = new THREE.MeshStandardMaterial();
    const plain = spartan.customProgramCacheKey();
    const piece = new THREE.Mesh(new THREE.BufferGeometry(), court);
    scene.add(piece, new THREE.Mesh(new THREE.BufferGeometry(), spartan));
    withGameFog(piece, { gameFogTransmittance: { value: null }, gameFogScattering: { value: null } }, new WeakSet<THREE.Material>());
    const ao = gameAo(THREE, renderer);

    ao.draw(scene, new THREE.PerspectiveCamera());

    // The court's shader has the fog's tables (samplers) beside the occlusion's picture, the Spartan's only the picture
    const built = (material: THREE.Material) => {
      const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '#include <worldpos_vertex>', fragmentShader: lit };
      material.onBeforeCompile(shader as unknown as THREE.WebGLProgramParametersWithUniforms, null as never);
      return Object.keys(shader.uniforms);
    };
    expect(built(court)).toEqual(jasmine.arrayContaining(['gameFogTransmittance', 'gameFogScattering', 'gameAoMap']));
    expect(built(spartan)).not.toContain('gameFogTransmittance');
    expect(built(spartan)).toContain('gameAoMap');
    // three.js shares a program between materials with one key: these two must not have one
    expect(spartan.customProgramCacheKey()).toBe(`${plain}|${AO_PATCH}`);
    expect(court.customProgramCacheKey()).toBe(`${plain}|${FOG_PATCH}|${AO_PATCH}`);
    expect(court.customProgramCacheKey()).not.toBe(spartan.customProgramCacheKey());
    ao.dispose();
  });

  it('gives the shader the game\'s constants, in the scene\'s meters where they are lengths', () => {
    const { renderer } = fakeRenderer();
    const scene = new THREE.Scene();
    const ao = gameAo(THREE, renderer);
    const seen: Record<string, { value: unknown }>[] = [];
    renderer.render = ((drawn: THREE.Object3D) => {
      if (drawn.name === 'game-ao') seen.push(((drawn.children[0] as THREE.Mesh).material as THREE.ShaderMaterial).uniforms);
    }) as never;

    ao.draw(scene, new THREE.PerspectiveCamera());

    const occlusion = seen[0];
    expect((occlusion['falloff'].value as THREE.Vector2).x).toBeCloseTo(0.177, 9);
    expect((occlusion['falloff'].value as THREE.Vector2).y).toBeCloseTo(1 / 0.177, 9);
    expect((occlusion['limits'].value as THREE.Vector2).toArray()).toEqual([1 / 800, 1 / 400]);
    expect((occlusion['depths'].value as THREE.Vector2).toArray()).toEqual([4 * 3.048, 1000 * 3.048]);
    expect((occlusion['steps'].value as THREE.Vector2).x).toBeCloseTo(3, 9);
    expect((occlusion['steps'].value as THREE.Vector2).y).toBeCloseTo(6, 9);
    // Shares of the picture's width across and of its height up, whatever its shape
    expect(OCCLUSION).toContain('vec2 scale = vec2(2.0 * near');
    expect([occlusion['jitter'].value, occlusion['unit'].value]).toEqual([1, 3.048]);
    // The coarser pictures' steps, and what each product reads: the finer picture, and the coarser with all below it
    expect(seen.slice(0, 3).map(u => (u['steps'].value as THREE.Vector2).x)).toEqual([3, 6, 12]);
    expect(seen.slice(0, 3).map(u => (u['size'].value as THREE.Vector2).toArray())).toEqual([[400, 225], [200, 113], [100, 57]]);
    expect(seen.slice(3, 6).map(u => (u['coarseSize'].value as THREE.Vector2).x)).toEqual([100, 200, 400]);
    expect(seen[5]['power'].value).toBeCloseTo(1.0125, 9);
    ao.dispose();
  });

  it('lights the joined materials whole once it is freed', () => {
    const { renderer } = fakeRenderer();
    const ao = gameAo(THREE, renderer);
    const map = ao.uniforms.gameAoMap.value;

    ao.dispose();

    // No occlusion in the first layer, in the second that there are no light probes, in the third nothing mirrored
    const left = ao.uniforms.gameAoMap.value as THREE.DataArrayTexture;
    expect(left as unknown).not.toBe(map);
    expect(Array.from(left.image.data as unknown as Float32Array)).toEqual([1, 1, 1, 1, 0, 0, 0, -1, 0, 0, 0, 0]);
  });
});

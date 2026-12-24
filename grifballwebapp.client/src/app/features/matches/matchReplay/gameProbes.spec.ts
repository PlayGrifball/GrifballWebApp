import * as THREE from 'three';
import { gameAo } from './gameAo';
import { keepFarMeshes } from './gameFar';
import { borderOf, closeEnough, DEPTH_SIDE, gameProbes, gameProbeUniforms, GameLightProbes, LIGHT_SIDE, PASS_FRAGMENT, PIXEL_LIGHT, PROBES_GLSL, PROBES_PATCH, PROBES_SEEN, readGameLightProbes, SPREAD_FRAGMENT, unpackProbes, VERTEX_AT, VERTEX_LIGHT } from './gameProbes';

describe('gameProbes', () => {
  const count: [number, number, number] = [2, 3, 2], probes = 12;
  const light = (LIGHT_SIDE - 2) ** 2, depth = (DEPTH_SIDE - 2) ** 2;
  // The pictures as the file has them, plane by plane: every byte says whose it is
  const packed = () => {
    const bytes = new Uint8Array(probes * (light * 5 + depth * 2));
    for (let probe = 0; probe < probes; probe++) {
      for (let texel = 0; texel < light; texel++) {
        for (let plane = 0; plane < 4; plane++) bytes[(plane * probes + probe) * light + texel] = plane * 50 + probe;
        bytes[(4 * probes + probe) * light + texel] = texel;
      }
      for (let texel = 0; texel < depth; texel++) {
        bytes[probes * light * 5 + probe * depth + texel] = 51;
        bytes[probes * (light * 5 + depth) + probe * depth + texel] = 102;
      }
    }
    return bytes;
  };
  const deflated = async (bytes: Uint8Array<ArrayBuffer>) => {
    const packed = new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(new CompressionStream('deflate'))).arrayBuffer());
    return btoa(Array.from(packed, b => String.fromCharCode(b)).join(''));
  };
  const numbers = () => ({ min: [-200, -200, 0], max: [200, 200, 200], count: [...count], fade: [0.5, 0.5], farthest: 36.25, widest: 18, data: 'eA==' });
  const environment = { dws: { sky: { staticTint: [1, 0.947307, 0.806952], staticTintIntensity: 1 } }, mapLighting: { lightBounceIntensity: 0.5, fields: { 11: [3] } } };
  const probesOf = async (): Promise<GameLightProbes> => readGameLightProbes({ ...environment, lightProbes: { ...numbers(), data: await deflated(packed()) } })!;

  it('reads the probes of a court\'s file, its bounced light tinted as the level says and as strong as the map does', () => {
    const lightProbes = numbers();

    const read = readGameLightProbes({ ...environment, lightProbes })!;

    expect([read.min, read.max, read.count, read.fade]).toEqual([[-200, -200, 0], [200, 200, 200], [2, 3, 2], [0.5, 0.5]]);
    expect(read.data).toBe('eA==');
    read.tint.forEach((v, i) => expect(v).toBeCloseTo([0.5, 0.473654, 0.403476][i], 5));
    // The level's own strength where the map does not override it (bit 3); 1, and no tint, where nothing says
    expect(readGameLightProbes({ ...environment, lightProbes, mapLighting: { lightBounceIntensity: 0.5, fields: { 11: [0] } } })!.tint[0]).toBe(1);
    expect(readGameLightProbes({ lightProbes })!.tint).toEqual([1, 1, 1]);
  });

  it('reads none where the file has none, or not as they should be', () => {
    const bad = [undefined, { ...numbers(), min: [0, 0] }, { ...numbers(), max: [-300, 200, 200] }, { ...numbers(), count: [1, 3, 2] }, { ...numbers(), count: [2.5, 3, 2] },
      { ...numbers(), count: [2, 3, 4000] }, { ...numbers(), fade: [0.5] }, { ...numbers(), fade: [0, 0.5] }, { ...numbers(), farthest: '36' }, { ...numbers(), widest: Number.NaN }, { ...numbers(), data: undefined }];

    for (const lightProbes of bad) expect(readGameLightProbes({ ...environment, lightProbes })).toBeNull();
    expect(readGameLightProbes(null)).toBeNull();
  });

  it('repeats an octahedral picture\'s texels round its border: across an edge mirrored about its middle, a corner the far one', () => {
    expect(borderOf(3, 4, 8)).toEqual([3, 4]);
    expect(borderOf(0, 2, 8)).toEqual([1, 5]);
    expect(borderOf(7, 2, 8)).toEqual([6, 5]);
    expect(borderOf(2, 0, 8)).toEqual([5, 1]);
    expect(borderOf(5, 7, 8)).toEqual([2, 6]);
    expect([borderOf(0, 0, 8), borderOf(0, 7, 8), borderOf(7, 7, 8)]).toEqual([[6, 6], [6, 1], [1, 1]]);
  });

  it('lays the pictures out a slice for each height, a tile for each probe, its borders back', () => {
    const { lit, sky, far } = unpackProbes(packed(), count, 25.5, 25.5, v => v)!;

    // Probe 9 of 2 x 3 x 2: x 1, y 1, z 1
    const row = LIGHT_SIDE * 2, at = (r: number, c: number) => ((3 + 1) * LIGHT_SIDE + r) * row + LIGHT_SIDE + c;
    expect(lit[at(3, 3)]).toBe((9 | 59 << 8 | 109 << 16 | 159 << 24) >>> 0);
    expect(sky[at(1, 1)]).toBe(0);
    expect(sky[at(2, 3)]).toBe(8);
    // Over the upper edge: the first inner row, from the other end
    expect(sky[at(0, 1)]).toBe(5);
    expect(sky[at(0, 0)]).toBe(35);
    // The distance and its square: a mean of 5.1 and a spread of 10.2
    const deep = (((3 + 1) * DEPTH_SIDE + 5) * DEPTH_SIDE * 2 + DEPTH_SIDE + 5) * 2;
    expect(far[deep]).toBe(5);
    expect(far[deep + 1]).toBe(130);
    expect(unpackProbes(packed().slice(1), count, 25.5, 25.5, v => v)).toBeNull();
  });

  it('gives the shader three pictures and the box\'s numbers, and nothing for pictures of another length', async () => {
    const read = await probesOf();

    const uniforms = (await gameProbeUniforms(THREE, read, 152.4))!;

    const { gameProbeLit, gameProbeSky, gameProbeFar } = uniforms;
    expect([gameProbeLit, gameProbeSky, gameProbeFar].map(({ value: { image } }) => [image.width, image.height, image.depth])).toEqual([[16, 24, 2], [16, 24, 2], [32, 48, 2]]);
    expect([gameProbeLit.value.internalFormat, gameProbeSky.value.internalFormat, gameProbeFar.value.internalFormat]).toEqual(['R11F_G11F_B10F', 'R8', 'RG16F']);
    expect(THREE.DataUtils.fromHalfFloat((gameProbeFar.value.image.data as unknown as Uint16Array)[0])).toBeCloseTo(7.25, 2);
    expect([uniforms.gameProbeCount.value.toArray(), uniforms.gameProbeFade.value.toArray(), uniforms.gameProbeFloor.value]).toEqual([[2, 3, 2], [0.5, 0.5], 152.4]);
    expect(await gameProbeUniforms(THREE, { ...read, count: [2, 3, 3] }, 0)).toBeNull();
  });

  it('weighs the eight probes round a place as the game does', () => {
    // Half a spacing in from the box, the way to the camera four times in the distance's bias
    expect(PROBES_GLSL).toContain('vec3 at = ( P - gameProbeMin ) / spacing - 0.5, first = clamp( floor( at ), vec3( 0.0 ), gameProbeCount - 2.0 )');
    expect(PROBES_GLSL).toContain('vec3 toward = bias * ( 4.0 * eye / max( away, 0.0001 ) + n );');
    expect(PROBES_GLSL).toContain('k = facingIt * facingIt + 0.2;');
    expect(PROBES_GLSL).toContain('k *= max( 0.05, max( 0.0, chance * chance * chance - 0.07 ) * 1.0752688 );');
    expect(PROBES_GLSL).toContain('if ( k < 0.2 ) k = 25.0 * k * k * k;');
    // The rows run from +y to -y; the sky's visibility is kept as its square root
    expect(PROBES_GLSL).toContain('return vec2( 0.5 + 0.5 * at.x, 0.5 - 0.5 * at.y );');
    expect(PROBES_GLSL).toContain('sky * sky )');
    // The level's scalars: half the sky within 150 units; none of the probes from 400
    expect(PROBES_GLSL).toContain('float depth = mix( 0.5, 1.0, clamp( ( away - 150.0 ) / 1350.0, 0.0, 1.0 ) );');
    expect(PROBES_GLSL).toContain('float master = mix( 1.0, 0.0, clamp( ( away - 300.0 ) / 100.0, 0.0, 1.0 ) );');
    expect(PASS_FRAGMENT).toContain(PROBES_GLSL);
    expect(SPREAD_FRAGMENT).toContain('clamp( 1.0 - 10000.0 * other * other, 0.0, 1.0 ) * clamp( 1.0 - 2.0 * dot( turned, turned ), 0.0, 1.0 )');
  });

  it('carries the light between vertices no farther apart than the probes', () => {
    const sheet = new THREE.Mesh(new THREE.PlaneGeometry(600, 600));
    expect(closeEnough(THREE, sheet, 42)).toBeFalse();
    expect(closeEnough(THREE, new THREE.Mesh(new THREE.PlaneGeometry(600, 600, 40, 40)), 42)).toBeTrue();
    const small = new THREE.Mesh(new THREE.PlaneGeometry(1, 1));
    expect(closeEnough(THREE, small, 42)).toBeTrue();
    small.scale.setScalar(600);
    small.updateMatrixWorld();
    expect(closeEnough(THREE, small, 42)).toBeFalse();
    expect(closeEnough(THREE, new THREE.Mesh(new THREE.BufferGeometry()), 42)).toBeFalse();
  });

  it('lights a pane too wide for its corners at each pixel, and leaves other wide sheets', async () => {
    const uniforms = (await gameProbeUniforms(THREE, await probesOf(), 152.4))!, probes = gameProbes(THREE, uniforms);
    const pane = new THREE.MeshStandardMaterial({ transparent: true }), lake = new THREE.MeshStandardMaterial(), film = new THREE.MeshPhongMaterial({ transparent: true });
    const [lakeKey, filmKey] = [lake, film].map(material => material.customProgramCacheKey());

    for (const material of [pane, pane, lake, film]) probes.join(new THREE.Mesh(new THREE.PlaneGeometry(60000, 60000), material));

    expect(pane.customProgramCacheKey().split(`${PROBES_PATCH}-pane`)).withContext('once').toHaveSize(2);
    expect([lake, film].map(material => material.customProgramCacheKey())).toEqual([lakeKey, filmKey]);
    const built = (fragmentShader: string) => {
      const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '', fragmentShader };
      pane.onBeforeCompile(shader as never, null as never);
      return shader;
    };
    const shader = built(THREE.ShaderLib.standard.fragmentShader);
    expect(shader.fragmentShader).toContain(`void main() {\n\t${PIXEL_LIGHT}`);
    expect(shader.fragmentShader.indexOf(PROBES_GLSL)).toBeLessThan(shader.fragmentShader.indexOf(PIXEL_LIGHT));
    expect(shader.uniforms['gameProbeSky']).toBe(uniforms.gameProbeSky);
    expect(built('void main() {}').fragmentShader).withContext('a shader it does not know').toBe('void main() {}');
    probes.dispose();
  });

  it('joins every lit material of a piece that has more than one', async () => {
    const uniforms = (await gameProbeUniforms(THREE, await probesOf(), 152.4))!, probes = gameProbes(THREE, uniforms);
    const materials = [new THREE.MeshStandardMaterial(), new THREE.MeshPhongMaterial(), new THREE.MeshBasicMaterial()];
    const plain = materials.map(material => material.customProgramCacheKey());

    probes.join(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), materials));

    expect(materials.map(material => material.customProgramCacheKey())).toEqual([`${plain[0]}|${PROBES_PATCH}`, `${plain[1]}|${PROBES_PATCH}`, plain[2]]);
    probes.dispose();
  });

  it('lights a mountain past the far plane at its vertices: the pass cuts it off, and what is empty there has the whole sky\'s light', async () => {
    const uniforms = (await gameProbeUniforms(THREE, await probesOf(), 152.4))!, material = new THREE.MeshStandardMaterial();
    const renderer = { setRenderTarget: () => undefined, getRenderTarget: () => null, getDrawingBufferSize: (size: THREE.Vector2) => size.set(80, 45), render: (scene: THREE.Object3D) => { if (scene.name === '') listed.push(...scene.children); } };
    const listed: THREE.Object3D[] = [], root = new THREE.Group(), mountain = new THREE.Mesh(new THREE.PlaneGeometry(100, 100, 10, 10), material), wall = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), material);
    mountain.position.x = 2000;
    root.add(mountain, wall);
    keepFarMeshes(THREE, root, 1000);
    const ao = gameAo(THREE, renderer), far = mountain.material as THREE.Material;
    // Before the probes are there, and with them
    ao.draw(root, new THREE.PerspectiveCamera());
    ao.light(gameProbes(THREE, uniforms));
    ao.draw(root, new THREE.PerspectiveCamera());
    expect(new Set(listed)).withContext('the mountain is not in the pass').toEqual(new Set([wall]));

    const compiled = (of: THREE.Material) => {
      const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
      of.onBeforeCompile(shader as never, null as never);
      return shader;
    };
    expect(compiled(wall.material).fragmentShader).toContain(PROBES_SEEN);
    expect(compiled(wall.material).vertexShader).not.toContain(VERTEX_LIGHT);
    expect(compiled(far).fragmentShader).not.toContain(PROBES_SEEN);
    expect(compiled(far).fragmentShader).toContain('gameProbeLight = vGameProbes;');
    expect(compiled(far).vertexShader).toContain(VERTEX_LIGHT);
    ao.dispose();
  });

  it('draws at half the picture\'s size with the contact shading, then over the whole of its second layer; leaves take the light at their vertices', async () => {
    const drawn: { target: unknown, layer: number | undefined, material: THREE.Material | null }[] = [];
    let current: [unknown, number | undefined] = [null, undefined];
    const renderer = {
      setRenderTarget: (target: unknown, layer?: number) => { current = [target, layer]; },
      getRenderTarget: () => current[0],
      getDrawingBufferSize: (size: THREE.Vector2) => size.set(801, 450),
      render: (scene: THREE.Object3D) => drawn.push({ target: current[0], layer: current[1], material: scene.name === 'game-ao' ? (scene.children[0] as THREE.Mesh).material as THREE.Material : null }),
    };
    const scene = new THREE.Scene(), leaf = new THREE.MeshStandardMaterial({ alphaTest: 0.5 }), line = new THREE.LineBasicMaterial(), sign = new THREE.MeshBasicMaterial({ transparent: true });
    const lake = new THREE.MeshPhongMaterial({ transparent: true }), lakeKey = lake.customProgramCacheKey();
    scene.add(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), leaf), new THREE.Mesh(new THREE.PlaneGeometry(1, 1), sign), new THREE.Mesh(new THREE.PlaneGeometry(2000, 2000), lake), new THREE.Line(new THREE.BufferGeometry(), line));
    const uniforms = (await gameProbeUniforms(THREE, await probesOf(), 152.4))!, ao = gameAo(THREE, renderer), camera = new THREE.PerspectiveCamera();
    const plain = leaf.customProgramCacheKey(), signKey = sign.customProgramCacheKey();

    // Without probes the layer says so, once
    ao.draw(scene, camera);
    ao.draw(scene, camera);
    const layers = () => drawn.filter(d => d.target === drawn[6].target).map(d => d.layer);
    expect(layers()).toEqual([0, 1, 0]);
    expect(leaf.customProgramCacheKey()).toBe(plain);

    drawn.length = 0;
    ao.light(gameProbes(THREE, uniforms));
    ao.draw(scene, camera);
    ao.draw(scene, camera);

    // The pieces, the occlusion in six and over the screen, the light at half the size and over the screen
    expect(drawn).toHaveSize(18);
    const [small, whole] = [drawn[7], drawn[8]];
    expect([(small.target as THREE.WebGLRenderTarget).width, (small.target as THREE.WebGLRenderTarget).height]).toEqual([401, 225]);
    expect((small.material as THREE.ShaderMaterial).uniforms['gameProbeLit']).toBe(uniforms.gameProbeLit);
    expect([(whole.target as THREE.WebGLRenderTarget).texture, whole.layer]).toEqual([ao.uniforms.gameAoMap.value as THREE.Texture, 1]);
    expect(leaf.customProgramCacheKey()).toBe(`${plain}|${PROBES_PATCH}`);
    expect([sign.customProgramCacheKey(), lake.customProgramCacheKey()]).toEqual([signKey, lakeKey]);
    const built = (vertexShader: string, fragmentShader: string) => {
      const shader = { uniforms: {} as Record<string, unknown>, vertexShader, fragmentShader };
      leaf.onBeforeCompile(shader as unknown as THREE.WebGLProgramParametersWithUniforms, null as never);
      return shader;
    };
    const shader = built(THREE.ShaderLib.standard.vertexShader, THREE.ShaderLib.standard.fragmentShader);
    expect(shader.vertexShader).toContain(VERTEX_AT + VERTEX_LIGHT);
    expect(shader.fragmentShader).toContain('void main() {\n\tgameProbeLight = vGameProbes;');
    expect(shader.uniforms['gameProbeFar']).toBe(uniforms.gameProbeFar);
    expect(built('no place', 'void main() {').uniforms).toEqual({});
    const freed = spyOn(uniforms.gameProbeLit.value, 'dispose');
    ao.dispose();
    expect(freed).toHaveBeenCalledTimes(1);
  });
});

import * as THREE from 'three';
import { AMBIENT_FRAGMENT } from './gameAmbient';
import { FOG_COLOR, FOG_PATCH } from './gameFog';
import {
  CAUSTICS_FADE, gameWater, GameWaterSettings, packSpread, packWaves, Pixels, readGameWater, readPixels, spreadCopies, underWater, WATER_AT, WATER_FIELDS, WATER_FOG, WATER_PATCH, WATER_MIRROR_SEEN, WATER_SKY_SEEN, WATER_UNIT, waterColor, waterEdge, waterFragment,
  waterGlsl, waterLight, WaterRenderer, WaterValues, waterVista, waveBlend, waveStrength,
} from './gameWater';
import { joinShader } from './shaderPatch';

describe('gameWater', () => {
  /** The Forge water plane's own values (material -77141691), as the court's file carries them. */
  const lake: WaterValues = {
    flow_blend_period: [3], waterLayer1_scrolling: [0.25, 0], waterLayer2_scrolling: [0.21, 0], waterLayer1_normal_texture_transform: [0.15, 0.15, 0, 0],
    waterLayer2_normal_texture_transform: [0.15, 0.15, 0.5, 0.5], water_normalIntensity: [0.5], water_normal_scrolling_speed: [1],
    specular_normal_intensity_multiplier: [1], normalWarpIntensity: [1], normalIntensityNear: [1], normalIntensityFar: [0.25], normalIntensityStart: [0],
    normalIntensityEnd: [20], packed_noise_texture_transform: [0.06, 0.06, 0, 0], packed_noise_speed: [0.03, 0.03], water_roughness: [0.04],
    surface_energy_loss: [0.25], vista_fade_distance: [60, 150], vista_fallback_color: [0.191202, 0.270498, 0.262251], vistaWaterDepth: [0.5],
    water_fade_edge_reflection: [0.3], reflection_edge_fade_strength: [0.63], waterEdgeFadeNormal: [0.5], waterEdgeFadeSpec: [10],
    water_refraction_scale: [150], offscreen_refraction_correction_scale: [1], refraction_screen_edge_falloff: [3], refraction_center_falloff: [50],
    refraction_disocclude_distance: [20], surface_porosity: [0.56], caustics_texture_transform: [0.8, 0.8, 0, 0], caustics_color: [0.434154, 1, 0.597202],
    caustics_opacity: [0.5], caustics_speed: [0.1, 0.2], caustics_noise_offset_multiplier: [0.25], caustics_depth_falloff: [1],
    fog_color_top: [0.730461, 0.814847, 0.520996], fog_color_btm: [0.191202, 0.270498, 0.262251], fog_blend_scale: [1], fog_blend_bias: [0],
    fog_cloudiness: [0.4], fog_opacity: [0.4], fog_opacity_blend: [0.9], fog_top_down_modifier: [0], occlusion_opacity_mask: [1, 1], globalWaterDepth: [1],
  };
  const picture = 'data:image/png;base64,AAAA';
  const pictures = { normal1: picture, normal2: picture, noise: picture, caustics: picture };
  const environment = (surface: object = {}) => ({
    water: { unitMeters: 3.048, curves: { normal1: 'linear', normal2: 'linear', noise: 'srgb', caustics: 'linear' }, surfaces: [{ material: 'lake', values: lake, pictures, ...surface }] },
  });
  const settings = (): GameWaterSettings => readGameWater(environment())!;
  /** three.js's standard fragment shader's lines the water joins, fogged as a court's piece is. */
  const standard = `void main() {\n\t${WATER_AT.color}\n\t${WATER_AT.normal}\n\t${WATER_AT.diffuse}\n\t${WATER_AT.specular}\n\t#include <opaque_fragment>\n\t${FOG_COLOR}\n}`;

  it('reads a court\'s waters from its file, each with every field and picture of the shader', () => {
    const read = settings();
    expect(read.surfaces).toHaveSize(1);
    expect(read.surfaces[0].material).toBe('lake');
    expect(read.surfaces[0].values.fog_color_top).toEqual([0.730461, 0.814847, 0.520996]);
    // The noise picture's bitmap tag says sRGB (curve byte 5); the normals' and the caustics' linear (3)
    expect(read.curves).toEqual({ normal1: 'linear', normal2: 'linear', noise: 'srgb', caustics: 'linear' });
    expect(WATER_UNIT).toBeCloseTo(3.048, 9);
  });

  it('reads none from a file without water, in another unit, or whose water lacks a field, a picture or its material', () => {
    expect(readGameWater(null)).toBeNull();
    expect(readGameWater({})).toBeNull();
    expect(readGameWater({ water: { ...environment().water, unitMeters: 1 } })).toBeNull();
    expect(readGameWater({ water: { ...environment().water, surfaces: [null] } })).toBeNull();
    expect(readGameWater(environment({ material: '' }))).toBeNull();
    expect(readGameWater(environment({ values: { ...lake, fog_opacity: [] } }))).toBeNull();
    expect(readGameWater(environment({ values: { ...lake, caustics_color: [1, 'a', 0] } }))).toBeNull();
    expect(readGameWater(environment({ pictures: { ...pictures, caustics: 'https://elsewhere/c.png' } }))).toBeNull();
    for (const field of Object.keys(WATER_FIELDS)) expect(lake[field as keyof WaterValues]).toHaveSize(WATER_FIELDS[field as keyof WaterValues]);
  });

  it('shows what lies under the water at a third of its color at the shore, and tints it by the top fog color as it deepens', () => {
    const bed: [number, number, number] = [0.2, 0.2, 0.2], light: [number, number, number] = [1, 1, 1];
    // No depth: under x (1 - porosity 0.56) x (1 - energy loss 0.25)
    for (const c of waterColor(lake, bed, light, 0, 10, 1)) expect(c).toBeCloseTo(0.2 * 0.44 * 0.75, 9);
    // Half a unit down (1.5 m): the fog color is half way from the yellow-green top to the teal bottom
    const D = 0.5, k = (0.4 * D) ** 0.9, tint = 0.4 * 0.9 * D, under = 0.2 * 0.44;
    const half = waterColor(lake, bed, light, D, 10, 1);
    [0, 1, 2].forEach(c => {
      const fog = 0.5 * (lake.fog_color_top[c] + lake.fog_color_btm[c]) / 2;
      const clear = under * (1 + (fog - 1) * tint), cloudy = under + (fog - under) * k;
      expect(half[c]).toBeCloseTo((clear + (cloudy - clear) * 0.4) * 0.75, 9);
    });
    expect(half[1]).toBeGreaterThan(half[2]);
  });

  it('still shows the bed through deep water, under its lit bottom fog color: the court\'s shadow on the lake bed', () => {
    const light: [number, number, number] = [2, 2, 2];
    const lit = waterColor(lake, [0.3, 0.3, 0.3], light, 5, 30, 1), shaded = waterColor(lake, [0.1, 0.1, 0.1], light, 5, 30, 1);
    [0, 1, 2].forEach(c => {
      const fog = 0.5 * lake.fog_color_btm[c];
      // Opaque fog on the cloudy side (k = 1); the clear side lets 0.44 of the bed through, tinted 0.4 of the way to the fog color
      const through = 0.44 * (1 + (fog - 1) * 0.4) * 0.6 * 0.75;
      expect(lit[c]).toBeCloseTo(0.3 * through + fog * 2 * 0.4 * 0.75, 9);
      expect(lit[c] - shaded[c]).toBeCloseTo(0.2 * through, 9);
    });
    // The share of deep water that is its own lit color: 0.15 of fog_color_btm x the light (what the flat material shows)
    expect(waterColor(lake, [0, 0, 0], [1, 1, 1], 5, 30, 1)[0]).toBeCloseTo(0.15 * lake.fog_color_btm[0], 9);
  });

  it('adds the caustics to what is under the water, by the light, and less of them the deeper the water', () => {
    const plain = waterColor(lake, [0.2, 0.2, 0.2], [1, 1, 1], 1, 10, 1), lit = waterColor(lake, [0.2, 0.2, 0.2], [1, 1, 1], 1, 10, 1, 1);
    const clear = (c: number) => 1 + (0.5 * lake.fog_color_btm[c] - 1) * 0.4 * 0.9, k = 0.4 ** 0.9;
    [0, 1, 2].forEach(c => {
      // caustics_color x light x sum / (1 + 0.4 D) x 0.5 x saturate(D), on the share of the bed that shows
      const more = 0.2 * 0.44 * lake.caustics_color[c] / 1.4 * 0.5;
      expect(lit[c] - plain[c]).toBeCloseTo(more * (clear(c) * 0.6 + (1 - k) * 0.4) * 0.75, 9);
    });
    expect(lit[1] - plain[1]).toBeGreaterThan(lit[0] - plain[0]);
  });

  it('fades far water to its vista: no depth, the fallback color under it, the Fresnel term taken off', () => {
    expect(waterVista(lake, 60)).toBe(0);
    expect(waterVista(lake, 105)).toBeCloseTo(0.5, 9);
    expect(waterVista(lake, 400)).toBe(1);
    const far = waterColor(lake, [9, 9, 9], [1, 1, 1], 5, 200, 0.5);
    const fresnel = 0.04 + 0.96 * 0.5 ** 5;
    // Its depth is (1 - the global depth picture, white) x vistaWaterDepth = 0: what is under it alone, which is the fallback color x light
    [0, 1, 2].forEach(c => expect(far[c]).toBeCloseTo(lake.vista_fallback_color[c] * 0.44 * 0.75 * (1 - fresnel), 9));
    // At the very edge the Fresnel term is taken off by the edge fade alone
    expect(waterEdge(lake, 0)).toBeCloseTo(0.37, 9);
    expect(waterEdge(lake, 0.15)).toBeCloseTo(1 - 0.5 * 0.63, 9);
    expect(waterEdge(lake, 3)).toBe(1);
    expect(waterEdge({ ...lake, water_fade_edge_reflection: [0] }, 0)).toBe(1);
  });

  it('makes its waves as strong as the shader does: an eighth beyond 20 units, none at the very shore, cross-faded every 6.7 s', () => {
    expect(waveStrength(lake, 0, 5)).toBeCloseTo(0.5, 9);
    expect(waveStrength(lake, 10, 5)).toBeCloseTo(0.5 * 0.625, 9);
    expect(waveStrength(lake, 35, 5)).toBeCloseTo(0.125, 9);
    expect(waveStrength(lake, 35, 0.25)).toBeCloseTo(0.0625, 9);
    expect(waveStrength(lake, 35, 0)).toBe(0);
    expect(waveBlend(lake, 0)).toBe(1);
    expect(waveBlend(lake, 10 / 3)).toBeCloseTo(0, 9);
    expect(waveBlend(lake, 20 / 3)).toBeCloseTo(1, 9);
  });

  it('writes the shader with the water\'s own values in it, and the game\'s own sums', () => {
    const glsl = waterGlsl(lake, true);
    expect(glsl).toContain('vec3(0.730461, 0.814847, 0.520996)');
    expect(glsl).toContain('vec3(0.191202, 0.270498, 0.262251)');
    expect(glsl).toContain('vec3(0.434154, 1.0, 0.597202)');
    expect(glsl).toContain('abs(fract(gameWaterTime * 0.05 * 3.0) * 2.0 - 1.0)');
    expect(glsl).toContain('n = vec2(n.x * 2.0 - 1.0, 1.0 - n.y * 2.0);');
    expect(glsl).toContain('gameWaterNoiseAt.g * 0.02 * 1.0 - 1.0');
    // The refraction's shift: kept within the window's 0..1, then over the distance and the game's 1280 x 720
    expect(glsl).toContain('shift = clamp(shift, 0.0, 1.0) / ((gameWaterFirst + gameWaterFar) * vec2(1280.0, 720.0));');
    expect(glsl).toContain('vec3 cloudy = mix(refracted, fog * light, k);');
    expect(glsl).toContain('mix(clear, cloudy, 0.4) * 0.75');
    expect(glsl).toContain('* 0.44;');
    expect(glsl).toContain('gameWaterVista * (0.04 + 0.96 * pow(1.0 - facing, 5.0))');
    // The vista's depth: (1 - 1) x 0.5
    expect(glsl).toContain('mix(D, 0.0, gameWaterVista)');
    // The bed's own fog is taken off its picture only where the material is fogged
    expect(glsl).toContain('under = max(under - gameWaterBedFog * gameFogExposure, 0.0) / max(gameWaterBedThrough, vec3(0.02));');
    expect(glsl).toContain('vec3 gameFog(vec3 worldMeters');
    expect(waterGlsl(lake, false)).not.toContain('gameFog');
    expect(waterGlsl({ ...lake, water_fade_edge_reflection: [0] }, false)).toContain('gameWaterEdge = 1.0;');
  });

  it('joins three.js\'s standard shader: the light without a color, the waves\' normal, its own light, the highlights by the edge, the fog by pixel', () => {
    const fragment = waterFragment(standard, lake)!;
    expect(fragment).toContain('diffuseColor.rgb = mix( diffuseColor.rgb, vec3( 1.0 ), gameWaterShown );');
    expect(fragment).toContain('normal = normalize( ( viewMatrix * vec4( - gameWaterWave.y, gameWaterWave.z, - gameWaterWave.x, 0.0 ) ).xyz );');
    expect(fragment).toContain('totalDiffuse = gameWaterColor( totalDiffuse, normal, normalize( vViewPosition ) );');
    expect(fragment).toContain('reflectedLight.directSpecular * pow( gameWaterEdge, 10.0 ) + reflectedLight.indirectSpecular;');
    // Fogged once, at the water's own place, by pixel
    expect(fragment).toContain(WATER_FOG);
    expect(fragment).not.toContain(FOG_COLOR);
    expect(fragment.indexOf('uniform float gameWaterShown')).toBeLessThan(fragment.indexOf(WATER_AT.main));
    // Its own lines stay where they were, for what joins after
    for (const line of Object.values(WATER_AT)) expect(fragment).toContain(line);
  });

  it('takes the light as its own shader sums it where the court has the game\'s sky light: the sun\'s wrapped, the sky\'s by what the lake sees of it', () => {
    const court = `${AMBIENT_FRAGMENT}${standard}`;
    const made = waterFragment(court, lake)!;
    expect(made).toContain('gameWaterColor( reflectedLight.directDiffuse * gameWaterWrap( normal ) + gameWaterSky( normal ), normal');
    expect(made.indexOf('vec3 gameWaterSky(')).toBeLessThan(made.indexOf(WATER_AT.main));
    // (n.l + 0.25) / 1.25 in place of the solid pieces' n.l (1 - roughness / 3)
    expect(waterLight(lake)).toContain('(facing + 0.25) / 1.25 / max(facing * 0.986666667, 0.05)');
    // The probes' share of the sky, without the solid pieces' reach and their scalar by distance
    expect(waterLight(lake)).toContain(`${WATER_SKY_SEEN} * (s.z`);
    expect(waterLight(lake)).not.toContain('gameSkyReach');
    // What the lake mirrors of a map's own cubemap takes the same share, set before the lights: no pass has it for the lake
    const seen = `gameProbeLight = vec4( 0.0, 0.0, 0.0, ${WATER_MIRROR_SEEN.toFixed(1)} );`;
    expect(made.indexOf('#ifdef GAME_BAKED_MIRRORS')).toBeGreaterThan(made.indexOf(WATER_AT.normal));
    expect(made).toContain(seen);
    expect(made.indexOf(seen)).toBeLessThan(made.indexOf(WATER_AT.diffuse));
    // Without the game's sky light it is this scene's own diffuse light
    expect(waterFragment(standard, lake)).toContain('gameWaterColor( totalDiffuse, normal');
  });

  it('takes the sun\'s shadow of what lies under it, not its own: one shadow on the lake, not two', () => {
    const lights = 'getShadow( map, vDirectionalShadowCoord[ i ] );\nfloat linearDepth = (vViewPosition.z) / (shadowFar - cameraNear);';
    // The step that lights it, still an include, or written out already (the game's sky light does that)
    const shader = (step: string) => standard.replace(WATER_AT.diffuse, `${step}\n\t${WATER_AT.diffuse}`);
    for (const step of ['#include <lights_fragment_begin>', lights]) {
      const made = waterFragment(shader(step), lake, lights)!;
      expect(made).not.toContain('#include <lights_fragment_begin>');
      expect(made).toContain('getShadow( map, gameWaterShadowAt[ i ] );');
      expect(made).toContain('float linearDepth = (gameWaterShadowDepth) / (shadowFar - cameraNear);');
      expect(made).not.toContain('vDirectionalShadowCoord');
      // Looked up before the lights: first for the water's own place, then, with a depth to read, for the bed's
      const [own, bed, lit] = ['gameWaterShadowed( - vViewPosition );', 'gameWaterSurface( - vViewPosition );', 'getShadow( map'].map(line => made.indexOf(line));
      expect(own).toBeGreaterThan(0);
      expect(bed).toBeGreaterThan(own);
      expect(lit).toBeGreaterThan(bed);
    }
    expect(waterGlsl(lake, false)).toContain('gameWaterShadowed(under);');
    expect(waterGlsl(lake, false)).toContain('gameWaterShadowAt[i] = directionalShadowMatrix[i] * world;');
    // Without the step's text three.js's own stays
    expect(waterFragment(shader('#include <lights_fragment_begin>'), lake)).toContain('#include <lights_fragment_begin>');
  });

  it('leaves a shader that is not the standard one, or is the water\'s already, as it is', () => {
    expect(waterFragment('void main() {}', lake)).toBeNull();
    expect(waterFragment(standard.replace(WATER_AT.diffuse, ''), lake)).toBeNull();
    expect(waterFragment(waterFragment(standard, lake)!, lake)).toBeNull();
    // Not fogged: no fog of its own to put right, none to take off the bed
    const plain = waterFragment(standard.replace(FOG_COLOR, ''), lake)!;
    expect(plain).not.toContain('gameFog');
  });

  it('counts as under the water every piece that is not see-through: a cut-out and the sky too', () => {
    const piece = (material: THREE.Material | THREE.Material[]) => new THREE.Mesh(new THREE.BufferGeometry(), material);
    expect(underWater(piece(new THREE.MeshStandardMaterial()))).toBeTrue();
    expect(underWater(piece(new THREE.MeshStandardMaterial({ alphaTest: 0.4 })))).toBeTrue();
    expect(underWater(piece(new THREE.MeshStandardMaterial({ transparent: true })))).toBeFalse();
    // The sky, its stars and its band: drawn over everything there is, so only ever before the court
    expect(underWater(piece(new THREE.ShaderMaterial({ depthTest: false, depthWrite: false })))).toBeTrue();
    expect(underWater(piece([new THREE.MeshStandardMaterial(), new THREE.MeshStandardMaterial({ transparent: true })]))).toBeFalse();
    expect(underWater(new THREE.Group())).toBeFalse();
  });

  const still = async (): Promise<Pixels> => ({ data: new Uint8ClampedArray(4), width: 1, height: 1 });
  /** A court: the sky (drawn over whatever is there), a rock, a glass wall, a cut-out bush and the lake; and a renderer that keeps what each drawing saw. */
  const court = () => {
    const scene = new THREE.Scene(), model = new THREE.Group();
    const named = (name: string, material: THREE.Material) => {
      const mesh = new THREE.Mesh(new THREE.BufferGeometry(), material);
      mesh.name = name;
      model.add(mesh);
      return mesh;
    };
    const water = new THREE.MeshStandardMaterial({ name: 'lake' });
    const parts = {
      sky: named('sky', new THREE.ShaderMaterial({ depthTest: false, depthWrite: false })),
      rock: named('rock', new THREE.MeshStandardMaterial()), glass: named('glass', new THREE.MeshStandardMaterial({ transparent: true })),
      bush: named('bush', new THREE.MeshStandardMaterial({ alphaTest: 0.4 })), lake: named('lake', water),
    };
    scene.add(model);
    const drawn: { shown: string[], clearing: boolean, shadows: boolean | undefined, seen: number, color: unknown, depth: unknown, background: unknown }[] = [];
    let uniforms: Record<string, { value: unknown }> = {};
    const renderer = {
      autoClear: true, shadowMap: { autoUpdate: true },
      render: (rendered: THREE.Object3D) => {
        drawn.push({
          shown: Object.values(parts).filter(part => part.layers.mask !== 0).map(part => part.name), clearing: renderer.autoClear,
          shadows: renderer.shadowMap.autoUpdate, seen: uniforms['gameWaterSeen'].value as number, color: uniforms['gameWaterScene'].value, depth: uniforms['gameWaterDepth'].value,
          background: (rendered as THREE.Scene).background,
        });
      },
    };
    const read = async (url: string, size?: { width: number, height: number }): Promise<Pixels> => {
      const { width, height } = size ?? { width: 2, height: 1 };
      return { data: Uint8ClampedArray.from({ length: 4 * width * height }, (_, i) => 10 * Number(url.at(-1)) + (i % 4)), width, height };
    };
    const four = { normal1: 'data:image/png;base64,1', normal2: 'data:image/png;base64,2', noise: 'data:image/png;base64,3', caustics: 'data:image/png;base64,4' };
    const bumps = new THREE.Texture();
    water.normalMap = bumps;
    let clock = 5000;
    const made = gameWater(THREE, renderer as WaterRenderer, model, readGameWater(environment({ pictures: four }))!, read, () => clock)!;
    uniforms = made.uniforms as unknown as Record<string, { value: unknown }>;
    const shader = { uniforms: {} as Record<string, { value: unknown }>, vertexShader: '', fragmentShader: standard };
    water.onBeforeCompile(shader as never, null as never);
    const pictured = () => ['gameWaterWaves', 'gameWaterSpread'].map(name => shader.uniforms[name].value as THREE.DataTexture);
    return { scene, model, parts, water, renderer, drawn, bumps, shader, pictured, made, tick: (ms: number) => { clock += ms; } };
  };

  it('finds the water by its material\'s name and gives it the shader and its pictures, packed in two', async () => {
    const { water, shader, pictured, made, parts } = court();
    expect([...made.waters]).toEqual([parts.lake]);
    expect(water.customProgramCacheKey()).toContain(`${WATER_PATCH}:0`);
    expect(shader.fragmentShader).toContain('gameWaterColor( totalDiffuse');
    expect(shader.uniforms['gameWaterShown']).toBe(made.uniforms.gameWaterShown);
    // Still water until its pictures are read, then two packed pictures in their place, repeated and filtered with distance
    const first = pictured();
    expect(first.map(texture => texture.image.width)).toEqual([1, 1]);
    const freed = first.map(texture => spyOn(texture, 'dispose'));
    await made.ready;
    expect(freed.every(spy => spy.calls.count() === 1)).toBeTrue();
    const [waves, spread] = pictured();
    expect([waves.image.width, waves.image.height]).toEqual([2, 1]);
    expect(Array.from(waves.image.data as Uint8Array).slice(0, 4)).toEqual([10, 11, 20, 21]);
    // The noise alone is turned linear: 31 and 32 of 255 stored are 3 and 4 of light
    expect(Array.from(spread.image.data as Uint8Array).slice(0, 4)).toEqual([40, 3, 4, 255]);
    for (const texture of [waves, spread]) {
      expect([texture.flipY, texture.wrapS, texture.wrapT]).toEqual([false, THREE.RepeatWrapping, THREE.RepeatWrapping]);
      expect([texture.minFilter, texture.colorSpace]).toEqual([THREE.LinearMipmapLinearFilter, THREE.NoColorSpace]);
    }
    // The caustics bring their own smaller copies, down to one pixel; the waves' are the card's plain averages
    expect([waves.generateMipmaps, waves.mipmaps?.length]).toEqual([true, 0]);
    expect([spread.generateMipmaps, spread.mipmaps?.map(copy => [copy.width, copy.height])]).toEqual([false, [[2, 1], [1, 1]]]);
  });

  it('takes four textures of its own and gives back the material\'s normal picture: WebGL has 16 for a material on Windows and Macs', () => {
    const { water, shader } = court();
    const samplers = [...shader.fragmentShader.matchAll(/uniform sampler\w+ ([^;]+);/g)].flatMap(found => found[1].split(', ')).filter(name => name.startsWith('gameWater'));
    expect(samplers).toEqual(['gameWaterScene', 'gameWaterDepth', 'gameWaterWaves', 'gameWaterSpread']);
    expect(water.normalMap).toBeNull();
    // Its own light covers what is under it; the light the camera's meter reads in the alpha stays that one's
    expect(water).toEqual(jasmine.objectContaining({ blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.ZeroFactor, blendSrcAlpha: THREE.ZeroFactor, blendDstAlpha: THREE.OneFactor }));
  });

  it('fades the caustics\' smaller copies to their mean, as the game\'s picture does, and not the noise beside them', () => {
    const size = 64, contrast = (data: Uint8Array, channel: number) => {
      const values = Array.from({ length: data.length / 4 }, (_, i) => data[i * 4 + channel]);
      return [Math.max(...values) - Math.min(...values), values.reduce((sum, value) => sum + value, 0) / values.length];
    };
    // One half dark and one bright: plain averages keep all of the difference until the last copy
    const data = Uint8Array.from({ length: size * size * 4 }, (_, i) => ((i >> 2) % size < size / 2 ? 50 : 150));

    const copies = spreadCopies(data, size, size);

    expect(copies.map(copy => copy.width)).toEqual([64, 32, 16, 8, 4, 2, 1]);
    expect(copies[0].data).toBe(data);
    expect(copies.map(copy => contrast(copy.data, 0))).toEqual([[100, 100], [80, 100], [60, 100], [40, 100], [20, 100], [0, 100], [0, 100]]);
    expect(copies.map(copy => contrast(copy.data, 1)[0])).toEqual([100, 100, 100, 100, 100, 100, 0]);
    expect(CAUSTICS_FADE).toBe(5);
  });

  it('takes a picture that is wider than high down to one pixel', () => {
    const copies = spreadCopies(Uint8Array.from([0, 0, 0, 255, 100, 100, 100, 255, 40, 40, 40, 255, 60, 60, 60, 255]), 4, 1);

    expect(copies.map(copy => [copy.width, copy.height])).toEqual([[4, 1], [2, 1], [1, 1]]);
    expect(Array.from(copies[1].data)).toEqual([50, 50, 50, 255, 50, 50, 50, 255]);
  });

  it('packs the waves by their red and green, and the noise beside the caustics, each by its own curve', () => {
    const pixels = (...data: number[]): Pixels => ({ data: Uint8ClampedArray.from(data), width: 1, height: 1 });
    const linear = { normal1: 'linear', normal2: 'linear', noise: 'linear', caustics: 'linear' } as const;
    expect(Array.from(packWaves(pixels(1, 2, 3, 4), pixels(5, 6, 7, 8), linear))).toEqual([1, 2, 5, 6]);
    expect(Array.from(packSpread(pixels(1, 2, 3, 4), pixels(5, 6, 7, 8), linear))).toEqual([1, 6, 7, 255]);
    expect(Array.from(packSpread(pixels(188, 0, 0, 0), pixels(0, 0, 188, 0), { ...linear, noise: 'srgb', caustics: 'srgb' }))).toEqual([128, 0, 128, 255]);
  });

  it('reads a picture\'s pixels at its own size or another', async () => {
    const canvas = document.createElement('canvas');
    canvas.width = 2;
    canvas.height = 1;
    const context = canvas.getContext('2d')!;
    context.fillStyle = 'rgb(10, 20, 30)';
    context.fillRect(0, 0, 2, 1);
    const read = await readPixels(canvas.toDataURL('image/png'));
    expect([read.width, read.height, ...read.data]).toEqual([2, 1, 10, 20, 30, 255, 10, 20, 30, 255]);
    const larger = await readPixels(canvas.toDataURL('image/png'), { width: 4, height: 2 });
    expect([larger.width, larger.height, larger.data.length]).toEqual([4, 2, 32]);
  });

  it('puts no picture on a water that is gone when it has been read', async () => {
    const { pictured, made } = court();
    made.dispose();
    await made.ready;
    expect(pictured().map(texture => texture.image.width)).toEqual([1, 1]);
  });

  it('joins after the fog, whose line it replaces, and is named in the program\'s key', () => {
    const material = new THREE.MeshStandardMaterial({ name: 'lake' });
    joinShader(material, FOG_PATCH, shader => { shader.fragmentShader = shader.fragmentShader.replace('#include <opaque_fragment>', `#include <opaque_fragment>\n\t${FOG_COLOR}`); });
    const model = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), material));
    gameWater(THREE, { autoClear: true, render: () => undefined }, model, settings(), still);
    const shader = { uniforms: {}, vertexShader: '', fragmentShader: standard.replace(`\t${FOG_COLOR}\n`, '') };
    material.onBeforeCompile(shader as never, null as never);
    expect(shader.fragmentShader).toContain(WATER_FOG);
    expect(material.customProgramCacheKey().endsWith(`${FOG_PATCH}|${WATER_PATCH}:0`)).toBeTrue();
  });

  it('is nothing for a model that shows none of the file\'s waters', () => {
    const model = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ name: 'pond' })));
    expect(gameWater(THREE, { autoClear: true, render: () => undefined }, model, settings(), still)).toBeNull();
  });

  it('draws the frame in two steps: the solid pieces, then the water and the see-through pieces over them, nothing drawn twice', () => {
    const { scene, drawn, made, tick } = court();
    scene.background = new THREE.Color(1, 0, 0);
    const color = new THREE.Texture(), depth = new THREE.Texture();
    const camera = new THREE.PerspectiveCamera(50, 2, 1, 100);
    camera.position.set(1, 2, 3);
    camera.updateMatrixWorld();
    tick(2500);
    made.draw(scene, camera, { color, depth, width: 800, height: 400 });

    expect(drawn).toHaveSize(2);
    // First what the water's picture is of: the solid pieces (the cut-out too), cleared as ever, the sun's shadow maps drawn
    expect(drawn[0]).toEqual(jasmine.objectContaining({ shown: ['sky', 'rock', 'bush'], clearing: true, shadows: true, seen: 0 }));
    // Then the water and the glass over it, the sky not over the court again: nothing cleared, no background, the shadow maps as they are, the first step's picture and depth
    expect(drawn[1]).toEqual(jasmine.objectContaining({ shown: ['glass', 'lake'], clearing: false, shadows: false, seen: 1, color, depth, background: null }));
    expect(made.uniforms.gameWaterTexel.value.toArray()).toEqual([1 / 800, 1 / 400]);
    expect(made.uniforms.gameWaterTime.value).toBeCloseTo(2.5, 9);
    expect(made.uniforms.gameWaterCameraWorld.value.elements[12]).toBe(1);
    expect(made.uniforms.gameWaterInverseProjection.value.equals(camera.projectionMatrixInverse)).toBeTrue();
  });

  it('leaves the scene and the renderer as they were, and holds no picture of the view past the frame', () => {
    const { scene, renderer, parts, made } = court();
    const background = new THREE.Color(1, 0, 0);
    scene.background = background;
    parts.glass.layers.set(3);
    made.draw(scene, new THREE.PerspectiveCamera(), { color: new THREE.Texture(), depth: new THREE.Texture(), width: 8, height: 8 });

    expect(Object.values(parts).map(part => part.layers.mask)).toEqual([1, 1, 8, 1, 1]);
    expect(renderer.autoClear).toBeTrue();
    expect(renderer.shadowMap.autoUpdate).toBeTrue();
    expect(scene.background).toBe(background);
    // Another drawing of the scene (a reflection's cubemap) lights the water as deep water, with no picture of this view
    expect(made.uniforms.gameWaterSeen.value).toBe(0);
    expect(made.uniforms.gameWaterScene.value).toBeNull();
    expect(made.uniforms.gameWaterDepth.value).toBeNull();
  });

  it('puts everything back when a step fails', () => {
    const { scene, renderer, parts, made } = court();
    let calls = 0;
    renderer.render = () => { if (++calls === 2) throw new Error('lost'); };
    expect(() => made.draw(scene, new THREE.PerspectiveCamera(), { color: new THREE.Texture(), depth: new THREE.Texture(), width: 8, height: 8 })).toThrowError('lost');
    expect(Object.values(parts).every(part => part.layers.mask === 1)).toBeTrue();
    expect(renderer.autoClear).toBeTrue();
    expect(made.uniforms.gameWaterSeen.value).toBe(0);
  });

  it('gives its shader once to each lit material of the water\'s name, and to no other', () => {
    const lit = new THREE.MeshStandardMaterial({ name: 'lake' }), other = new THREE.MeshStandardMaterial({ name: 'shore' }), unlit = new THREE.MeshBasicMaterial({ name: 'lake' });
    const model = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), [other, lit, unlit]), new THREE.Mesh(new THREE.BufferGeometry(), lit));
    const made = gameWater(THREE, { autoClear: true, render: () => undefined }, model, settings(), still)!;
    expect(made.waters.size).toBe(2);
    expect(lit.customProgramCacheKey().split(WATER_PATCH)).toHaveSize(2);
    expect(other.customProgramCacheKey()).not.toContain(WATER_PATCH);
    expect(unlit.customProgramCacheKey()).not.toContain(WATER_PATCH);
  });

  it('leaves a shader it does not know as it is, none of its uniforms added', () => {
    const { water } = court();
    const shader = { uniforms: {}, vertexShader: '', fragmentShader: 'void main() {}' };
    water.onBeforeCompile(shader as never, null as never);
    expect(shader).toEqual({ uniforms: {}, vertexShader: '', fragmentShader: 'void main() {}' });
  });

  it('takes the water out of the scene for what must not see it (the contact shading\'s depth), and puts it back', () => {
    const { parts, made } = court();
    const seen = made.without(() => [parts.lake.visible, parts.rock.visible]);
    expect(seen).toEqual([false, true]);
    expect(parts.lake.visible).toBeTrue();
    expect(() => made.without(() => { throw new Error('lost'); })).toThrowError('lost');
    expect(parts.lake.visible).toBeTrue();
    // A water that was hidden already stays hidden
    parts.lake.visible = false;
    made.without(() => undefined);
    expect(parts.lake.visible).toBeFalse();
  });

  it('is its plain material again once disposed, its pictures freed', async () => {
    const { water, bumps, pictured, made } = court();
    await made.ready;
    const freed = pictured().map(texture => spyOn(texture, 'dispose'));
    made.dispose();
    expect(water.normalMap).toBe(bumps);
    expect(made.uniforms.gameWaterShown.value).toBe(0);
    for (const spy of freed) expect(spy).toHaveBeenCalled();
  });
});

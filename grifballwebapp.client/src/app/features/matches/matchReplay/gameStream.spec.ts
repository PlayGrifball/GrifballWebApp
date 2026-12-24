import * as THREE from 'three';
import { BEAM_FOG, NO_BEAM_FOG } from './gameBeams';
import { behindUniforms } from './gameSoftEdges';
import { gameStream, GameStream, readGameStream, STREAM_FRAGMENT, STREAM_PICTURES, streamGeometry, streamLight, streamPoint, streamSlide, streamUniforms, streamVertex } from './gameStream';

const base64 = (values: number[]) => btoa(values.map(v => String.fromCharCode(v & 255, v >> 8)).join(''));

/** One triangle: the model's three corners, 16-bit over bounds of x -1..1, y 0..8, z -2..2. */
const mesh = () => ({
  vertices: 3,
  positions: base64([0, 0, 0, 65535, 0, 0, 65535, 65535, 65535]),
  uvs: base64([0, 0, 65535, 0, 65535, 65535]),
  indices: base64([0, 1, 2]),
  bounds: { min: [-1, 0, -2], max: [1, 8, 2] },
  uvBounds: { min: [0, 0.5], max: [1, 1] },
});

const constant = (value: number) => ({ min: value, max: value, of: 'age', clamp: false, segments: [[1, 0, 0, 0, 0]] });
/** 250 until 0.8 of the camera's range, then down to 1 at its end. */
const intensity = () => ({ min: 1, max: 250, of: 'camera', clamp: true, segments: [[0.8, 0, 0, 0, 1], [1e30, 0, 0, -5, 5]] });

const material = () => ({
  transforms: [[1, 1, 0, 0], [1, 1, 0.5, 0], [2, 1.5, 0, 0], [4, 2, 0, 0], [1, -0.7, 0, 0]],
  constants: {
    distortTex01: true, distortTex02: true, distortAlpha01: false, tex01DistMultiplier: 0.1, tex02DistMultiplier: 0.1, alpha01DistMultiplier: 1,
    tex01Pow: 0.15, tex01Mult: 0.4, tex02Pow: 1, tex02Mult: 1, texAlphaPow: 1, texAlphaMult: 1, texAlpha02Pow: 1, texAlpha02Mult: 1,
    distortionXStrength: 0.025, yDistortionPower: 0.08, uvCenterU: 0.5, uvCenterV: 0.5, multiplyTexs: false, premultipliedAlpha: false,
  },
});

const layer = (color: 'primary' | 'secondary' = 'primary') => ({
  color, offset: [0, 0, -7], scaleX: 0.75, scaleY: 1, intensity: intensity(), alpha: 1, alpha2: constant(1),
  pictures: [11, 12, 13, 14, 15, 16],
  scroll: [{ picture: 0, v: -1 }, { picture: 1, v: -1.4 }, { picture: 2, v: -2, u: 0.2 }, { picture: 3, v: -0.15 }],
  material: material(),
});

const environment = () => ({
  beam: { pictures: { distortion: 'data:beam-distortion' } },
  effects: {
    unitMeters: 3.048,
    models: {
      energyStream: {
        mesh: mesh(), layers: [layer(), layer('secondary')], cameraRange: [0, 200], lodDropDistance: 200,
        fades: { nearCutoff: 0, nearRange: 0.0001, farRange: 160, farCutoff: 200 },
        beamPictures: { 14: 'distortion' },
      },
    },
    modelPictures: { 11: 'data:11', 12: 'data:12', 13: 'data:13', 15: 'data:15' },
  },
  placedEffects: [
    { effect: 'steamFalling', position: [0, 0, 0], up: [0, 1, 0], forward: [1, 0, 0], fxScale: 1, primary: [1, 1, 1], secondary: [1, 1, 1] },
    { effect: 'energyStream', position: [10, 20, 30], up: [1, 0, 0], forward: [0, 0, 1], fxScale: 5, primary: [0.07, 0.07, 0.07], secondary: [0, 0, 0] },
  ],
});

const camera = (at: [number, number, number]) => {
  const made = new THREE.PerspectiveCamera();
  made.position.set(...at);
  made.updateMatrixWorld(true);
  return made;
};

describe('readGameStream', () => {
  it('reads the placed streams, the model, its layers and the pictures, the beam\'s own by the name the file gives', () => {
    const read = readGameStream(environment())!;

    expect(read.placed.map(p => p.effect)).toEqual(['energyStream']);
    expect(read.layers).toHaveSize(2);
    expect(read.pictures).toEqual({ 11: 'data:11', 12: 'data:12', 13: 'data:13', 15: 'data:15', 14: 'data:beam-distortion' });
    expect([read.unitMeters, read.cameraRange, read.lodDropDistance]).toEqual([3.048, [0, 200], 200]);
  });

  it('is null for a court that cannot draw one: none placed, no model, or a first layer short of a picture or its material', () => {
    expect(readGameStream(undefined)).toBeNull();
    expect(readGameStream({ ...environment(), placedEffects: [environment().placedEffects[0]] })).toBeNull();
    const old = environment();
    delete (old.effects.models.energyStream as Record<string, unknown>)['mesh'];
    expect(readGameStream(old)).toBeNull();
    const short = environment();
    delete (short.effects.modelPictures as Record<string, string>)['12'];
    expect(readGameStream(short)).toBeNull();
    const bare = environment();
    for (const each of bare.effects.models.energyStream.layers) delete (each as Record<string, unknown>)['material'];
    expect(readGameStream(bare)).toBeNull();
  });

  it('keeps the layers it can draw and takes the camera range and drop distance of the tags when the file gives none', () => {
    const raw = environment();
    raw.effects.models.energyStream.layers[1].pictures = [11, 12, 13, 14, 99, 16];
    delete (raw.effects.models.energyStream as Record<string, unknown>)['cameraRange'];
    delete (raw.effects.models.energyStream as Record<string, unknown>)['lodDropDistance'];

    const read = readGameStream(raw)!;

    expect(read.layers.map(l => l.color)).toEqual(['primary']);
    expect([read.cameraRange, read.lodDropDistance]).toEqual([[0, 200], 200]);
  });
});

describe('the stream\'s model', () => {
  it('is its 16-bit vertices over their bounds, with its texcoords and triangles', () => {
    const read = streamGeometry(mesh() as never);

    expect(Array.from(read.positions)).toEqual([-1, 0, -2, 1, 0, -2, 1, 8, 2]);
    expect(Array.from(read.uvs)).toEqual([0, 0.5, 1, 0.5, 1, 1]);
    expect(Array.from(read.indices)).toEqual([0, 1, 2]);
  });

  it('stands with its far end at the object and its near end up the world, sized by the FX scale', () => {
    const first = { offset: [0, 0, -7] as [number, number, number], scaleX: 0.75, scaleY: 1 };

    // The model's y 6.93 end is 0.07 x 5 units above the object; its y -0.58 end 7.58 x 5 units up
    expect(streamPoint(first, 5, [0, 6.93, 0])[1]).toBeCloseTo(0.35, 6);
    expect(streamPoint(first, 5, [0, -0.58, 0])[1]).toBeCloseTo(37.9, 6);
    // Its width x the FX scale, turned with its length (the model is turned, not mirrored); its thickness x the layer's scale x too
    expect(streamPoint(first, 5, [0.36, 0, 1.49])).toEqual([0.36 * 0.75 * 5, 35, -1.49 * 5]);
  });
});

describe('the stream\'s light and slide', () => {
  const stream = { cameraRange: [0, 200] as [number, number], fades: { nearCutoff: 0, nearRange: 0.0001, farRange: 160, farCutoff: 200 } };

  it('is 250 near, falls to 1 at the end of the camera\'s range, and fades out from 160 to 200 units', () => {
    expect(streamLight(stream, layer() as never, 60)).toEqual({ intensity: 250, alpha: 1 });
    // 180 units: 0.9 of the range, half way down the fall; half way through the far fade
    const far = streamLight(stream, layer() as never, 180);
    expect(far.intensity).toBeCloseTo(1 + 249 * 0.5, 6);
    expect(far.alpha).toBeCloseTo(0.5, 6);
    expect(streamLight(stream, layer() as never, 200).alpha).toBe(0);
  });

  it('slides each picture by its rate, wrapped to one tile, and leaves the fifth still', () => {
    const slid = streamSlide(layer() as never, 0.5);

    expect(slid).toHaveSize(STREAM_PICTURES.length);
    expect(slid[0][1]).toBeCloseTo(-0.5, 6);
    expect(slid[1][1]).toBeCloseTo(-0.7, 6);
    expect(slid[2][0]).toBeCloseTo(0.1, 6);
    expect(slid[2][1]).toBeCloseTo(0, 6);
    expect(slid[4]).toEqual([0, 0]);
    // A part naming a picture the shader does not sample is left out
    expect(streamSlide({ scroll: [{ picture: 7, v: 1 }] }, 1)).toEqual(STREAM_PICTURES.map(() => [0, 0]));
  });
});

describe('the stream\'s material', () => {
  it('gives the shader its switches as 1 or 0 and its strengths, in the shader\'s order', () => {
    const uniforms = streamUniforms(material() as never);

    expect(uniforms['transforms']).toEqual(material().transforms);
    expect(uniforms['distorted']).toEqual([0, 1, 1]);
    expect(uniforms['distortBy']).toEqual([1, 0.1, 0.1]);
    expect(uniforms['distortion']).toEqual([0.025, 0.08]);
    expect(uniforms['power']).toEqual([1, 1, 0.15, 1]);
    expect(uniforms['gain']).toEqual([1, 1, 0.4, 1]);
    expect([uniforms['multiply'], uniforms['premultiplied'], uniforms['polarDistort']]).toEqual([0, 0, 0]);
  });

  it('takes the shader\'s defaults for what a file leaves out', () => {
    const uniforms = streamUniforms({ transforms: material().transforms as never, constants: { multiplyTexs: true } });

    expect(uniforms['power']).toEqual([1, 1, 1, 1]);
    expect(uniforms['uvCenter']).toEqual([0.5, 0.5]);
    expect(uniforms['distortion']).toEqual([0, 0]);
    expect(uniforms['multiply']).toBe(1);
  });

  it('mixes the two color layers, masks them by the two alphas and reads the distortion map as signed', () => {
    expect(STREAM_FRAGMENT).toContain('clamp(C1 + C2, 0.0, 1.0)');
    expect(STREAM_FRAGMENT).toContain('S.r * A1 * A2');
    expect(STREAM_FRAGMENT).toContain('* 255.0 - 128.0) / 127.0');
  });
});

describe('gameStream', () => {
  it('draws the model once for each layer with a color, its camera-facing sheet added to the scene, its pictures tiled and read as the file is', () => {
    const loaded: string[] = [];
    const drawn = gameStream(THREE, readGameStream(environment()) as GameStream, url => { loaded.push(url); return new THREE.Texture(); }, () => 0.5, 0.5);

    // The secondary color is black: its layer adds nothing and is not drawn
    expect(drawn.group.name).toBe('game-stream');
    expect(drawn.group.children.map(c => c.name)).toEqual(['game-stream-0-0']);
    expect(loaded).toEqual(['data:11', 'data:12', 'data:13', 'data:beam-distortion', 'data:15']);
    const made = drawn.group.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    expect([made.material.blending, made.material.blendSrc, made.material.blendDst, made.material.depthWrite, made.material.side])
      .toEqual([THREE.CustomBlending, THREE.SrcAlphaFactor, THREE.OneFactor, false, THREE.FrontSide]);
    const picture = made.material.uniforms['tex01'].value as THREE.Texture;
    expect([picture.flipY, picture.wrapS, picture.wrapT]).toEqual([false, THREE.RepeatWrapping, THREE.RepeatWrapping]);
    // A file that names no curves: the four sRGB bitmaps are sampled as linear light, the distortion map as numbers
    expect(STREAM_PICTURES.map(name => (made.material.uniforms[name].value as THREE.Texture).colorSpace))
      .toEqual([THREE.SRGBColorSpace, THREE.SRGBColorSpace, THREE.SRGBColorSpace, THREE.NoColorSpace, THREE.SRGBColorSpace]);
    drawn.dispose();
  });

  it('samples each picture by the curve the file names for it', () => {
    const raw = environment();
    (raw.effects.models.energyStream as Record<string, unknown>)['pictureCurves'] = { 11: 'linear', 12: 'srgb', 14: 'srgb' };

    const read = readGameStream(raw) as GameStream;
    const drawn = gameStream(THREE, read, () => new THREE.Texture());

    expect(read.curves).toEqual({ 11: 'linear', 12: 'srgb', 14: 'srgb' });
    const uniforms = (drawn.group.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>).material.uniforms;
    expect(['texAlpha', 'tex01', 'texDistort'].map(name => (uniforms[name].value as THREE.Texture).colorSpace))
      .toEqual([THREE.NoColorSpace, THREE.SRGBColorSpace, THREE.SRGBColorSpace]);
    drawn.dispose();
  });

  it('stands the sheet up the world from the object, its width along the object\'s up', () => {
    const drawn = gameStream(THREE, readGameStream(environment()) as GameStream, () => new THREE.Texture());
    const made = drawn.group.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    const at = made.geometry.getAttribute('position');

    // The model's (1, 8, 2) corner: 8 - 7 = 1 unit under the object, 2 x 5 units against the object's up (the file's x),
    // 1 x 0.75 x 5 units across (up x width = -z)
    expect(at.getX(2)).toBeCloseTo(10 - 10 * 3.048, 4);
    expect(at.getY(2)).toBeCloseTo(20 - 5 * 3.048, 4);
    expect(at.getZ(2)).toBeCloseTo(30 - 3.75 * 3.048, 4);
    // The (-1, 0, -2) corner: 7 x 5 units up
    expect(at.getY(0)).toBeCloseTo(20 + 35 * 3.048, 4);
    drawn.dispose();
  });

  it('lights it by the camera\'s distance and the exposure, slides its pictures by the clock and drops it beyond its reach', () => {
    const drawn = gameStream(THREE, readGameStream(environment()) as GameStream, () => new THREE.Texture(), () => 0.5, 0.5);
    const made = drawn.group.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    // The scene moves the court's floor down to the ground: the distance is to where it stands then
    drawn.group.position.y = -152.4;
    drawn.group.updateMatrixWorld(true);
    const from = (units: number) => made.onBeforeRender(null as never, null as never, camera([10, 20 - 152.4, 30 + units * 3.048]), null as never, null as never, null as never);

    from(60);
    const tint = made.material.uniforms['tint'].value as THREE.Vector3;
    expect(tint.x).toBeCloseTo(0.07 * 250 * 0.5, 4);
    expect(made.material.uniforms['alpha'].value).toBeCloseTo(1, 6);
    expect((made.material.uniforms['slides'].value as THREE.Vector2[])[1].y).toBeCloseTo(-0.7, 6);

    from(180);
    expect(made.material.uniforms['alpha'].value).toBeCloseTo(0.5, 4);
    from(250);
    expect(made.material.uniforms['alpha'].value).toBe(0);
    drawn.dispose();
  });

  it('fades near what stands behind it, by its material\'s range and the size the map gives it', () => {
    const raw = environment(), behind = behindUniforms(THREE);
    const layers = (raw.effects.models.energyStream as unknown as { layers: { material: { constants: Record<string, number> } }[] }).layers;
    layers[0].material = structuredClone(layers[0].material);
    layers[0].material.constants['depthFadeRange'] = 0.5;
    const read = readGameStream(raw) as GameStream;
    const drawn = gameStream(THREE, read, () => new THREE.Texture(), () => 0, 1, null, behind);
    const uniforms = (drawn.group.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>).material.uniforms;

    expect(uniforms['softRange'].value).toBeCloseTo(0.5 * read.placed[0].fxScale * 3.048, 6);
    expect(uniforms['gameBehind']).toBe(behind.gameBehind);
    expect(STREAM_FRAGMENT).toContain('a * softEdge(vViewZ)');
    drawn.dispose();
  });

  it('is dimmed by the scene\'s fog where there is one, at every corner of its model', () => {
    const fog = { gameFogSun: { value: new THREE.Vector3(0, 1, 0) } };
    const read = readGameStream(environment()) as GameStream;
    const materialOf = (drawn: ReturnType<typeof gameStream>) => (drawn.group.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>).material;

    const fogged = gameStream(THREE, read, () => new THREE.Texture(), () => 0, 1, fog), clear = gameStream(THREE, read, () => new THREE.Texture());

    expect(materialOf(fogged).uniforms['gameFogSun']).toBe(fog.gameFogSun);
    expect(materialOf(fogged).vertexShader).toBe(streamVertex(BEAM_FOG));
    expect(materialOf(clear).vertexShader).toBe(streamVertex(NO_BEAM_FOG));
    expect(STREAM_FRAGMENT).withContext('dimmed, with the fog\'s own light').toContain('rgb * vThrough + vHaze * hazed');
    fogged.dispose();
    clear.dispose();
  });

  it('is put in the see-through order by where its object stands, not by its mesh at the court\'s middle', () => {
    const drawn = gameStream(THREE, readGameStream(environment()) as GameStream, () => new THREE.Texture());

    const made = drawn.group.children[0];
    expect(made.position.toArray()).toEqual([0, 0, 0]);
    expect(made.userData['sortPlace']).toEqual([10, 20, 30]);
    drawn.dispose();
  });

  it('stands a stream whose object is upright by its forward, and one with neither along the file\'s x', () => {
    const raw = environment();
    raw.placedEffects[1] = { ...raw.placedEffects[1], up: [0, 1, 0], forward: [0, 0, 1] };
    raw.placedEffects.push({ ...raw.placedEffects[1], forward: null as never });

    const drawn = gameStream(THREE, readGameStream(raw) as GameStream, () => new THREE.Texture());

    const [byForward, byDefault] = drawn.group.children.map(c => (c as THREE.Mesh).geometry.getAttribute('position'));
    // The (1, 8, 2) corner's width: 10 units against the forward (z), or against x
    expect(byForward.getZ(2)).toBeCloseTo(30 - 10 * 3.048, 4);
    expect(byDefault.getX(2)).toBeCloseTo(10 - 10 * 3.048, 4);
    drawn.dispose();
  });
});

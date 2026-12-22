import { AppLog } from '@core/telemetry/appLog';
import { boundsOf, FACING_CAMERA, onPhone, PHONE_WIDTH, phoneCopy, releaseDecodedPictures, sharpenTextures, shrinkTextures, textureMegabytes, textureSize } from './spartanModel';

describe('FACING_CAMERA', () => {
  it('turns a model\'s front (+x) to the camera (+z)', async () => {
    const THREE = await import('three');
    const front = new THREE.Vector3(1, 0, 0).applyEuler(new THREE.Euler(0, FACING_CAMERA, 0));
    expect(front.z).toBeCloseTo(1, 5);
  });
});

describe('textureSize', () => {
  it('keeps textures at the Spartan\'s height on screen, a power of two from 128 to 512', () => {
    expect(textureSize(1200, 5, 100)).toBe(128);
    expect(textureSize(1200, 5, 255)).toBe(128);
    expect(textureSize(1200, 5, 256)).toBe(256);
    // A desktop row (~520 CSS pixels tall): a Spartan ~437 device pixels at 1x, ~874 at 2x
    expect(textureSize(1200, 5, 437)).toBe(256);
    expect(textureSize(1200, 5, 874)).toBe(512);
    expect(textureSize(1200, 1, 4000)).toBe(512);
  });

  it('keeps at most 128 for a row on a phone and 256 for one Spartan, however many pixels its screen has', () => {
    expect(textureSize(PHONE_WIDTH - 1, 5, 2000)).toBe(128);
    expect(textureSize(PHONE_WIDTH - 1, 1, 2000)).toBe(256);
    expect(textureSize(PHONE_WIDTH - 1, 1, 200)).toBe(128);
    expect(textureSize(PHONE_WIDTH, 5, 2000)).toBe(512);
  });

  it('says nothing before the canvas has a size, except on a phone: there the cap holds anyway', () => {
    expect(textureSize(1200, 1, 0)).toBeNull();
    expect(textureSize(PHONE_WIDTH - 1, 5, 0)).toBe(128);
    expect(textureSize(PHONE_WIDTH - 1, 1, 0)).toBe(256);
  });
});

describe('boundsOf', () => {
  it('measures a skinned model where its bones put it, before it has ever been drawn', async () => {
    const THREE = await import('three');
    // One triangle bound to one bone, which stands it two meters to the right
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.Float32BufferAttribute([0, 0, 0, 1, 0, 0, 0, 1, 0], 3));
    geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 4));
    geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0], 4));
    const bone = new THREE.Bone();
    const mesh = new THREE.SkinnedMesh(geometry, new THREE.MeshBasicMaterial());
    const model = new THREE.Group().add(bone, mesh);
    mesh.bind(new THREE.Skeleton([bone]));
    bone.position.x = 2;

    const box = boundsOf(THREE, model);

    expect(box.min.x).toBeCloseTo(2, 5);
    expect(box.max.x).toBeCloseTo(3, 5);
  });
});

describe('shrinkTextures', () => {
  const bitmap = async (width: number, height: number) => createImageBitmap(new ImageData(width, height));
  const warnings = () => jasmine.createSpyObj<AppLog>('AppLog', ['warn']);
  const mesh = (THREE: typeof import('three'), material: InstanceType<typeof import('three').Material> | InstanceType<typeof import('three').Material>[]) => new THREE.Mesh(new THREE.BufferGeometry(), material);

  it('scales every picture larger than the size down to it, keeping its shape, and lets go of the full size one', async () => {
    const THREE = await import('three');
    const big = await bitmap(64, 16);
    const map = new THREE.Texture(big);
    const small = new THREE.Texture(await bitmap(8, 8));
    const smallImage = small.image;
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshStandardMaterial({ map, normalMap: small })));
    const versions = [map.source.version, small.source.version];

    await shrinkTextures(THREE, root, 16, warnings());

    expect([map.image.width, map.image.height]).toEqual([16, 4]);
    expect(small.image).toBe(smallImage);
    expect([map.source.version, small.source.version]).toEqual([versions[0] + 1, versions[1]]);
    // A closed bitmap has no size left
    expect(big.width).toBe(0);
  });

  it('scales a picture that cloned textures share once', async () => {
    const THREE = await import('three');
    const map = new THREE.Texture(await bitmap(64, 64));
    const clone = map.clone();
    const scale = spyOn(window, 'createImageBitmap').and.callThrough();
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshStandardMaterial({ map, emissiveMap: clone })));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(scale).toHaveBeenCalledTimes(1);
    expect(clone.image).toBe(map.image);
    expect(clone.image.width).toBe(16);
  });

  it('leaves the energy sword blade\'s pictures as they are (its palette is looked up a row at a time), not the rest of its mesh\'s', async () => {
    const THREE = await import('three');
    const palette = new THREE.Texture(await bitmap(64, 8));
    const image = palette.image;
    const hilt = new THREE.Texture(await bitmap(64, 64));
    const blade = new THREE.ShaderMaterial({ uniforms: { palette: { value: palette } } });
    const root = new THREE.Group().add(mesh(THREE, [blade, new THREE.MeshBasicMaterial({ map: hilt })]));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(palette.image).toBe(image);
    expect(hilt.image.width).toBe(16);
  });

  it('leaves a picture the blade shares with another material as it is too', async () => {
    const THREE = await import('three');
    const palette = new THREE.Texture(await bitmap(64, 8));
    const image = palette.image;
    // The loader gives a second use of one image as a clone: one picture, two textures
    const blade = new THREE.ShaderMaterial({ uniforms: { palette: { value: palette } } });
    const root = new THREE.Group().add(mesh(THREE, [blade, new THREE.MeshBasicMaterial({ map: palette.clone() })]));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(palette.image).toBe(image);
  });

  it('keeps a picture it cannot scale (the browser short of memory) full size, and says so', async () => {
    const THREE = await import('three');
    const map = new THREE.Texture(await bitmap(64, 64));
    const image = map.image;
    spyOn(window, 'createImageBitmap').and.rejectWith(new DOMException('out of memory', 'InvalidStateError'));
    const log = warnings();
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshBasicMaterial({ map })));

    await shrinkTextures(THREE, root, 16, log);

    expect(map.image).toBe(image);
    expect(image.width).toBe(64);
    expect(log.warn).toHaveBeenCalled();
  });

  it('leaves a texture with no picture be', async () => {
    const THREE = await import('three');
    const empty = new THREE.Texture();
    const root = new THREE.Group().add(mesh(THREE, new THREE.MeshBasicMaterial({ map: empty })));

    await shrinkTextures(THREE, root, 16, warnings());

    expect(empty.source.version).toBe(0);
  });
});

describe('sharpenTextures', () => {
  it('draws every picture of every material with the samples given, and leaves the blade shader\'s palette as it is', async () => {
    const THREE = await import('three');
    const map = new THREE.Texture();
    const normalMap = new THREE.Texture();
    const hilt = new THREE.Texture();
    const palette = new THREE.Texture();
    const blade = new THREE.ShaderMaterial({ uniforms: { palette: { value: palette } } });
    const root = new THREE.Group().add(
      new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ map, normalMap })),
      new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), [blade, new THREE.MeshBasicMaterial({ map: hilt })])),
    );

    sharpenTextures(THREE, root, 8);

    expect([map, normalMap, hilt].map(t => t.anisotropy)).toEqual([8, 8, 8]);
    expect(palette.anisotropy).toBe(1);
  });
});

describe('textureMegabytes', () => {
  it('counts each picture once, its mipmaps a third more, the blade shader\'s too', async () => {
    const THREE = await import('three');
    const picture = (width: number, height: number) => new THREE.Texture({ width, height } as unknown as HTMLImageElement);
    const map = picture(1024, 512);
    const palette = picture(64, 8);
    const blade = new THREE.ShaderMaterial({ uniforms: { palette: { value: palette } } });
    const root = new THREE.Group().add(
      new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ map, emissiveMap: map.clone() })),
      new THREE.Mesh(new THREE.BufferGeometry(), [blade, new THREE.MeshBasicMaterial()]),
      // A texture with no picture yet takes nothing
      new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshBasicMaterial({ map: new THREE.Texture() })),
    );

    expect(textureMegabytes(THREE, root)).toBeCloseTo(((1024 * 512) + (64 * 8)) * 4 * 4 / 3 / 1048576, 6);
    expect(textureMegabytes(THREE, new THREE.Group())).toBe(0);
  });
});

describe('releaseDecodedPictures', () => {
  it('closes a picture\'s decoded copy once it is on the GPU, the one it has then (a scaled one too)', async () => {
    const THREE = await import('three');
    const first = await createImageBitmap(new ImageData(8, 8));
    const map = new THREE.Texture(first);
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ map })));

    releaseDecodedPictures(THREE, root);
    // Scaled before it is drawn: the copy then is the one let go of
    const scaled = await createImageBitmap(new ImageData(4, 4));
    map.source.data = scaled;
    map.onUpdate!(map);

    expect([scaled.width, first.width]).toEqual([0, 8]);
    // Still counted at its size for the logs once its copy is gone
    expect(textureMegabytes(THREE, root)).toBeCloseTo(4 * 4 * 4 * 4 / 3 / 1048576, 9);
  });

  it('releases the pictures of every material of a mesh that has several', async () => {
    const THREE = await import('three');
    const color = new THREE.Texture(await createImageBitmap(new ImageData(8, 8)));
    const glow = new THREE.Texture(await createImageBitmap(new ImageData(8, 8)));
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), [new THREE.MeshBasicMaterial({ map: color }), new THREE.MeshStandardMaterial({ emissiveMap: glow })]));

    releaseDecodedPictures(THREE, root);
    color.onUpdate!(color);
    glow.onUpdate!(glow);

    expect([color.image.width, glow.image.width]).toEqual([0, 0]);
  });

  it('leaves a picture that is not a decoded bitmap alone (a canvas the scene draws on)', async () => {
    const THREE = await import('three');
    const canvas = document.createElement('canvas');
    const map = new THREE.CanvasTexture(canvas);
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshBasicMaterial({ map })));

    releaseDecodedPictures(THREE, root);

    expect(() => map.onUpdate?.(map)).not.toThrow();
    expect(map.image).toBe(canvas);
  });
});

describe('onPhone and phoneCopy', () => {
  it('takes a narrow screen, or one used by touch whatever its width, for a phone', () => {
    const width = spyOnProperty(window, 'innerWidth').and.returnValue(PHONE_WIDTH - 1);
    expect(onPhone()).toBeTrue();
    width.and.returnValue(1200);
    expect(onPhone()).toBeFalse();
    spyOn(window, 'matchMedia').and.callFake(query => ({ matches: query === '(pointer: coarse)' }) as MediaQueryList);
    expect(onPhone()).toBeTrue();
  });

  it('asks for the phone copy of a model by its address', () => {
    expect(phoneCopy('/api/maps/a/b/court-model')).toBe('/api/maps/a/b/court-model?phone=true');
    expect(phoneCopy('/api/maps/a/b/court-model?v=1')).toBe('/api/maps/a/b/court-model?v=1&phone=true');
  });
});

describe('textureMegabytes of an array', () => {
  it('counts every layer of an array texture', async () => {
    const THREE = await import('three');
    const array = new THREE.DataArrayTexture(new Uint8Array(512 * 512 * 4 * 3), 512, 512, 3);
    const material = new THREE.MeshStandardMaterial();
    (material as unknown as { uniforms: Record<string, { value: unknown }> }).uniforms = { cGradients: { value: array } };
    const root = new THREE.Group().add(new THREE.Mesh(new THREE.BufferGeometry(), material));

    expect(textureMegabytes(THREE, root)).toBeCloseTo(3 * 512 * 512 * 4 * 4 / 3 / 1048576, 3);
  });
});

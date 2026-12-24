import * as THREE from 'three';
import { createSharedTextures, type ModelParser } from './sharedTextures';

const PART = 'a'.repeat(32), SWATCH = 'b'.repeat(32), GONE = 'c'.repeat(32);
const uriOf = (id: string) => '../../../spartan-pictures/' + id;

/** A model's parser as GLTFLoader's: textures 0 a part's picture, 1 a swatch, 2 one the file holds itself; it loads what the image's address says. */
const parserOf = (loads: string[], part = PART) => {
  const json = {
    images: [{ uri: uriOf(part) }, { uri: uriOf(SWATCH) }, { bufferView: 0 }] as { uri?: string }[],
    textures: [{ extensions: { EXT_texture_webp: { source: 0 } }, sampler: 0 }, { source: 1, sampler: 0 }, { source: 2 }],
    samplers: [{ wrapS: 10497 }],
    materials: [{}, { extensions: { PLAYGRIFBALL_infinite_coating: { textures: { asg: 0 } } } }],
  };
  const parser: ModelParser = {
    json,
    getDependency: async (_, index) => {
      const uri = json.images[index].uri;
      if (uri?.startsWith('..')) throw new Error('404');
      loads.push(`${index} ${uri ? 'blob' : 'file'}`);
      const texture = new THREE.Texture({ width: 4, height: 4 } as HTMLImageElement);
      texture.needsUpdate = true;
      return texture;
    },
  };
  return parser;
};

const scene = () => {
  const asked: string[][] = [], uploaded: THREE.Texture[] = [];
  const store = { get: async (ids: string[]) => {
    asked.push(ids);
    return new Map(ids.filter(id => id !== GONE).map(id => [id, new Blob([id])]));
  } };
  const shared = createSharedTextures({ renderer: { initTexture: t => uploaded.push(t) }, anisotropy: 4 }, store);
  return { asked, uploaded, shared };
};

describe('sharedTextures', () => {
  it('asks for all the pictures a model names at once, and loads each as the loader does', async () => {
    const { asked, shared } = scene();
    const loads: string[] = [];
    const load = shared.of(parserOf(loads));

    await Promise.all([load(0), load(1), load(2)]);

    expect(asked).toEqual([[PART, SWATCH]]);
    expect([...loads].sort((a, b) => a.localeCompare(b))).toEqual(['0 blob', '1 blob', '2 file']);
  });

  it('asks the store for nothing when the file holds its pictures', async () => {
    const { asked, shared } = scene();

    await shared.of(parserOf([]))(2);

    expect(asked).toEqual([]);
  });

  it('gives two models one picture of a part, loaded and put on the card once', async () => {
    const { uploaded, shared } = scene();
    const loads: string[] = [];

    const first = await shared.of(parserOf(loads))(0);
    const second = await shared.of(parserOf(loads))(0);

    expect(loads).toEqual(['0 blob']);
    expect(second).not.toBe(first);
    expect(second.source).toBe(first.source);
    expect(uploaded.map(t => t.source)).toEqual([first.source]);
    expect(uploaded[0].anisotropy).toBe(4);
    // Drawn from what the card has: a new version of the picture would be taken from a decoded one already let go of
    expect(Math.min(first.version, second.version)).toBeGreaterThan(0);
    expect(first.source.version).toBe(1);
  });

  it('gives each model a swatch of its own: it is stacked into an array, and let go of', async () => {
    const { shared } = scene();
    const loads: string[] = [];

    const first = await shared.of(parserOf(loads))(1);
    const second = await shared.of(parserOf(loads))(1);

    expect(second.source).not.toBe(first.source);
    expect(loads).toEqual(['1 blob', '1 blob']);
  });

  it('keeps the picture on the card while one model shows it, and lets go of it with the last', async () => {
    const { uploaded, shared } = scene();
    const loads: string[] = [];
    const first = await shared.of(parserOf(loads))(0);
    const second = await shared.of(parserOf(loads))(0);
    const gone = jasmine.createSpy();
    uploaded[0].addEventListener('dispose', gone);

    // A material and its uniforms both hold it: let go of twice, it counts once
    first.dispose();
    first.dispose();
    await Promise.resolve();
    expect(gone).not.toHaveBeenCalled();
    second.dispose();
    await Promise.resolve();
    expect(gone).toHaveBeenCalledTimes(1);

    await shared.of(parserOf(loads))(0);
    expect(loads).toEqual(['0 blob', '0 blob']);
  });

  it('fails for a picture that is gone, and not for the next model that shows it', async () => {
    const { shared } = scene();

    await expectAsync(shared.of(parserOf([], GONE))(0)).toBeRejected();
    await expectAsync(shared.of(parserOf([], GONE))(0)).toBeRejected();
  });
});

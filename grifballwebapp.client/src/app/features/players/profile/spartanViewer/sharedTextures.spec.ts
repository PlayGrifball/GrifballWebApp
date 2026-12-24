import * as THREE from 'three';
import { type ModelParser, sharedTextures } from './sharedTextures';

const FIRST = 'a'.repeat(32), SECOND = 'b'.repeat(32), GONE = 'c'.repeat(32);
const uriOf = (id: string) => '../../../spartan-pictures/' + id;

/** A model's parser as GLTFLoader's: textures 0 and 1 name shared pictures, 2 is one the file holds; it loads what the image's address says. */
const parserOf = (first = FIRST) => {
  const loads: string[] = [];
  const images: { uri?: string }[] = [{ uri: uriOf(first) }, { uri: uriOf(SECOND) }, {}];
  const parser: ModelParser = {
    json: { images, textures: [{ extensions: { EXT_texture_webp: { source: 0 } } }, { source: 1 }, { source: 2 }] },
    getDependency: async (_, index) => {
      const uri = images[index].uri;
      if (uri?.startsWith('..')) throw new Error('404');
      loads.push(`${index} ${uri ? await (await fetch(uri)).text() : 'its own'}`);
      return new THREE.Texture();
    },
  };
  return { parser, loads };
};

const storeOf = () => {
  const asked: string[][] = [];
  return { asked, get: async (ids: string[]) => {
    asked.push(ids);
    return new Map(ids.filter(id => id !== GONE).map(id => [id, new Blob([id])]));
  } };
};

describe('sharedTextures', () => {
  it('asks for all the pictures a model names at once, and the loader makes its textures from them', async () => {
    const store = storeOf();
    const { parser, loads } = parserOf();
    const load = sharedTextures(parser, store);

    await Promise.all([load(0), load(1), load(2)]);
    await load(0).catch(() => undefined);

    expect(store.asked).toEqual([[FIRST, SECOND]]);
    expect(loads.slice(0, 3).sort((a, b) => a.localeCompare(b))).toEqual([`0 ${FIRST}`, `1 ${SECOND}`, '2 its own']);
  });

  it('asks the store for nothing when the model holds what is asked of it', async () => {
    const store = storeOf();
    const { parser, loads } = parserOf();

    await sharedTextures(parser, store)(2);

    expect(store.asked).toEqual([]);
    expect(loads).toEqual(['2 its own']);
  });

  it('loads a model without pictures or textures as the loader does', async () => {
    const parser: ModelParser = { json: {}, getDependency: async () => new THREE.Texture() };

    await expectAsync(sharedTextures(parser, storeOf())(0)).toBeResolved();
  });

  it('fails for a picture that is gone: the caller keeps the baked look', async () => {
    await expectAsync(sharedTextures(parserOf(GONE).parser, storeOf())(0)).toBeRejected();
  });
});

import { createPictureStore, MOST_KEPT, PACK_SIZE, unpack } from './pictureStore';

const idOf = (n: number) => n.toString(16).padStart(32, '0');
const bytesOf = async (picture: Blob) => [...new Uint8Array(await picture.arrayBuffer())];

/** The server: picture n is the one byte n (n < 256); those of `gone` it has no more. */
const server = (gone: string[] = []) => {
  const asked: string[][] = [];
  const fetching = async (url: string) => {
    const ids = url.split('ids=')[1].split(',');
    asked.push(ids);
    return new Response(new Uint8Array(ids.flatMap(id => (gone.includes(id) ? [0, 0, 0, 0] : [1, 0, 0, 0, Number.parseInt(id, 16) % 256]))));
  };
  return { asked, fetching };
};

/** A browser's store in memory. */
const fakeCache = () => {
  const kept = new Map<string, Response>();
  return {
    kept,
    cache: {
      match: async (key: string) => kept.get(key)?.clone(),
      put: async (key: string, value: Response) => { kept.set(key, value); },
      keys: async () => [...kept.keys()],
      delete: async (key: string) => kept.delete(key),
    } as unknown as Cache,
  };
};
const settled = () => new Promise(resolve => setTimeout(resolve));

describe('pictureStore', () => {
  it('reads a pack: each picture by its length, one that is gone left out', async () => {
    const found = unpack(['a', 'b', 'c'], new Uint8Array([2, 0, 0, 0, 7, 8, 0, 0, 0, 0, 1, 0, 0, 0, 9]).buffer);

    expect([...found.keys()]).toEqual(['a', 'c']);
    expect(await bytesOf(found.get('a')!)).toEqual([7, 8]);
    expect(await bytesOf(found.get('c')!)).toEqual([9]);
  });

  it('asks for the pictures of a model in one request, and splits only what does not fit in one', async () => {
    const { asked, fetching } = server();
    const store = createPictureStore(fetching, async () => null);

    const found = await store.get(Array.from({ length: PACK_SIZE + 1 }, (_, i) => idOf(i)));

    expect(asked.map(ids => ids.length)).toEqual([PACK_SIZE, 1]);
    expect(found.size).toBe(PACK_SIZE + 1);
    expect(await bytesOf(found.get(idOf(5))!)).toEqual([5]);
  });

  it('asks once for a picture two models loading together both show', async () => {
    const { asked, fetching } = server();
    const store = createPictureStore(fetching, async () => null);

    const [first, second] = await Promise.all([store.get([idOf(1), idOf(2), idOf(1)]), store.get([idOf(2), idOf(3)])]);

    expect(asked).toEqual([[idOf(1), idOf(2)], [idOf(3)]]);
    expect([...first.keys()]).toEqual([idOf(1), idOf(2)]);
    expect([...second.keys()]).toEqual([idOf(2), idOf(3)]);
  });

  it('keeps each picture in the browser, and asks for none it has', async () => {
    const { asked, fetching } = server();
    const { cache } = fakeCache();
    await createPictureStore(fetching, async () => cache).get([idOf(1)]);
    await settled();

    const later = await createPictureStore(fetching, async () => cache).get([idOf(1), idOf(2)]);

    expect(asked).toEqual([[idOf(1)], [idOf(2)]]);
    expect(await bytesOf(later.get(idOf(1))!)).toEqual([1]);
  });

  it('lets go of the pictures kept first when the browser has too many', async () => {
    const { fetching } = server();
    const { cache, kept } = fakeCache();
    for (let i = 0; i < MOST_KEPT; i++) kept.set('old' + i, new Response());

    await createPictureStore(fetching, async () => cache).get([idOf(1), idOf(2)]);
    await settled();

    expect(kept.size).toBe(MOST_KEPT);
    expect(kept.has('old1')).toBeFalse();
    expect(kept.has('/api/spartan-pictures/' + idOf(2))).toBeTrue();
  });

  it('still gives the pictures when the browser has no room to keep them', async () => {
    const { fetching } = server();
    const { cache } = fakeCache();
    cache.put = () => Promise.reject(new Error('full'));

    expect((await createPictureStore(fetching, async () => cache).get([idOf(1)])).size).toBe(1);
  });

  it('leaves out one the server no longer has', async () => {
    const { fetching } = server([idOf(2)]);

    expect([...(await createPictureStore(fetching, async () => null).get([idOf(1), idOf(2)])).keys()]).toEqual([idOf(1)]);
  });

  it('fails when the server does, and asks again the next time', async () => {
    let fail = true;
    const { fetching } = server();
    const store = createPictureStore(async url => (fail ? new Response(null, { status: 503 }) : fetching(url)), async () => null);

    await expectAsync(store.get([idOf(1)])).toBeRejectedWithError(/503/);
    fail = false;
    expect((await store.get([idOf(1)])).size).toBe(1);
  });
});

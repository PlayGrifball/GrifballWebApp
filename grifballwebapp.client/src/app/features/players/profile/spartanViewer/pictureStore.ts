/**
 * The pictures the rendered Spartans share (their armor coatings': a wear pattern, a part's masks), by id. The id is of a
 * picture's content, so one is never asked for twice: the browser keeps each for good, whichever player's model named it.
 */

const CACHE = 'spartan-pictures';
/** The most pictures one request names (the server's limit). */
export const PACK_SIZE = 100;
/** The most pictures the browser keeps; past it, those kept first go. About 150 kB each. */
export const MOST_KEPT = 2000;

const address = (id: string) => '/api/spartan-pictures/' + id;
const packAddress = (ids: string[]) => '/api/spartan-pictures?ids=' + ids.join(',');

/** The pictures of a pack: for each id asked for, in order, its length (four bytes, little endian) and its bytes; no length for one that is gone. */
export const unpack = (ids: string[], pack: ArrayBuffer): Map<string, Blob> => {
  const found = new Map<string, Blob>();
  const view = new DataView(pack);
  let at = 0;
  for (const id of ids) {
    const length = view.getInt32(at, true);
    at += 4;
    if (length > 0) found.set(id, new Blob([pack.slice(at, at + length)]));
    at += length;
  }
  return found;
};

export interface PictureStore {
  /** The pictures with these ids; without those the server no longer has. */
  get(ids: string[]): Promise<Map<string, Blob>>;
}

/** The browser's own store of files; none without one (a page not served over HTTPS), or when it refuses (private browsing). */
const openCache = async (): Promise<Cache | null> => {
  try {
    return typeof caches === 'undefined' ? null : await caches.open(CACHE);
  } catch {
    return null;
  }
};

export const createPictureStore = (fetching: (url: string) => Promise<Response> = url => fetch(url), opening = openCache): PictureStore => {
  /** Pictures on their way: models that load together ask for many of the same. */
  const coming = new Map<string, Promise<Blob | null>>();
  let cache: Promise<Cache | null> | null = null;

  const fetchPack = async (ids: string[]): Promise<Map<string, Blob>> => {
    const response = await fetching(packAddress(ids));
    if (!response.ok) throw new Error(`The Spartans' pictures did not load: ${response.status}`);
    return unpack(ids, await response.arrayBuffer());
  };

  const keep = async (store: Cache, pictures: Map<string, Blob>) => {
    try {
      for (const [id, picture] of pictures) await store.put(address(id), new Response(picture));
      const kept = await store.keys();
      for (const old of kept.slice(0, Math.max(0, kept.length - MOST_KEPT))) await store.delete(old);
    } catch {
      // No room left: they are fetched again the next time
    }
  };

  /** The pictures not kept yet, fetched in packs. */
  const load = async (ids: string[]): Promise<Map<string, Blob>> => {
    cache ??= opening();
    const store = await cache;
    const found = new Map<string, Blob>();
    if (store) await Promise.all(ids.map(async id => {
      const kept = await store.match(address(id));
      if (kept) found.set(id, await kept.blob());
    }));
    const missing = ids.filter(id => !found.has(id));
    const packs = Array.from({ length: Math.ceil(missing.length / PACK_SIZE) }, (_, i) => missing.slice(i * PACK_SIZE, (i + 1) * PACK_SIZE));
    for (const fetched of await Promise.all(packs.map(fetchPack))) {
      for (const [id, picture] of fetched) found.set(id, picture);
      if (store) void keep(store, fetched);
    }
    return found;
  };

  return {
    async get(ids) {
      const asked = [...new Set(ids)];
      const fresh = asked.filter(id => !coming.has(id));
      if (fresh.length > 0) {
        const loading = load(fresh);
        for (const id of fresh) {
          const picture = loading.then(found => found.get(id) ?? null);
          coming.set(id, picture);
          const done = () => coming.delete(id);
          picture.then(done, done);
        }
      }
      const found = await Promise.all(asked.map(async id => [id, await coming.get(id)!] as const));
      return new Map(found.filter((entry): entry is [string, Blob] => entry[1] !== null));
    },
  };
};

/** The page's one store. */
export const pictureStore = createPictureStore();

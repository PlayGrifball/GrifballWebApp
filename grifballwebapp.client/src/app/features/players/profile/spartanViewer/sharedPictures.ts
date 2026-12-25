/**
 * One set of the coatings' pictures for a whole scene. Eight Spartans wear much the same pictures (the game's masks and
 * swatches, the empty mask above all), and each body had arrays of its own: twice the graphics memory. Here pictures of
 * one kind and size are the layers of one array, each once, known by its very pixels (a hash of them), whoever wears it.
 *
 * Spartans arrive one by one, so an array grows: a larger one is made beside it, with room for some more, and the graphics
 * card copies the layers over, a few at a time so the page goes on. It takes the old one's place in one step, in the
 * uniform every material shares. A picture nobody wears any more keeps its layer until another needs it.
 */
type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type ArrayTexture = InstanceType<Three['DataArrayTexture']>;
type Pixels = Uint8Array | Uint8ClampedArray;

/** How an array's pictures are read: what must be the same for two to be layers of one. */
export type ReadAs = Pick<Texture, 'wrapS' | 'wrapT' | 'anisotropy'>;
/** Pictures with their layers in the scene's array: `uniform` is the array's, now and after it grew. */
export interface Placed { uniform: { value: Texture }, layers: readonly number[], release(): void }
export interface SharedPictures {
  /** Gives pictures of one kind and size their layers. Null when the array has no room left for them, or the scene is gone. */
  place(kind: string, size: { width: number, height: number }, as: ReadAs, pictures: readonly (() => Pixels)[]): Promise<Placed | null>;
  /** What the arrays take of the graphics card's memory. */
  megabytes(): number;
  dispose(): void;
}

/** The part of three.js's renderer this asks for: a test's stand-in has none of it. */
interface Renderer {
  copyTextureToTexture(from: Texture, to: Texture, region: unknown, position: unknown, fromLevel: number, toLevel: number): void;
  initTexture(texture: Texture): void;
  getContext(): WebGL2RenderingContext;
}
interface Shelf { width: number, height: number, uniform: { value: ArrayTexture }, keys: string[], uses: number[], layerOf: Map<string, number> }

/** The room a new array has over what it is made for. */
const ROOM_BYTES = 8 * 1048576;
/** How much is sent to the graphics card, or copied there, before the page has its turn, and how long pictures are read for (ms). */
const SEND_BYTES = 8 * 1048576, COPY_BYTES = 64 * 1048576, READ_MS = 8;
/** The longest the card is waited for before more is sent, in ms. */
const CARD_MS = 2000;

const pause = (ms = 0) => new Promise<void>(resolve => { setTimeout(resolve, ms); });
/** With its smaller copies. */
const layerBytes = ({ width, height }: { width: number, height: number }) => width * height * 4 * 4 / 3;

let alone = 0;
/** What a picture is known by. A page without the browser's hashes (not on https) shares none. */
const keyOf = async (pixels: Pixels): Promise<string> => {
  const hashes = globalThis.crypto?.subtle as SubtleCrypto | undefined;
  if (!hashes) return `alone ${alone++}`;
  return new Uint32Array(await hashes.digest('SHA-256', pixels as BufferSource)).join();
};

/** The scene's pictures; null for a renderer that cannot copy between textures. `room` is what a new array has over, in bytes; what is
 * sent to the graphics card is sent in a `turn` at it, the pictures read and known before. */
export function sharedPictures(THREE: Three, given: unknown, room = ROOM_BYTES, turn: <T>(work: () => Promise<T>) => Promise<T> = work => work()): SharedPictures | null {
  const renderer = given as Renderer, asked = given as Partial<Renderer> | undefined;
  if (![asked?.copyTextureToTexture, asked?.initTexture, asked?.getContext].every(f => typeof f === 'function')) return null;
  const shelves = new Map<string, Shelf>();
  let gone = false, broken = false, last: Promise<unknown> = Promise.resolve(), limit = 0;

  /**
   * Goes on once the graphics card has done with what it was sent, or after a while all the same. Sent faster than it takes
   * them in, pictures pile up, and the page then stands still in the middle of a frame until they are through.
   */
  const caughtUp = async () => {
    const gl = renderer.getContext(), fence = gl.fenceSync?.(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
    if (fence) gl.flush();
    await pause();
    for (let waited = 0; fence && !gone && waited < CARD_MS && gl.getSyncParameter(fence, gl.SYNC_STATUS) !== gl.SIGNALED; waited += 5) await pause(5);
    if (fence) gl.deleteSync(fence);
  };

  /** One after another: two Spartans arriving together must not make the same array larger at once. */
  const inTurn = <T>(work: () => Promise<T>): Promise<T> => {
    const mine = last.then(work);
    last = mine.catch(() => undefined);
    return mine;
  };

  /** An array with nothing in it yet, on the graphics card. */
  const arrayOf = ({ width, height }: { width: number, height: number }, depth: number, as: ReadAs): ArrayTexture => {
    const array = new THREE.DataArrayTexture(null, width, height, depth);
    Object.assign(array, { wrapS: as.wrapS, wrapT: as.wrapT, anisotropy: as.anisotropy, minFilter: THREE.LinearMipmapLinearFilter, magFilter: THREE.LinearFilter });
    // Room for the smaller copies, which each layer brings along: making them anew for the whole array would take a while
    array.mipmaps = Array.from({ length: levelsOf(width, height) }, () => ({})) as never;
    array.generateMipmaps = false;
    array.source.dataReady = false;
    array.needsUpdate = true;
    renderer.initTexture(array);
    return array;
  };
  const letGo = (array: Texture) => {
    array.dispose();
    // Whoever still holds it (the shaders' maker lists a Spartan's pictures) does not bring it back
    array.version = 0;
  };

  /** Copies layers with their smaller copies, on the graphics card. */
  const copy = (from: Texture, to: ArrayTexture, { width, height }: Shelf, layer: number, count: number, source = layer) => {
    for (let level = 0; level < levelsOf(width, height); level++) {
      const region = new THREE.Box3(new THREE.Vector3(0, 0, source), new THREE.Vector3(Math.max(1, width >> level), Math.max(1, height >> level), source + count));
      renderer.copyTextureToTexture(from, to, region, new THREE.Vector3(0, 0, layer), level, level);
    }
  };
  const slice = (shelf: Shelf, bytes: number) => Math.max(1, Math.floor(bytes / layerBytes(shelf)));

  /** A larger array holding what the shelf's holds. */
  const larger = async (shelf: Shelf, had: number, as: ReadAs): Promise<ArrayTexture> => {
    const depth = Math.min(limit, shelf.keys.length + Math.max(1, Math.floor(room / layerBytes(shelf))));
    const made = arrayOf(shelf, depth, as), step = slice(shelf, COPY_BYTES);
    for (let layer = 0; layer < had && !gone; layer += step) {
      await caughtUp();
      copy(shelf.uniform.value, made, shelf, layer, Math.min(step, had - layer));
    }
    return made;
  };

  /** A picture's pixels into a layer, by way of a texture of its own, which has its smaller copies made. */
  const write = (to: ArrayTexture, shelf: Shelf, layer: number, pixels: Pixels) => {
    const { width, height } = shelf, texture = new THREE.DataTexture(new Uint8Array(pixels.buffer as ArrayBuffer, pixels.byteOffset, pixels.byteLength), width, height);
    texture.minFilter = THREE.LinearMipmapLinearFilter;
    texture.generateMipmaps = texture.needsUpdate = true;
    renderer.initTexture(texture);
    copy(texture, to, shelf, layer, 1, 0);
    texture.dispose();
  };

  /** The layer for a new picture: one never used, else one nobody's picture is in, else the next of a larger array. */
  const layerFor = (shelf: Shelf, key: string): void => {
    const free = shelf.keys.length < shelf.uniform.value.image.depth ? -1 : shelf.uses.indexOf(0), layer = free < 0 ? shelf.keys.length : free;
    if (free >= 0) shelf.layerOf.delete(shelf.keys[free]);
    shelf.keys[layer] = key;
    shelf.uses[layer] = 0;
    shelf.layerOf.set(key, layer);
  };

  /** Puts the pictures that have no layer yet in theirs; false when there is no room. */
  const add = async (shelf: Shelf, fresh: ReadonlyMap<string, Pixels>, used: (key: string) => void, as: ReadAs): Promise<boolean> => {
    if (gone || broken) return false;
    // Those that came meanwhile are held first, or a missing one could take their layer
    const missing = [...fresh.keys()].filter(key => !shelf.layerOf.has(key));
    for (const key of fresh.keys()) if (shelf.layerOf.has(key)) used(key);
    if (missing.length > limit - shelf.keys.length + shelf.uses.filter(count => count === 0).length) return false;
    const had = shelf.keys.length, depth = shelf.uniform.value.image.depth;
    for (const key of missing) {
      layerFor(shelf, key);
      used(key);
    }
    const old = shelf.uniform.value, to = shelf.keys.length > depth ? await larger(shelf, had, as) : old;
    let since = 0;
    for (const key of missing) {
      if (gone) return false;
      write(to, shelf, shelf.layerOf.get(key)!, fresh.get(key)!);
      if (++since % slice(shelf, SEND_BYTES) === 0) await caughtUp();
    }
    if (missing.length > 0) await caughtUp();
    if (gone) return false;
    if (to !== old) {
      shelf.uniform.value = to;
      letGo(old);
    }
    return true;
  };

  return {
    async place(kind, { width, height }, as, pictures) {
      if (gone || broken) return null;
      limit ||= renderer.getContext().getParameter(WebGL2RenderingContext.MAX_ARRAY_TEXTURE_LAYERS) as number;
      const name = [kind, width, height, as.wrapS, as.wrapT, as.anisotropy].join();
      let shelf = shelves.get(name);
      if (!shelf) {
        shelf = { width, height, uniform: { value: new THREE.DataArrayTexture(null, width, height, 0) }, keys: [], uses: [], layerOf: new Map() };
        shelves.set(name, shelf);
      }
      /** Whether all have come meanwhile: there is nothing to send. */
      const known = (pixels: ReadonlyMap<string, Pixels>) => [...pixels.keys()].every(key => mine.layerOf.has(key));
      const mine = shelf, asked: Promise<string>[] = [], read: Pixels[] = [], fresh = new Map<string, Pixels>(), { use, release } = hold(mine);
      let from = performance.now();
      for (const picture of pictures) {
        const pixels = picture();
        read.push(pixels);
        // Not waited for one by one: each would wait for a frame
        asked.push(keyOf(pixels));
        if (performance.now() - from < READ_MS) continue;
        await pause();
        from = performance.now();
      }
      const keys = await Promise.all(asked);
      // Held from here on, or another Spartan's could take a layer before this one's turn
      keys.forEach((key, at) => {
        if (mine.layerOf.has(key)) use(key);
        else fresh.set(key, read[at]);
      });
      read.length = 0;
      // In turn even with nothing to add: another's may be on their way into the array this very moment
      const placed = await inTurn(() => (known(fresh) ? add(mine, fresh, use, as) : turn(() => add(mine, fresh, use, as)))).catch(() => {
        // An array may be left half made: from here on each body has arrays of its own
        broken = true;
        return false;
      });
      if (!placed) {
        release();
        return null;
      }
      return { uniform: mine.uniform, layers: keys.map(key => mine.layerOf.get(key)!), release };
    },
    megabytes: () => [...shelves.values()].reduce((sum, shelf) => sum + layerBytes(shelf) * shelf.uniform.value.image.depth, 0) / 1048576,
    dispose() {
      gone = true;
      for (const { uniform } of shelves.values()) letGo(uniform.value);
    },
  };
}

/**
 * Keeps the layers of the pictures it is told of from being given to others, until they are released. Made apart: what
 * releases them lives as long as a Spartan does, and would keep all that placing them knew, the pictures' pixels too.
 */
function hold(shelf: Shelf) {
  const held = new Set<string>();
  return {
    use: (key: string) => {
      if (held.has(key)) return;
      held.add(key);
      shelf.uses[shelf.layerOf.get(key)!]++;
    },
    release: () => {
      for (const key of held) shelf.uses[shelf.layerOf.get(key)!]--;
      held.clear();
    },
  };
}

/** How many sizes a picture has, down to one pixel. */
const levelsOf = (width: number, height: number): number => Math.floor(Math.log2(Math.max(width, height))) + 1;

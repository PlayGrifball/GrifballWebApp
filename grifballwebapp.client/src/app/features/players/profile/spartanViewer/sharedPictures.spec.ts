import * as THREE from 'three';
import { sharedPictures } from './sharedPictures';

describe('sharedPictures', () => {
  const as = { wrapS: THREE.RepeatWrapping, wrapT: THREE.RepeatWrapping, anisotropy: 1 } as const, size = { width: 4, height: 2 };
  const picture = (color: number) => () => new Uint8Array(4 * 2 * 4).fill(color);

  /** A graphics card that keeps only what is in each array's layers (by the first byte of their largest copy) and may hold so many. */
  function card(limit = 256) {
    const holds = new Map<THREE.Texture, number[]>(), refused = { copies: false };
    const renderer = {
      initTexture: (texture: THREE.Texture) => {
        const { data, depth } = texture.image as { data: Uint8Array | null, depth?: number };
        holds.set(texture, data ? [data[0]] : new Array<number>(depth!).fill(-1));
        texture.addEventListener('dispose', () => { holds.delete(texture); });
      },
      copyTextureToTexture: (from: THREE.Texture, to: THREE.Texture, { min, max }: THREE.Box3, at: THREE.Vector3, level: number) => {
        if (refused.copies) throw new Error('no more');
        if (level === 0) for (let k = 0; k < max.z - min.z; k++) holds.get(to)![at.z + k] = holds.get(from)![min.z + k];
        expect([max.x, max.y]).toEqual([Math.max(1, 4 >> level), Math.max(1, 2 >> level)]);
      },
      getContext: () => ({ getParameter: () => limit }),
    };
    return { holds, refused, renderer };
  }

  it('is not there for a renderer that cannot copy', () => {
    expect(sharedPictures(THREE, {})).toBeNull();
    expect(sharedPictures(THREE, undefined)).toBeNull();
  });

  it('has each picture once, and moves them to a larger array when one more comes', async () => {
    const { holds, renderer } = card(), pictures = sharedPictures(THREE, renderer, 0)!;
    const [one, two] = await Promise.all([pictures.place('mask', size, as, [1, 2, 1].map(picture)), pictures.place('mask', size, as, [2, 3].map(picture))]);

    expect(one!.uniform).toBe(two!.uniform);
    const shown = (layers: readonly number[]) => layers.map(layer => holds.get(one!.uniform.value)![layer]);
    expect(shown(one!.layers)).toEqual([1, 2, 1]);
    expect(shown(two!.layers)).toEqual([2, 3]);
    expect(new Set([...one!.layers, ...two!.layers]).size).toBe(3);
    // Another kind or size has its own; only the arrays now in use are left on the card
    const other = await pictures.place('bump', size, as, [picture(1)]);
    expect(other!.uniform).not.toBe(one!.uniform);
    expect(holds.size).toBe(2);
    pictures.dispose();
    expect(holds.size).toBe(0);
    expect(await pictures.place('mask', size, as, [picture(1)])).toBeNull();
  });

  it('keeps what nobody wears until its layer is needed', async () => {
    const { holds, renderer } = card(2), pictures = sharedPictures(THREE, renderer, 0)!;
    const one = (await pictures.place('mask', size, as, [picture(1), picture(2)]))!;
    // Full, and all of it worn
    expect(await pictures.place('mask', size, as, [picture(3)])).toBeNull();
    one.release();
    one.release();
    const again = (await pictures.place('mask', size, as, [picture(2)]))!;
    const next = (await pictures.place('mask', size, as, [picture(3)]))!;

    expect(again.layers).toEqual([one.layers[1]]);
    expect(next.layers).toEqual([one.layers[0]]);
    expect(holds.get(next.uniform.value)).toEqual([3, 2]);
  });

  it('gives no more layers once the card refused', async () => {
    const { refused, renderer } = card(), pictures = sharedPictures(THREE, renderer)!;
    refused.copies = true;
    expect(await pictures.place('mask', size, as, [picture(1)])).toBeNull();
    refused.copies = false;
    expect(await pictures.place('mask', size, as, [picture(1)])).toBeNull();
  });

  it('shares nothing on a page without the browser\'s hashes', async () => {
    const { renderer } = card(), pictures = sharedPictures(THREE, renderer)!;
    spyOnProperty(globalThis.crypto, 'subtle').and.returnValue(undefined as never);
    expect(new Set((await pictures.place('mask', size, as, [picture(1), picture(1)]))!.layers).size).toBe(2);
  });
});

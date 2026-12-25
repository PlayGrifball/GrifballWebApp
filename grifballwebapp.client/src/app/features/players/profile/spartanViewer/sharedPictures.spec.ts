import * as THREE from 'three';
import { sharedPictures } from './sharedPictures';

describe('sharedPictures', () => {
  const as = { wrapS: THREE.RepeatWrapping, wrapT: THREE.RepeatWrapping, anisotropy: 1 } as const, size = { width: 4, height: 2 };
  const picture = (color: number) => () => new Uint8Array(4 * 2 * 4).fill(color);

  /** A graphics card that keeps only what is in each array's layers (by the first byte of their largest copy) and may hold so many. */
  function card(limit = 256, { width, height } = size, onCopy: () => void = () => undefined) {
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
        expect([max.x, max.y]).toEqual([Math.max(1, width >> level), Math.max(1, height >> level)]);
        if (level === 0) onCopy();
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

  // So large that each copy, and each picture sent, is a turn of its own (the stand-in card only asks for their first byte)
  const large = { width: 4096, height: 4096 };

  it('makes a large array larger one layer after another, the page going on between them', async () => {
    const { holds, renderer } = card(256, large), pictures = sharedPictures(THREE, renderer, 0)!;
    const one = (await pictures.place('mask', large, as, [1, 2].map(picture)))!;
    let turns = 0;
    const counting = setInterval(() => { turns++; });
    const two = (await pictures.place('mask', large, as, [3, 4].map(picture)))!;
    clearInterval(counting);

    expect([...one.layers, ...two.layers].map(layer => holds.get(two.uniform.value)![layer])).toEqual([1, 2, 3, 4]);
    expect(turns).toBeGreaterThan(0);
  });

  it('leaves off where it is when the scene goes', async () => {
    let copies = 0;
    const { renderer } = card(256, large, () => { if (++copies === 3) pictures.dispose(); }), pictures = sharedPictures(THREE, renderer, 0)!;
    expect(await pictures.place('mask', large, as, [1, 2].map(picture))).not.toBeNull();
    // There is room for one more: two need a larger array, and the third copy is the first into it
    expect(await pictures.place('mask', large, as, [3, 4].map(picture))).toBeNull();
    expect(copies).toBe(3);
  });

  it('reads many pictures in turns with the page, and holds one that is worn twice once', async () => {
    let now = 0;
    spyOn(performance, 'now').and.callFake(() => now += 10);
    const { renderer } = card(1), pictures = sharedPictures(THREE, renderer, 0)!;
    const one = (await pictures.place('mask', size, as, [picture(1)]))!, two = (await pictures.place('mask', size, as, [1, 1].map(picture)))!;
    expect(two.layers).toEqual([one.layers[0], one.layers[0]]);
    one.release();
    expect(await pictures.place('mask', size, as, [picture(2)])).withContext('still worn').toBeNull();
    two.release();
    expect(await pictures.place('mask', size, as, [picture(2)])).withContext('free').not.toBeNull();
  });

  it('sends in a turn at the card, after the pictures are read, and asks for none where all are there', async () => {
    const { holds, renderer } = card(), waiting: (() => void)[] = [];
    let read = 0;
    const turn = async <T>(work: () => Promise<T>) => { await new Promise<void>(go => { waiting.push(go); }); return work(); };
    const pictures = sharedPictures(THREE, renderer, 0, turn)!, counted = (color: number) => () => { read++; return picture(color)(); };
    const coming = pictures.place('mask', size, as, [1, 2].map(counted));
    for (let i = 0; i < 50 && waiting.length === 0; i++) await new Promise(resolve => { setTimeout(resolve, 5); });
    expect([read, holds.size]).withContext('read, nothing sent').toEqual([2, 0]);

    waiting.shift()!();
    const one = (await coming)!;
    expect(one.layers.map(layer => holds.get(one.uniform.value)![layer])).toEqual([1, 2]);
    expect((await pictures.place('mask', size, as, [picture(2)]))!.layers).toEqual([one.layers[1]]);
    expect(waiting).toEqual([]);
  });

  it('sends no more before the card has taken in what it was sent', async () => {
    let looks = 0, sent = 0;
    const { holds, renderer } = card(256, large, () => { sent++; }), asked: number[] = [];
    renderer.getContext = (() => ({
      getParameter: () => 256, SYNC_GPU_COMMANDS_COMPLETE: 1, SYNC_STATUS: 2, SIGNALED: 3, flush: () => undefined, deleteSync: () => undefined,
      fenceSync: () => { looks = 0; asked.push(sent); return {}; }, getSyncParameter: () => (++looks < 3 ? 0 : 3),
    })) as never;
    const placed = (await sharedPictures(THREE, renderer, 0)!.place('mask', large, as, [1, 2, 3].map(picture)))!;
    // Asked after each of the three (each more than is sent at a time), and before they are shown
    expect(asked).toEqual([1, 2, 3, 3]);
    expect(placed.layers.map(layer => holds.get(placed.uniform.value)![layer])).toEqual([1, 2, 3]);
  });
});

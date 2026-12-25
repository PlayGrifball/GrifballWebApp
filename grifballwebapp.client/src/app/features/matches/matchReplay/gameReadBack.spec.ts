import { readBack } from './gameReadBack';

describe('readBack', () => {
  /** A graphics card that is done when the test says, and what it was asked for. */
  const card = () => {
    const state = { done: false, lost: false, fences: true, asked: [] as string[] };
    const said = (name: string) => () => { state.asked.push(name); };
    const gl = {
      PIXEL_PACK_BUFFER: 1, STREAM_READ: 2, RGBA: 3, UNSIGNED_BYTE: 4, SYNC_GPU_COMMANDS_COMPLETE: 5, SYNC_STATUS: 6, SIGNALED: 7,
      createBuffer: () => { state.asked.push('create'); return {}; },
      bindBuffer: () => undefined, bufferData: said('room'), deleteBuffer: said('delete'), readPixels: said('read'), flush: said('flush'), deleteSync: said('fence gone'),
      getBufferSubData: (_target: number, _from: number, to: Uint8Array) => { state.asked.push('fetch'); to.fill(9); },
      fenceSync: () => (state.fences ? {} : null), getSyncParameter: () => (state.done ? 7 : 0), isContextLost: () => state.lost,
    };
    return { state, reads: readBack({ getContext: () => gl }, 2, 1)!, come: jasmine.createSpy('come') };
  };

  it('fetches the picture at the first look at which the card is done, each into a buffer of its own', () => {
    const { state, reads, come } = card();
    reads.look();
    for (let turn = 1; turn <= 3; turn++) {
      state.done = false;
      reads.ask(come);
      reads.look();
      expect(come).withContext('not done yet').toHaveBeenCalledTimes(turn - 1);
      state.done = true;
      reads.look();
      reads.look();
      expect(come).toHaveBeenCalledTimes(turn);
    }
    expect(come.calls.mostRecent().args).toEqual([new Uint8Array(8).fill(9)]);
    expect(state.asked).toEqual([1, 2, 3].flatMap(() => ['create', 'room', 'read', 'fence gone', 'fetch', 'delete']));
    reads.dispose();
    expect(state.asked).withContext('none left to let go of').toHaveSize(18);
  });

  it('settles without frames too, at once when none is underway', async () => {
    const { state, reads, come } = card();
    await reads.settled();
    expect(state.asked).toEqual([]);
    reads.ask(come);
    const settled = reads.settled();
    state.done = true;
    await settled;
    expect(come).toHaveBeenCalledTimes(1);
  });

  it('says so when a picture cannot be had, and nothing once it is let go of', () => {
    const { state, reads, come } = card();
    state.fences = false;
    reads.ask(come);
    expect(come.calls.allArgs()).toEqual([[null]]);
    state.fences = true;
    reads.ask(come);
    state.lost = true;
    reads.look();
    expect(come.calls.allArgs()).toEqual([[null], [null]]);
    expect(state.asked).not.toContain('fetch');

    state.lost = false;
    state.done = true;
    reads.ask(come);
    reads.dispose();
    reads.look();
    expect(come).toHaveBeenCalledTimes(2);
    const times = (name: string) => state.asked.filter(asked => asked === name).length;
    expect(times('delete')).toBe(times('create'));
  });

  it('reads what three.js\'s own reading does, where the browser can draw WebGL', async () => {
    if (!document.createElement('canvas').getContext('webgl2')) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    try {
      const target = new THREE.WebGLRenderTarget(3, 2), reads = readBack(renderer, 3, 2)!;
      for (const color of ['#ff8000', '#204060']) {
        renderer.setRenderTarget(target);
        renderer.setClearColor(color);
        renderer.render(new THREE.Scene(), new THREE.PerspectiveCamera());
        const theirs = new Uint8Array(3 * 2 * 4), ours: (number[] | null)[] = [];
        reads.ask(pixels => { ours.push(pixels && [...pixels]); });
        await reads.settled();
        renderer.readRenderTargetPixels(target, 0, 0, 3, 2, theirs);
        expect(ours).withContext(color).toEqual([[...theirs]]);
        expect(theirs.some(value => value > 0)).toBeTrue();
      }
      expect(renderer.getContext().getError()).toBe(0);
      reads.dispose();
      target.dispose();
    } finally {
      renderer.forceContextLoss();
      renderer.dispose();
    }
  });

  it('is not there for a renderer that is not WebGL 2\'s', () => {
    for (const renderer of [null, {}, { getContext: () => ({ fenceSync: () => null }) }]) expect(readBack(renderer, 1, 1)).toBeNull();
  });
});

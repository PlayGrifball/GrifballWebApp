import { cardTimer, CARD_EVERY, gameScale, SCALES } from './gameScale';

describe('gameScale', () => {
  /** Plays `seconds` of frames `every` ms, the page busy with each for `page` ms and the graphics card for `card`. */
  const player = () => {
    const scale = gameScale();
    let now = 1000;
    return {
      scale,
      wait: (ms: number) => { now += ms; },
      play: (seconds: number, every: number, page: number, card: number | null) => {
        const seen: number[] = [];
        for (const end = now + seconds * 1000; now < end; now += every) {
          if (card !== null) scale.card(card);
          scale.frame(now, page);
          if (scale.value !== seen.at(-1)) seen.push(scale.value);
        }
        return seen;
      },
    };
  };

  it('goes down a step at a time to three quarters while the graphics card holds the frames under 50 a second', () => {
    const { scale, play } = player();

    expect(SCALES).toEqual([1, 0.85, 0.75]);
    expect(play(2.5, 40, 18, 33)).toEqual([1]);
    expect(play(1, 40, 18, 33)).toEqual([1, 0.85]);
    expect(play(30, 30, 18, 24)).toEqual([0.85, 0.75]);
    expect(scale.value).toBe(0.75);
  });

  it('stays whole where it would gain nothing: smooth, held up by the page, or the card\'s time not known', () => {
    expect(player().play(30, 18, 8, 17)).toEqual([1]);
    expect(player().play(30, 40, 33, 34)).toEqual([1]);
    expect(player().play(30, 40, 18, 12)).toEqual([1]);
    expect(player().play(30, 40, 18, null)).toEqual([1]);
  });

  it('does not judge a stretch that was broken off: something loading, a seek, a hidden tab', () => {
    const { scale, play, wait } = player();
    for (let i = 0; i < 8; i++) {
      expect(play(2.5, 40, 18, 33)).toEqual([1]);
      if (i % 2) scale.pause();
      else wait(5000);
    }
  });

  it('comes back up only after half a minute in which the whole picture would have fitted, and for good only once', () => {
    const { scale, play } = player();
    play(7, 40, 18, 33);
    expect(scale.value).toBe(0.75);
    // 13 ms at three quarters would be 17 at 85%
    expect(play(60, 17, 8, 13)).toEqual([0.75]);
    expect(play(25, 17, 8, 8)).toEqual([0.75]);
    expect(play(10, 17, 8, 8)).toEqual([0.75, 0.85]);
    expect(play(40, 17, 8, 9)).toEqual([0.85, 1]);
    // It does not hold: down again, and there it stays
    expect(play(7, 40, 18, 33)).toEqual([1, 0.85, 0.75]);
    expect(play(300, 17, 8, 5)).toEqual([0.75]);
  });
});

describe('cardTimer', () => {
  const context = (disjoint = false) => {
    const calls: string[] = [], ready = new Set<object>();
    return {
      calls, ready,
      QUERY_RESULT_AVAILABLE: 1, QUERY_RESULT: 2,
      getExtension: () => ({ TIME_ELAPSED_EXT: 3, GPU_DISJOINT_EXT: 4 }),
      createQuery: () => ({}),
      beginQuery: () => calls.push('begin'),
      endQuery: () => calls.push('end'),
      deleteQuery: () => calls.push('delete'),
      getParameter: () => disjoint,
      getQueryParameter: (query: object, what: number) => (what === 1 ? ready.has(query) : 12_500_000),
    };
  };
  const turn = (timer: NonNullable<ReturnType<typeof cardTimer>>, times: number) => {
    for (let i = 0; i < times; i++) { timer.begin(); timer.end(); }
  };

  it('times one frame in a few, one at a time, and tells of it once the card is done', () => {
    const gl = context(), told: number[] = [];
    let query: object = {};
    gl.createQuery = () => (query = {});
    const timer = cardTimer(gl as unknown as WebGL2RenderingContext, ms => told.push(ms))!;

    turn(timer, CARD_EVERY * 3);
    expect(gl.calls).toEqual(['begin', 'end']);
    expect(told).toEqual([]);
    gl.ready.add(query);
    turn(timer, CARD_EVERY);
    expect(told).toEqual([12.5]);
    expect(gl.calls).toEqual(['begin', 'end', 'begin', 'end']);
    timer.dispose();
    expect(gl.calls.at(-1)).toBe('delete');
  });

  it('leaves out a time the card itself says is broken, and is none where the browser does not tell', () => {
    const gl = context(true), told: number[] = [];
    const query = {};
    gl.createQuery = () => query;
    gl.ready.add(query);
    turn(cardTimer(gl as unknown as WebGL2RenderingContext, ms => told.push(ms))!, CARD_EVERY * 4);
    expect(told).toEqual([]);
    expect(cardTimer({ ...gl, getExtension: () => null } as unknown as WebGL2RenderingContext, () => undefined)).toBeNull();
    expect(cardTimer(undefined, () => undefined)).toBeNull();
  });
});

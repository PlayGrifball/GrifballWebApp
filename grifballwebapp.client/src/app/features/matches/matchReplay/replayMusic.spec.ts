import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { musicOf, replayMusic } from './replayMusic';

describe('replayMusic', () => {
  const played = (teams: number[][], rounds: number[]) => readReplay(sampleReplayFile({ score: { teams, rounds } }));
  const deciding = played([[700, 0, 4], [800, 1, 4], [1500, 0, 5]], [750, 900]);
  /** What plays the piece, as far as it is used. */
  const fakeElement = (refuses = false) => {
    const element = {
      paused: true, currentTime: 0, playbackRate: 1, loop: false,
      play: jasmine.createSpy('play').and.callFake(() => {
        element.paused = refuses;
        return refuses ? Promise.reject(new Error('not yet')) : Promise.resolve();
      }),
      pause: jasmine.createSpy('pause').and.callFake(() => { element.paused = true; }),
    };
    return element;
  };

  it('is of the round in which either team can win, until one does', () => {
    expect(musicOf(deciding)).toEqual({ from: 900, to: 1500 });
    expect(musicOf(played([[700, 0, 4], [800, 1, 4]], [900]))).toEqual({ from: 900, to: 1800 });
    expect(musicOf(played([[700, 0, 4], [800, 1, 3]], [750, 900]))).toBeNull();
    expect(musicOf(played([[700, 0, 4], [800, 1, 4]], []))).toBeNull();
  });

  it('plays along with the film, wherever that goes', () => {
    const element = fakeElement();
    const music = replayMusic(deciding, element as unknown as HTMLAudioElement, 5);
    expect(element.loop).toBeTrue();
    music.at(899, 1);
    expect(element.play).not.toHaveBeenCalled();
    music.at(960, 2);
    expect([element.currentTime, element.playbackRate, element.paused]).toEqual([1, 2, false]);
    // Near enough: left alone. Six seconds in, a piece of five is a second into its next time
    element.currentTime = 1.2;
    music.at(962, 2);
    expect(element.currentTime).toBeCloseTo(1.2, 6);
    element.currentTime = 4.9;
    music.at(1260, 2);
    expect([element.currentTime, element.play.calls.count()]).toEqual([1, 1]);
    music.at(1262, 0);
    expect(element.paused).toBeTrue();
    music.at(1264, 1);
    music.at(1500, 1);
    expect([element.paused, element.pause.calls.count()]).toEqual([true, 2]);
  });

  it('asks a browser that refuses again', async () => {
    const element = fakeElement(true);
    const music = replayMusic(deciding, element as unknown as HTMLAudioElement, 5);
    music.at(960, 1);
    await Promise.resolve();
    music.at(961, 1);
    expect(element.play).toHaveBeenCalledTimes(2);
  });

  it('is silent in a match without a deciding round', () => {
    const element = fakeElement();
    replayMusic(played([], []), element as unknown as HTMLAudioElement, 5).at(960, 1);
    expect(element.play).not.toHaveBeenCalled();
  });
});

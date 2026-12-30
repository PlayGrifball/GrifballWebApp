import { TestBed } from '@angular/core/testing';
import { MatchReplayStore } from './matchReplay.store';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { ReplayMedalFeed } from './replayMedalFeed';
import { ReplayMedalsComponent } from './replayMedals.component';
import { medalsFile } from './replayMedals.testing';
import { ReplayPlayback } from './replayPlayback';
import { THEATER_STORAGE_KEY } from './replayPreferences';

describe('ReplayMedalsComponent', () => {
  let medals: jasmine.Spy;

  const show = (earned: number[][]) => {
    localStorage.removeItem(THEATER_STORAGE_KEY);
    const replay = readReplay(sampleReplayFile({ medals: earned }));
    TestBed.configureTestingModule({ providers: [ReplayPlayback, ReplayMedalFeed, { provide: MatchReplayStore, useValue: { replay: () => replay, medals } }] });
    const fixture = TestBed.createComponent(ReplayMedalsComponent), playback = TestBed.inject(ReplayPlayback);
    const settle = async () => {
      fixture.detectChanges();
      await new Promise(resolve => setTimeout(resolve));
      fixture.detectChanges();
    };
    return { fixture, playback, settle, names: () => [...(fixture.nativeElement as HTMLElement).querySelectorAll('.rm-name__text')].map(e => e.textContent) };
  };

  beforeEach(() => { medals = jasmine.createSpy('medals').and.callFake(async () => new Blob([medalsFile()])); });

  it('shows the medals of whom the camera is with, from behind them and through their eyes', async () => {
    const { fixture, playback, settle, names } = show([[700, 0, 0], [720, 0, 1], [725, 0, 2], [730, 1, 0]]);
    playback.view.set('theater');
    // (the film goes to its start as it comes)
    await settle();
    playback.tick.set(740);
    playback.select(0);
    playback.camera.set('orbit');
    await settle();
    expect(medals).not.toHaveBeenCalled();
    for (const camera of ['third', 'follow', 'first'] as const) {
      playback.camera.set(camera);
      await settle();
      // (a file is read in its own time)
      while (names().length === 0) await settle();
      expect(names()).toEqual(['Triple Kill', 'Double Kill']);
    }
    expect(medals).toHaveBeenCalledTimes(1);
    const icon = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('.rm-icon')!;
    // The fifteenth picture of thirteen side by side: the second of the second row
    expect(icon.style.backgroundImage).toContain('blob:');
    expect(icon.style.backgroundPosition).toMatch(/^8\.33\d*% 100%$/);
    playback.select(1);
    await settle();
    expect(names()).toEqual(['Double Kill']);
    playback.view.set('2d');
    await settle();
    expect(names()).toEqual([]);
    fixture.destroy();
  });

  it('shows none while the server has no pictures, and asks for none in a match without medals', async () => {
    medals.and.resolveTo(null);
    const { playback, settle, names } = show([[700, 0, 0]]);
    playback.view.set('theater');
    await settle();
    playback.tick.set(710);
    playback.select(0);
    playback.camera.set('third');
    await settle();
    expect(medals).toHaveBeenCalledTimes(1);
    expect(names()).toEqual([]);
    TestBed.resetTestingModule();
    medals.calls.reset();
    const without = show([]);
    without.playback.view.set('theater');
    without.playback.select(0);
    without.playback.camera.set('first');
    await without.settle();
    expect(medals).not.toHaveBeenCalled();
  });
});

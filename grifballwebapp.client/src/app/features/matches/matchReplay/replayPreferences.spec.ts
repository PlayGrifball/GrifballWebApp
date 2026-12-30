import { defaultTheaterPreferences, readTheaterPreferences, saveTheaterPreferences, THEATER_STORAGE_KEY } from './replayPreferences';

describe('theater preferences', () => {
  beforeEach(() => localStorage.removeItem(THEATER_STORAGE_KEY));
  afterEach(() => localStorage.removeItem(THEATER_STORAGE_KEY));

  it('are the real map with outlines when nothing was kept', () => {
    expect(readTheaterPreferences()).toEqual({ map: 'real', outlines: true, events: 'goals', sound: false });
    expect(defaultTheaterPreferences).toEqual({ map: 'real', outlines: true, events: 'goals', sound: false });
  });

  it('read back what was kept', () => {
    saveTheaterPreferences({ map: 'plain', outlines: false, events: 'all', sound: true });
    expect(localStorage.getItem(THEATER_STORAGE_KEY)).toBe('{"map":"plain","outlines":false,"events":"all","sound":true}');
    expect(readTheaterPreferences()).toEqual({ map: 'plain', outlines: false, events: 'all', sound: true });
  });

  it('take what is usable of what was kept, and the default for the rest', () => {
    localStorage.setItem(THEATER_STORAGE_KEY, '{"map":"plain","outlines":3}');
    expect(readTheaterPreferences()).toEqual({ map: 'plain', outlines: true, events: 'goals', sound: false });
    localStorage.setItem(THEATER_STORAGE_KEY, '{"map":"elsewhere","outlines":false}');
    expect(readTheaterPreferences()).toEqual({ map: 'real', outlines: false, events: 'goals', sound: false });
    localStorage.setItem(THEATER_STORAGE_KEY, '{"map":"none"}');
    expect(readTheaterPreferences().map).toBe('none');
    localStorage.setItem(THEATER_STORAGE_KEY, 'null');
    expect(readTheaterPreferences()).toEqual(defaultTheaterPreferences);
    localStorage.setItem(THEATER_STORAGE_KEY, '{broken');
    expect(readTheaterPreferences()).toEqual(defaultTheaterPreferences);
  });

  it('survive storage that cannot be read or written', () => {
    spyOn(Storage.prototype, 'getItem').and.throwError('blocked');
    spyOn(Storage.prototype, 'setItem').and.throwError('blocked');
    expect(readTheaterPreferences()).toEqual(defaultTheaterPreferences);
    expect(() => saveTheaterPreferences({ map: 'plain', outlines: true, events: 'goals', sound: false })).not.toThrow();
  });
});

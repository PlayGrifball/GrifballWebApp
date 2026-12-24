import { ReplayFullScreen } from './replayFullScreen';

describe('ReplayFullScreen', () => {
  let element: HTMLElement;
  let screen: ReplayFullScreen;
  /** What the browser shows on the whole screen, as the spec says. */
  let shown: Element | null;
  const show = (what: Element | null) => { shown = what; document.dispatchEvent(new Event('fullscreenchange')); };
  const keyboard = (value: unknown) => Object.defineProperty(navigator, 'keyboard', { configurable: true, value });

  beforeEach(() => {
    shown = null;
    spyOnProperty(document, 'fullscreenElement').and.callFake(() => shown);
    element = document.createElement('div');
    document.body.append(element);
    screen = new ReplayFullScreen(element);
  });
  afterEach(() => {
    screen.dispose();
    element.remove();
    delete (navigator as { keyboard?: unknown }).keyboard;
  });

  it('fills the screen, has Esc come to the page where the browser allows it, and gives it back', async () => {
    const unlock = jasmine.createSpy('unlock');
    const lock = jasmine.createSpy('lock').and.resolveTo();
    keyboard({ lock, unlock });
    spyOn(element, 'requestFullscreen').and.callFake(async () => show(element));
    const left = spyOn(document, 'exitFullscreen').and.callFake(async () => show(null));

    await screen.enter();
    expect([screen.on(), screen.keepsEsc()]).toEqual([true, true]);
    expect(lock).toHaveBeenCalledOnceWith(['Escape']);

    screen.leave();
    expect(left).toHaveBeenCalledTimes(1);
    expect([screen.on(), screen.keepsEsc()]).toEqual([false, false]);
    expect(unlock).toHaveBeenCalledTimes(1);
    // Nothing to leave
    screen.leave();
    expect(left).toHaveBeenCalledTimes(1);
  });

  it('leaves Esc to a browser that keeps it, or refuses to give it', async () => {
    spyOn(element, 'requestFullscreen').and.callFake(async () => show(element));
    keyboard(undefined);
    await screen.enter();
    expect([screen.on(), screen.keepsEsc()]).toEqual([true, false]);
    keyboard({ lock: () => Promise.reject(new Error('no')) });
    await screen.enter();
    expect(screen.keepsEsc()).toBeFalse();
  });

  it('fills the window on the browser\'s top layer where there is no full screen for elements', async () => {
    Object.defineProperty(element, 'requestFullscreen', { value: undefined });

    await screen.enter();
    expect([screen.on(), screen.keepsEsc(), element.matches(':popover-open'), document.documentElement.style.overflow]).toEqual([true, true, true, 'hidden']);
    // Another element's full screen is not this one's end
    show(null);
    expect(screen.on()).toBeTrue();

    screen.leave();
    expect([screen.on(), screen.keepsEsc(), element.hasAttribute('popover'), document.documentElement.style.overflow]).toEqual([false, false, false, '']);
  });
});

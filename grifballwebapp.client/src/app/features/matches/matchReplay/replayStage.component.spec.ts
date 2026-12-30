import { ChangeDetectionStrategy, Component, viewChild } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CameraShot } from './replayCamera';
import { ReplayClips } from './replayClips';
import { ReplayFlight } from './replayFlight';
import { ReplayPlayback } from './replayPlayback';
import { samplePlayback } from './replayPlayback.testing';
import { CANVAS_RECORDER, FILE_SAVER } from './replayRecorder';
import { ReplayStageComponent } from './replayStage.component';

@Component({
  selector: 'app-stage-host',
  imports: [ReplayStageComponent],
  template: `
    <div #player style="width: 400px">
      <app-replay-stage [area]="player"><canvas tabindex="0" style="display: block; width: 400px; height: 200px"></canvas></app-replay-stage>
      <button type="button" class="below">Below</button> <input class="field" aria-label="Field" />
    </div>
    <button type="button" class="elsewhere">Elsewhere</button>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class HostComponent {
  readonly stage = viewChild.required(ReplayStageComponent);
}

describe('ReplayStageComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let playback: ReplayPlayback;
  let flight: ReplayFlight;
  let shown: Element | null;
  let locked: Element | null;
  let lock: jasmine.Spy;
  let now: number;

  const element = () => fixture.nativeElement as HTMLElement;
  const find = <T extends HTMLElement>(selector: string) => element().querySelector<T>(selector)!;
  const gone = (selector: string) => element().querySelector(selector) === null;
  const update = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
  const key = async (code: string, init: KeyboardEventInit = {}, type = 'keydown') => {
    const event = new KeyboardEvent(type, { code, key: code, bubbles: true, cancelable: true, ...init });
    (document.activeElement ?? document).dispatchEvent(event);
    await update();
    return event;
  };
  const canvas = () => find<HTMLCanvasElement>('canvas');
  const point = async (type: string, x: number, y: number, init: PointerEventInit = {}) => {
    const box = canvas().getBoundingClientRect();
    canvas().dispatchEvent(new PointerEvent(type, { bubbles: true, pointerId: 1, pointerType: 'mouse', button: 0, clientX: box.left + x, clientY: box.top + y, ...init }));
    await update();
  };
  const button = (name: string) => [...element().querySelectorAll('button')].find(b => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name)!;
  const barUp = () => !!element().querySelector('.ro-deck:not(.ro-deck--away)');
  const full = async () => { fixture.componentInstance.stage().toggleFullScreen(); await update(); };

  beforeEach(async () => {
    jasmine.clock().install();
    shown = locked = null;
    now = 10_000;
    spyOn(performance, 'now').and.callFake(() => now);
    spyOnProperty(document, 'fullscreenElement').and.callFake(() => shown);
    spyOnProperty(document, 'pointerLockElement').and.callFake(() => locked);
    spyOn(HTMLElement.prototype, 'requestFullscreen').and.callFake(function (this: HTMLElement) {
      shown = this;
      document.dispatchEvent(new Event('fullscreenchange'));
      return Promise.resolve();
    });
    spyOn(document, 'exitFullscreen').and.callFake(async () => { shown = null; document.dispatchEvent(new Event('fullscreenchange')); });
    lock = spyOn(HTMLElement.prototype, 'requestPointerLock').and.callFake(function (this: HTMLElement) {
      locked = this;
      document.dispatchEvent(new Event('pointerlockchange'));
      return Promise.resolve();
    });
    spyOn(document, 'exitPointerLock').and.callFake(() => { locked = null; document.dispatchEvent(new Event('pointerlockchange')); });
    spyOn(window, 'matchMedia').and.returnValue({ matches: false } as MediaQueryList);

    TestBed.configureTestingModule({ imports: [HostComponent], providers: [
      ...samplePlayback().providers,
      { provide: CANVAS_RECORDER, useValue: { able: true, start: () => ({ stop: async () => new Blob() }) } },
      { provide: FILE_SAVER, useValue: () => undefined },
    ] });
    fixture = TestBed.createComponent(HostComponent);
    playback = TestBed.inject(ReplayPlayback);
    flight = TestBed.inject(ReplayFlight);
    document.body.append(element());
    await update();
  });
  afterEach(() => {
    fixture.destroy();
    element().remove();
    jasmine.clock().uninstall();
  });

  it('has the keys while the focus is in the player, not elsewhere on the page or in a field', async () => {
    find('.elsewhere').focus();
    expect((await key('Space')).defaultPrevented).toBeFalse();
    find('.field').focus();
    await key('KeyN');
    expect([playback.playing(), playback.tick()]).toEqual([false, 600]);

    canvas().focus();
    expect((await key('Space')).defaultPrevented).toBeTrue();
    expect(playback.playing()).toBeTrue();
    expect((await key('KeyT')).defaultPrevented).toBeFalse();
    // Held, it asks once
    await key('Space', { repeat: true });
    expect(playback.playing()).toBeTrue();
  });

  it('sets a camera point and records with a key, and leaves the mouse alone when a clip takes the free camera', async () => {
    const shot: CameraShot = { position: [0, 1, 0], target: [0, 1, 1] };
    const clips = TestBed.inject(ReplayClips);
    clips.stage.set({ scene: { shot: () => shot, film: () => undefined, drawUnseen: () => undefined, onDrawn: () => undefined }, canvas: document.createElement('canvas') });
    playback.view.set('3d');
    await full();
    await key('KeyK');
    expect(clips.points()).toEqual([{ tick: 600, shot }]);
    clips.goTo(clips.points()[0]);
    await update();
    expect([playback.camera(), lock.calls.count()]).toEqual(['free', 0]);
    await key('KeyR');
    expect(clips.doing()).toBe('recording');
    await key('KeyR');
    expect(clips.doing()).toBe('nothing');
    // Picked by the visitor it is caught, as ever
    playback.camera.set('orbit');
    await update();
    playback.camera.set('free');
    await update();
    expect(lock).toHaveBeenCalledTimes(1);
  });

  it('leaves the space bar to a button come to with the keyboard, not to one just clicked', async () => {
    find('.below').focus();
    expect((await key('Space')).defaultPrevented).toBeFalse();
    find('.below').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
    expect((await key('Space')).defaultPrevented).toBeTrue();
  });

  it('moves five seconds with an arrow, and runs through the film while it is held', async () => {
    canvas().focus();
    await key('ArrowRight');
    expect(playback.seconds()).toBe(5);
    jasmine.clock().tick(400);
    expect(playback.scanning()).toBe(1);
    await key('ArrowRight', {}, 'keyup');
    expect(playback.scanning()).toBe(0);
    await key('ArrowLeft');
    await key('ArrowLeft', {}, 'keyup');
    jasmine.clock().tick(400);
    expect([playback.seconds(), playback.scanning()]).toEqual([0, 0]);
  });

  it('has nothing over the picture on the page, and everything in full screen', async () => {
    expect(gone('app-replay-overlay')).toBeTrue();
    canvas().focus();
    await key('KeyF');
    expect(fixture.componentInstance.stage().full()).toBeTrue();
    expect(find('app-replay-score').textContent).toContain('0:00');
    // The keys are the player's whatever has the focus
    (document.activeElement as HTMLElement).blur();
    await key('KeyN');
    expect(playback.tick()).toBe(980);
    await key('KeyF');
    expect(fixture.componentInstance.stage().full()).toBeFalse();
  });

  it('puts the bar away while the film plays and nobody moves, and never while it stands or a menu is open', async () => {
    await full();
    jasmine.clock().tick(3100);
    await update();
    expect(barUp()).toBeTrue();
    playback.togglePlay();
    await update();
    expect(barUp()).toBeFalse();

    await point('pointermove', 5, 5);
    expect(barUp()).toBeTrue();
    button('Settings').click();
    jasmine.clock().tick(3100);
    await update();
    expect(barUp()).toBeTrue();
    expect(gone('.ro-menu')).toBeFalse();
    // Esc closes the menu before it leaves
    await key('Escape');
    expect([gone('.ro-menu'), fixture.componentInstance.stage().full()]).toEqual([true, true]);
    await key('Escape');
    expect(fixture.componentInstance.stage().full()).toBeFalse();
  });

  it('keeps the bar while the keyboard is on it', async () => {
    await full();
    playback.togglePlay();
    button('Settings').focus();
    jasmine.clock().tick(3100);
    await update();
    expect(barUp()).toBeTrue();
    button('Settings').blur();
    await update();
    expect(barUp()).toBeFalse();
  });

  it('hides everything with one key, and brings it back', async () => {
    canvas().focus();
    await key('KeyU');
    await full();
    await key('KeyU');
    expect([gone('app-replay-overlay'), playback.says()]).toEqual([true, 'U brings it back']);
    await key('KeyU');
    expect(barUp()).toBeTrue();
  });

  it('shows every key when asked, and closes with the button or Esc', async () => {
    canvas().focus();
    await key('KeyH');
    expect(find('.rp-panel--help').textContent).toContain('Full screen');
    button('Close').click();
    await update();
    expect(gone('.rp-panel--help')).toBeTrue();
    await key('Slash');
    expect(find('.rp-panel--help').textContent).toContain('Sound on, off');
    await key('Escape');
    expect(gone('.rp-panel--help')).toBeTrue();
  });

  it('catches the mouse for the free camera, looks around with it, and frees it before leaving full screen', async () => {
    playback.view.set('theater');
    await full();
    await key('Digit3');
    expect(lock).toHaveBeenCalledTimes(1);
    expect(find('.rp-panel--flight').textContent).toContain('Fly where you look');
    // Nobody moves the bar's mouse now: it goes though the film stands
    jasmine.clock().tick(3100);
    await update();
    expect(barUp()).toBeFalse();

    await point('pointermove', 0, 0, { movementX: 100, movementY: 0 });
    expect(flight.step(0).turn).toBeCloseTo(-0.22, 6);
    await point('pointermove', 0, 0, { movementX: 5000, movementY: 0 });
    expect(flight.step(0).turn).toBeCloseTo(-0.22, 6);
    // The controls have been found
    jasmine.clock().tick(1600);
    await update();
    expect(gone('.rp-panel--flight')).toBeTrue();

    await key('Escape');
    expect([locked, fixture.componentInstance.stage().full()]).toEqual([null, true]);
    // A browser that freed it by itself passes the same press on: nothing more happens
    await key('Escape');
    expect(fixture.componentInstance.stage().full()).toBeTrue();
    now += 1000;
    await key('Escape');
    expect(fixture.componentInstance.stage().full()).toBeFalse();
  });

  it('frees the mouse with a click, and catches it again with another', async () => {
    playback.view.set('theater');
    playback.camera.set('free');
    await update();
    const click = async () => { await point('pointerdown', 50, 50); await point('pointerup', 50, 50); };
    expect(locked).not.toBeNull();
    await click();
    expect(locked).toBeNull();
    await click();
    expect(locked).not.toBeNull();
    playback.camera.set('orbit');
    await update();
    expect(locked).toBeNull();
    await click();
    expect(locked).toBeNull();
  });

  it('looks around by dragging where the mouse cannot be caught', async () => {
    lock.and.callFake(() => Promise.reject(new Error('refused')));
    playback.view.set('theater');
    playback.camera.set('free');
    await update();
    await point('pointermove', 90, 50);
    expect(flight.step(0).turn).toBe(0);
    await point('pointerdown', 50, 50);
    await point('pointermove', 52, 50);
    expect(flight.step(0).turn).toBe(0);
    await point('pointermove', 152, 50);
    expect(flight.step(0).turn).toBeCloseTo(-0.5, 6);
    await point('pointercancel', 152, 50);
    await point('pointermove', 300, 50);
    expect(flight.step(0).turn).toBeCloseTo(-0.5, 6);
    lock.and.throwError('no pointer lock');
    await point('pointerdown', 50, 50);
    await point('pointerup', 50, 50);
    expect(locked).toBeNull();
  });

  it('flies off from any camera with W A S D, on the page without catching the mouse', async () => {
    canvas().focus();
    await key('KeyW');
    expect(playback.camera()).toBe('orbit');
    playback.view.set('theater');
    await update();
    expect((await key('KeyW', { ctrlKey: true })).defaultPrevented).toBeFalse();
    expect(playback.camera()).toBe('orbit');

    await key('KeyW');
    expect([playback.camera(), lock.calls.count()]).toEqual(['free', 0]);
    const ahead = -flight.step(1).by[2];
    expect(ahead).toBeGreaterThan(0);
    await key('Shift', { shiftKey: true });
    expect(-flight.step(1).by[2]).toBeCloseTo(ahead * 3, 6);
    await key('KeyW', {}, 'keyup');
    expect(flight.step(1).by).toEqual([0, 0, 0]);
    await key('KeyD');
    window.dispatchEvent(new Event('blur'));
    expect(flight.step(1).by).toEqual([0, 0, 0]);
  });

  it('changes the flying speed with the wheel in the free camera alone', async () => {
    const wheel = async () => {
      const event = new WheelEvent('wheel', { deltaY: -100, bubbles: true, cancelable: true });
      canvas().dispatchEvent(event);
      await update();
      return event.defaultPrevented;
    };
    expect(await wheel()).toBeFalse();
    playback.view.set('theater');
    playback.camera.set('free');
    await update();
    expect(await wheel()).toBeTrue();
    expect(playback.says()).toBe('Flying speed 16 m/s');
  });

  it('flies by touch: the left thumb moves, the right looks, and buttons rise and sink', async () => {
    const touch = { pointerType: 'touch' };
    playback.view.set('theater');
    playback.camera.set('free');
    await point('pointerdown', 100, 100, touch);
    await point('pointermove', 100, 40, touch);
    expect(gone('.rp-thumb')).toBeFalse();
    expect(Math.round(-flight.step(1).by[2])).toBe(14);
    await point('pointerdown', 300, 100, { ...touch, pointerId: 2 });
    await point('pointermove', 200, 100, { ...touch, pointerId: 2 });
    expect(flight.step(0).turn).toBeCloseTo(0.5, 6);
    await point('pointerup', 100, 40, touch);
    expect([gone('.rp-thumb'), flight.step(1).by]).toEqual([true, [0, 0, 0]]);

    button('Fly up').dispatchEvent(new PointerEvent('pointerdown'));
    expect(flight.step(1).by[1]).toBe(14);
    button('Fly up').dispatchEvent(new PointerEvent('pointerup'));
    button('Fly down').dispatchEvent(new PointerEvent('pointerdown'));
    expect(flight.step(1).by[1]).toBe(-14);
    // The bar goes though the film stands, and a tap brings it back
    await full();
    jasmine.clock().tick(3100);
    await update();
    expect(barUp()).toBeFalse();
    await point('pointerdown', 300, 50, touch);
    await point('pointerup', 300, 50, touch);
    expect(barUp()).toBeTrue();
  });

  it('brings the bar with a tap on the picture, and sends it away with another', async () => {
    const tap = async () => { await point('pointerdown', 50, 50, { pointerType: 'touch' }); await point('pointerup', 50, 50, { pointerType: 'touch' }); };
    await full();
    await tap();
    // Standing still, the whole of it goes
    expect(gone('app-replay-overlay')).toBeTrue();
    await tap();
    expect(barUp()).toBeTrue();
    playback.togglePlay();
    await tap();
    expect(barUp()).toBeFalse();
    await tap();
    button('Settings').click();
    await update();
    await tap();
    expect([gone('.ro-menu'), barUp()]).toEqual([true, true]);
  });

  it('is flown and played with a gamepad', async () => {
    const down = Array.from({ length: 17 }, () => ({ pressed: false, value: 0 }));
    const pad = { mapping: 'standard', axes: [0, -1, 1, 0], buttons: down };
    let there: unknown[] = [pad];
    spyOn(navigator, 'getGamepads').and.callFake(() => there as Gamepad[]);
    let due: FrameRequestCallback[] = [];
    spyOn(window, 'requestAnimationFrame').and.callFake(run => due.push(run));
    const frame = (at: number) => due.splice(0).forEach(run => run(at));
    window.dispatchEvent(new Event('gamepadconnected'));
    // Not the player's while the focus is elsewhere
    down[0].pressed = true;
    frame(1000);
    expect(playback.playing()).toBeFalse();
    canvas().focus();
    frame(1016);
    expect([playback.playing(), playback.camera()]).toEqual([true, 'orbit']);
    playback.view.set('theater');
    frame(1032);
    await update();
    frame(1132);
    expect(playback.camera()).toBe('free');
    expect(flight.step(0).turn).toBeCloseTo(-0.26 - 0.016 * 2.6, 6);
    expect(flight.step(1).by.some(v => v !== 0)).toBeTrue();
    // Unplugged
    there = [null];
    due = [];
    window.dispatchEvent(new Event('gamepadconnected'));
    frame(1200);
    expect(due).toEqual([]);
  });

  it('has the bar\'s buttons do as the keys do', async () => {
    playback.view.set('theater');
    await full();
    button('Next player').click();
    button('Previous player').click();
    await update();
    expect(find('.ro-watch__name').textContent).toBe('Bo');
    button('Next goal').click();
    button('Forward 10 seconds').click();
    button('Previous goal').click();
    button('Back 10 seconds').click();
    expect(playback.seconds()).toBe(0);
    for (const [name, inside] of [['Camera', 'First person'], ['Players', 'Ana'], ['Speed 1×', '0.25×'], ['Clip', 'Set camera point'], ['Settings', 'Outlines on']]) {
      button(name).click();
      await update();
      expect(find('.ro-menu').textContent).withContext(name).toContain(inside);
    }
    button('Keys and help').click();
    await update();
    expect(gone('.rp-panel--help')).toBeFalse();
    button('Leave full screen').click();
    await update();
    expect(gone('app-replay-overlay')).toBeTrue();
  });
});

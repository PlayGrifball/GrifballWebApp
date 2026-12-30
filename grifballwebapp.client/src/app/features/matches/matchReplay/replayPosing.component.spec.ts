import { TestBed } from '@angular/core/testing';
import { ReplayPlayback } from './replayPlayback';
import { samplePlayback } from './replayPlayback.testing';
import { ReplayPosingComponent } from './replayPosing.component';
import { THEATER_STORAGE_KEY } from './replayPreferences';

describe('ReplayPosingComponent', () => {
  const made = () => {
    localStorage.removeItem(THEATER_STORAGE_KEY);
    TestBed.configureTestingModule({ providers: samplePlayback().providers });
    const fixture = TestBed.createComponent(ReplayPosingComponent), playback = TestBed.inject(ReplayPlayback);
    const scene = { handles: jasmine.createSpy('handles').and.returnValue([{ handle: 'leftHand', x: 0.25, y: 0.5 }]), bend: jasmine.createSpy('bend'), posed: jasmine.createSpy('posed').and.returnValue(false), unpose: jasmine.createSpy('unpose') };
    playback.posable.set(scene);
    playback.selected.set(0);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const dot = element.querySelector<HTMLButtonElement>('[aria-label="Drag: Left hand"]')!;
    spyOn(dot, 'setPointerCapture');
    const button = (name: string) => [...element.querySelectorAll('button')].find(b => b.textContent === name)!;
    const pointer = (type: string, x: number, y: number, more: PointerEventInit = {}) => dot.dispatchEvent(new PointerEvent(type, { pointerId: 3, clientX: x, clientY: y, bubbles: true, ...more }));
    return { fixture, playback, scene, element, dot, button, pointer };
  };
  afterEach(() => localStorage.removeItem(THEATER_STORAGE_KEY));

  it('puts a dot on each part the picture has, and hides the others, with the picture in sight', async () => {
    const scrolled = spyOn(HTMLElement.prototype, 'scrollIntoView');
    const { fixture, element, dot } = made();
    expect(scrolled.calls.mostRecent().object).toBe(element);
    await new Promise(resolve => requestAnimationFrame(resolve));
    expect([dot.hidden, dot.style.left, dot.style.top]).toEqual([false, '25%', '50%']);
    expect(element.querySelector<HTMLElement>('[aria-label="Drag: Head"]')!.hidden).toBeTrue();
    expect(element.textContent).toContain('Ana');
    fixture.destroy();
  });

  it('drags a part with the pointer, which the camera under it does not hear of', () => {
    const { fixture, scene, element, pointer } = made();
    const heard = jasmine.createSpy('heard');
    element.addEventListener('pointerdown', heard);
    pointer('pointermove', 5, 5);
    pointer('pointerdown', 10, 10, { button: 2 });
    pointer('pointermove', 15, 15);
    expect(scene.bend).not.toHaveBeenCalled();
    pointer('pointerdown', 10, 10);
    pointer('pointermove', 14, 7);
    pointer('pointermove', 15, 9, { shiftKey: true });
    pointer('pointerup', 15, 9);
    pointer('pointermove', 50, 50);
    expect(scene.bend.calls.allArgs()).toEqual([[0, 'leftHand', 4, -3, false], [0, 'leftHand', 1, 2, true]]);
    expect(heard).not.toHaveBeenCalled();
    fixture.destroy();
  });

  it('drags the focused part with the arrow keys, which the film does not hear of', () => {
    const { fixture, scene, dot, playback } = made(), heard = jasmine.createSpy('heard');
    document.addEventListener('keydown', heard);
    for (const key of ['ArrowUp', 'ArrowRight']) dot.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
    expect(scene.bend.calls.allArgs()).toEqual([[0, 'leftHand', 0, -8, false], [0, 'leftHand', 8, 0, false]]);
    expect(heard).not.toHaveBeenCalled();
    dot.dispatchEvent(new KeyboardEvent('keydown', { key: 'n', bubbles: true }));
    expect(heard).toHaveBeenCalledTimes(1);
    document.removeEventListener('keydown', heard);
    playback.selected.set(null);
    dot.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp' }));
    expect(scene.bend).toHaveBeenCalledTimes(2);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Nobody');
    fixture.destroy();
  });

  it('puts the film\'s pose back for one or for all, and ends', () => {
    const { fixture, scene, button, dot, playback } = made();
    playback.view.set('theater');
    playback.pose(true);
    expect(button('Undo this pose').disabled).toBeTrue();
    scene.posed.and.returnValue(true);
    dot.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp' }));
    fixture.detectChanges();
    expect(button('Undo this pose').disabled).toBeFalse();
    button('Undo this pose').click();
    button('Undo all').click();
    expect(scene.unpose.calls.allArgs()).toEqual([[0], []]);
    button('Done').click();
    expect(playback.posing()).toBeFalse();
    fixture.destroy();
  });
});

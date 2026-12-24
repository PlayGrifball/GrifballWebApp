import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ReplayPlayback } from './replayPlayback';
import { samplePlayback } from './replayPlayback.testing';
import { ReplayTimelineComponent } from './replayTimeline.component';

describe('ReplayTimelineComponent', () => {
  let fixture: ComponentFixture<ReplayTimelineComponent>;
  let playback: ReplayPlayback;
  const element = () => fixture.nativeElement as HTMLElement;
  const strip = () => element().querySelector<HTMLElement>('.rt')!;
  /** The pointer at a pixel of the 600 the twenty seconds take (thirty a second), above the line or below. */
  const point = (type: string, x: number, below = false, init: PointerEventInit = {}) => {
    const box = strip().getBoundingClientRect();
    strip().dispatchEvent(new PointerEvent(type, { pointerId: 1, pointerType: 'mouse', button: 0, clientX: box.left + x, clientY: box.top + (below ? 50 : 6), ...init }));
    fixture.detectChanges();
  };
  const label = () => element().querySelector('.rt-label')?.textContent?.replace(/\s+/g, ' ').trim();

  async function show(kills = 1): Promise<void> {
    const many = Array.from({ length: kills }, (_, i) => ({ tick: 1200 + i, victim: 1, killer: 0 }));
    TestBed.configureTestingModule({ imports: [ReplayTimelineComponent], providers: samplePlayback({ kills: many }).providers });
    fixture = TestBed.createComponent(ReplayTimelineComponent);
    playback = TestBed.inject(ReplayPlayback);
    playback.teamNames.set(['Red Rampage', 'Blue Bombers']);
    document.body.append(element());
    element().style.width = '600px';
    fixture.detectChanges();
    // Measured a frame after it is on the page
    await new Promise(resolve => setTimeout(resolve, 100));
    fixture.detectChanges();
    strip().setPointerCapture = () => undefined;
  }
  afterEach(() => element().remove());

  it('marks the goals above for the first team and below for the second, the deaths, and the rounds\' starts', async () => {
    await show();
    expect(element().querySelectorAll('.rt-goal.rt-first')).toHaveSize(1);
    expect(element().querySelectorAll('.rt-goal.rt-second')).toHaveSize(0);
    // Bo's death at ten seconds: nothing above, a stroke below the line
    expect(element().querySelector('path.rt-first')!.getAttribute('d')).toBe('');
    expect(element().querySelector('path.rt-second')!.getAttribute('d')).toBe('M299 32h2v7h-2z');
    expect(element().querySelector('.rt-round')!.getAttribute('d')).toContain('M280 ');
  });

  it('tells what the pointer is on, and goes to just before it with a click', async () => {
    await show();
    point('pointermove', 250);
    expect(label()).toBe('0:08Ana scored for Red Rampage: 1–0');
    point('pointerdown', 250);
    expect([playback.tick(), playback.says()]).toEqual([980, 'Ana scored for Red Rampage: 1–0']);
    point('pointermove', 100);
    expect(label()).toBe('0:03');
    point('pointerleave', 100);
    expect(label()).toBeUndefined();
  });

  it('takes the label away when the camera or its player changes: a caught mouse never leaves', async () => {
    await show();
    point('pointermove', 250);
    playback.camera.set('free');
    fixture.detectChanges();
    expect(label()).toBeUndefined();
  });

  it('tells the first few of many at once, and how many more', async () => {
    await show(7);
    point('pointermove', 301, true);
    expect(label()).toBe('0:10Ana killed BoAna killed BoAna killed BoAna killed Boand 3 more');
  });

  it('moves through the film as it is dragged, past marks too, and to its ends at most', async () => {
    await show();
    point('pointerdown', 60, false, { button: 2 });
    expect(playback.seconds()).toBe(0);
    point('pointerdown', 60);
    expect(playback.seconds()).toBe(2);
    point('pointermove', 250);
    expect([Math.round(playback.seconds() * 10) / 10, label()]).toEqual([8.3, '0:08']);
    point('pointerleave', 9000);
    point('pointermove', 9000);
    expect(playback.seconds()).toBe(20);
    point('pointerup', 9000, false, { pointerType: 'touch' });
    expect(label()).toBeUndefined();
    point('pointermove', 30);
    expect(playback.seconds()).toBe(20);
  });
});

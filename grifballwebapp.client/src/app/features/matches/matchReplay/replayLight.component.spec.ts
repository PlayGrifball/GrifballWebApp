import { TestBed } from '@angular/core/testing';
import { ownLights } from './gameOwnLight';
import { ReplayLightComponent } from './replayLight.component';
import { ReplayPlayback } from './replayPlayback';
import { samplePlayback } from './replayPlayback.testing';

describe('ReplayLightComponent', () => {
  it('has nothing to change of the game\'s light, and the sun and the sky of one\'s own', () => {
    TestBed.configureTestingModule({ providers: samplePlayback().providers });
    const fixture = TestBed.createComponent(ReplayLightComponent), playback = TestBed.inject(ReplayPlayback), element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    expect(element.querySelector('input')).toBeNull();

    [...element.querySelectorAll('button')].find(b => b.textContent === 'Sunset')!.click();
    fixture.detectChanges();
    expect(playback.ownLight()).toEqual(ownLights.sunset);
    const [turn, height, , , color] = element.querySelectorAll('input');
    expect([turn.value, height.value, color.value]).toEqual(['285', '7', '#ffbc81']);

    const set = (input: HTMLInputElement, value: string) => { input.value = value; input.dispatchEvent(new Event('input')); };
    set(height, '30');
    set(color, '#102030');
    expect(playback.ownLight()).toEqual({ ...ownLights.sunset, height: 30, color: '#102030' });
    fixture.detectChanges();
    expect(element.textContent).toContain('Sun, height 30°');
    fixture.destroy();
  });
});

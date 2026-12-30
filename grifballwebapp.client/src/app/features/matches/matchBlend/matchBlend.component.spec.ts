import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { MatchBlendDto } from '@api/models';
import { BACKGROUND_READ } from '@core/http/backgroundRead';
import { MatchBlendComponent } from './matchBlend.component';
import { BLEND_POLL_MS } from './matchBlend.store';

const MATCH_ID = '0f8fad5b-d9cb-469f-a165-70867728950e';
const URL = `/api/matches/${MATCH_ID}/blend`;
const blend = (overrides: Partial<MatchBlendDto> = {}): MatchBlendDto => ({ state: 'Idle', progress: null, progressMessage: null, ready: false, finishedAt: null, error: null, ...overrides });

describe('MatchBlendComponent', () => {
  let fixture: ComponentFixture<MatchBlendComponent>;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;
  let el: HTMLElement;

  beforeEach(() => {
    jasmine.clock().install();
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      imports: [MatchBlendComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }],
    });
    fixture = TestBed.createComponent(MatchBlendComponent);
    fixture.componentRef.setInput('matchID', MATCH_ID);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    fixture.destroy();
    jasmine.clock().uninstall();
  });

  const settle = async () => {
    await Promise.resolve();
    fixture.detectChanges();
  };
  const button = (text: string) => [...el.querySelectorAll('button')].find(b => b.textContent?.includes(text))!;

  it('offers to have the file made, follows it, and hands it over once it is there', async () => {
    const first = http.expectOne(URL);
    expect(first.request.context.get(BACKGROUND_READ)).toBeFalse();
    first.flush(blend());
    await settle();
    button('Get this match for Blender').click();
    http.expectOne({ url: URL, method: 'POST' }).flush(blend({ state: 'Queued' }));
    await settle();
    expect(el.textContent).toContain('Waiting to start');
    expect(el.querySelector('button')).toBeNull();

    jasmine.clock().tick(BLEND_POLL_MS);
    const timed = http.expectOne(URL);
    expect(timed.request.context.get(BACKGROUND_READ)).toBeTrue();
    timed.flush(blend({ state: 'Running', progress: 40, progressMessage: 'Building the Blender file' }));
    await settle();
    expect(el.textContent).toContain('Building the Blender file');
    expect(el.querySelector('progress')!.value).toBe(40);

    jasmine.clock().tick(BLEND_POLL_MS);
    http.expectOne(URL).flush(blend({ ready: true, finishedAt: '2026-12-28T08:00:00Z' }));
    await settle();
    expect(el.querySelector('a')!.getAttribute('href')).toBe(`${URL}/file`);
    expect(button('Make it again')).toBeTruthy();

    jasmine.clock().tick(BLEND_POLL_MS * 3);
    http.expectNone(URL);
  });

  it('follows a file that was being made before the page came, and looks again after a look without an answer', async () => {
    http.expectOne(URL).flush(blend({ state: 'Running' }));
    await settle();
    jasmine.clock().tick(BLEND_POLL_MS);
    http.expectOne(URL).flush('x', { status: 502, statusText: 'Bad Gateway' });
    jasmine.clock().tick(BLEND_POLL_MS);
    http.expectOne(URL).flush(blend({ error: 'The map could not be read.' }));
    await settle();
    expect(el.querySelector('[role=alert]')!.textContent).toContain('The map could not be read.');
    expect(button('Get this match for Blender')).toBeTruthy();
  });

  it('looks no more once the server says no, or the page is gone', async () => {
    http.expectOne(URL).flush(blend({ state: 'Running' }));
    await settle();
    jasmine.clock().tick(BLEND_POLL_MS);
    http.expectOne(URL).flush('x', { status: 401, statusText: 'Unauthorized' });
    jasmine.clock().tick(BLEND_POLL_MS * 2);
    expect(http.match(URL)).toEqual([]);
  });

  it('takes back a look that is on its way when the page goes', async () => {
    http.expectOne(URL).flush(blend({ state: 'Running' }));
    await settle();
    jasmine.clock().tick(BLEND_POLL_MS);
    const look = http.expectOne(URL);
    fixture.destroy();
    expect(look.cancelled).toBeTrue();
    jasmine.clock().tick(BLEND_POLL_MS * 2);
    http.expectNone(URL);
  });

  it('says when it could not be asked for, and when it cannot be seen whether there is one', async () => {
    spyOn(console, 'error');
    http.expectOne(URL).flush(blend());
    await settle();
    button('Get this match for Blender').click();
    http.expectOne({ url: URL, method: 'POST' }).flush({ detail: 'Not now.' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(snackBar.open).toHaveBeenCalledWith('Not now.', 'Close');
    expect(button('Get this match for Blender')).toBeTruthy();

    fixture.componentRef.setInput('matchID', 'another');
    fixture.detectChanges();
    http.expectOne('/api/matches/another/blend').flush('x', { status: 500, statusText: 'Server Error' });
    await settle();
    expect(el.textContent).toContain('Could not see whether');
  });
});

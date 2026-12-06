import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import type { LateLeagueEventDto } from '@api/models';
import { LateLeagueEventFormComponent, optionalID } from './lateLeagueEventForm.component';
import { METRIC_OPTIONS } from '../lateLeagueEventText';
import { chooseOption, optionLabels, selectedText } from '@shared/testing/matSelect';

const event = (overrides: Partial<LateLeagueEventDto> = {}): LateLeagueEventDto => ({
  lateLeagueEventID: 4, name: 'Winter wins', description: 'Most wins', startsAt: '2026-12-01T20:00:00Z', endsAt: '2026-12-08T20:00:00Z',
  metric: 'Wins', minGames: 3, medalID: null, medalName: null, phase: 'Upcoming', canDelete: true, ...overrides,
});
const medals = [{ medalID: 7, medalName: 'Killing Spree' }, { medalID: 8, medalName: 'Pancake' }];

describe('LateLeagueEventFormComponent', () => {
  let fixture: ComponentFixture<LateLeagueEventFormComponent>;
  let http: HttpTestingController;
  let navigate: jasmine.Spy;
  const el = () => fixture.nativeElement as HTMLElement;
  const input = (formControlName: string) => el().querySelector<HTMLInputElement>(`[formcontrolname="${formControlName}"]`)!;
  const type = (formControlName: string, value: string) => {
    const control = input(formControlName);
    control.value = value;
    control.dispatchEvent(new Event('input'));
  };
  const select = (formControlName: string) => el().querySelector(`mat-select[formcontrolname="${formControlName}"]`)!;
  const choose = (formControlName: string, label: string) => chooseOption(fixture, select(formControlName), label);
  const picked = (formControlName: string) => selectedText(fixture, select(formControlName));
  const disabled = (formControlName: string) => select(formControlName).getAttribute('aria-disabled') === 'true';

  function create(eventID?: string): void {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(LateLeagueEventFormComponent);
    if (eventID !== undefined)
      fixture.componentRef.setInput('eventID', eventID);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  }

  afterEach(() => http.verify());

  async function loaded(existing?: LateLeagueEventDto): Promise<void> {
    http.expectOne('/api/late-league/events/medals').flush(medals);
    if (existing)
      http.expectOne('/api/late-league/events/4').flush({ event: existing, standings: [] });
    await fixture.whenStable();
    fixture.detectChanges();
  }

  describe('a new event', () => {
    beforeEach(async () => {
      create();
      await loaded();
    });

    it('starts empty, as a new event', async () => {
      expect(el().querySelector('h1')!.textContent!.trim()).toBe('New event');
      expect(input('name').value).toBe('');
      expect(await picked('metric')).toBe('Wins');
      expect(optionLabels(fixture, select('metric'))).toEqual(METRIC_OPTIONS.map(o => o.label));
      expect(el().querySelector('button[type="submit"]')!.textContent).toContain('Make event');
      expect(select('medalID')).toBeNull();
    });

    it('makes nothing until it has a name and both times', () => {
      const submit = el().querySelector<HTMLButtonElement>('button[type="submit"]')!;
      expect(submit.disabled).toBeTrue();
      input('name').value = 'Goal rush';
      input('name').dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(submit.disabled).toBeTrue();
      fixture.componentInstance.save();
      http.expectNone(r => r.method === 'POST');
    });

    it('makes the event with its window, typed in league time, as UTC instants, and shows its page', async () => {
      type('name', 'Winter wins');
      type('description', 'Most wins');
      type('startsAt', '2026-12-01T15:00');
      type('endsAt', '2026-12-08T15:00');
      type('minGames', '5');
      fixture.detectChanges();

      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      const made = http.expectOne({ method: 'POST', url: '/api/late-league/events' });
      expect(made.request.body).toEqual({
        name: 'Winter wins', description: 'Most wins', startsAt: '2026-12-01T20:00:00.000Z', endsAt: '2026-12-08T20:00:00.000Z', metric: 'Wins', minGames: 5, medalID: null,
      });
      made.flush(event());
      await fixture.whenStable();

      expect(navigate).toHaveBeenCalledWith(['/late-league/events', 4]);
    });

    it('labels the window as league time', () => {
      const labels = Array.from(el().querySelectorAll('mat-label')).map(l => l.textContent!.trim());

      expect(labels).toContain('Starts (league time)');
      expect(labels).toContain('Ends (league time)');
      expect(labels.some(l => l.includes('UTC'))).toBeFalse();
    });

    it('reads the window as league time on either side of the clocks changing', async () => {
      type('name', 'Spring forward');
      type('startsAt', '2026-03-07T20:00'); // Five hours behind UTC
      type('endsAt', '2026-03-09T20:00'); // Daylight saving began on the 8th: four
      fixture.detectChanges();

      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      const made = http.expectOne({ method: 'POST', url: '/api/late-league/events' });
      expect(made.request.body).toEqual(jasmine.objectContaining({ startsAt: '2026-03-08T01:00:00.000Z', endsAt: '2026-03-10T00:00:00.000Z' }));
      made.flush(event());
      await fixture.whenStable();
    });

    it('asks for the medal of a medal event, from the list, and drops it when the metric changes', async () => {
      choose('metric', 'Medal');
      expect(await picked('medalID')).toBe('Pick a medal');
      expect(optionLabels(fixture, select('medalID'))).toEqual(['Pick a medal', 'Killing Spree', 'Pancake']);

      type('name', 'Medals');
      type('startsAt', '2026-12-01T20:00');
      type('endsAt', '2026-12-08T20:00');
      choose('medalID', 'Pancake');
      choose('medalID', 'Pick a medal');
      expect(fixture.componentInstance.form.controls.medalID.value).toBeNull();
      expect(await picked('medalID')).toBe('Pick a medal');
      choose('medalID', 'Pancake');
      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      const made = http.expectOne('/api/late-league/events');
      expect(made.request.body).toEqual(jasmine.objectContaining({ metric: 'Medal', medalID: 8, description: null }));
      made.flush(event());
      await fixture.whenStable();

      choose('metric', 'Kills');
      expect(select('medalID')).toBeNull();
    });

    it('says why a save was refused, and stays', async () => {
      type('name', 'Winter wins');
      type('startsAt', '2026-12-08T20:00');
      type('endsAt', '2026-12-01T20:00');
      fixture.detectChanges();

      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      http.expectOne('/api/late-league/events').flush({ detail: 'An event ends after it starts.' }, { status: 400, statusText: 'Bad Request' });
      await fixture.whenStable();
      fixture.detectChanges();

      expect(el().querySelector('[role="alert"]')!.textContent).toContain('An event ends after it starts.');
      expect(navigate).not.toHaveBeenCalled();
    });
  });

  describe('an event being changed', () => {
    it('shows an event across a clock change in league time', async () => {
      create('4');
      await loaded(event({ startsAt: '2026-03-08T06:00:00Z', endsAt: '2026-03-08T07:00:00Z' }));

      expect(input('startsAt').value).toBe('2026-03-08T01:00');
      expect(input('endsAt').value).toBe('2026-03-08T03:00');
    });

    it('keeps a time in the repeated hour at fall back as it was, when the field is left alone', async () => {
      // 01:30 EST, the second 01:30 of 2026-11-01: read back from its text it would be the first (EDT), an hour earlier
      create('4');
      await loaded(event({ startsAt: '2026-11-01T06:30:00Z', endsAt: '2026-11-08T20:00:00Z' }));
      expect(input('startsAt').value).toBe('2026-11-01T01:30');

      type('name', 'Renamed');
      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      const saved = http.expectOne({ method: 'POST', url: '/api/late-league/events/4' });
      expect(saved.request.body).toEqual(jasmine.objectContaining({ startsAt: '2026-11-01T06:30:00Z', endsAt: '2026-11-08T20:00:00Z' }));
      saved.flush(event({ name: 'Renamed' }));
      await fixture.whenStable();
    });

    it('starts as the event is, and saves to it', async () => {
      create('4');
      await loaded(event());

      expect(el().querySelector('h1')!.textContent!.trim()).toBe('Edit event');
      expect(input('name').value).toBe('Winter wins');
      expect(input('description').value).toBe('Most wins');
      expect(input('startsAt').value).toBe('2026-12-01T15:00');
      expect(input('endsAt').value).toBe('2026-12-08T15:00');
      expect(input('minGames').value).toBe('3');
      expect(disabled('metric')).toBeFalse();
      expect(el().querySelector('.hud-muted')).toBeNull();

      type('name', 'Renamed');
      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      const saved = http.expectOne({ method: 'POST', url: '/api/late-league/events/4' });
      expect(saved.request.body).toEqual(jasmine.objectContaining({ name: 'Renamed', startsAt: '2026-12-01T20:00:00Z' }));
      saved.flush(event({ name: 'Renamed' }));
      await fixture.whenStable();

      expect(navigate).toHaveBeenCalledWith(['/late-league/events', 4]);
    });

    it('fills an event with no description with an empty one', async () => {
      create('4');
      await loaded(event({ description: null }));
      expect(input('description').value).toBe('');
    });

    it('fills a medal event with its medal', async () => {
      create('4');
      await loaded(event({ metric: 'Medal', medalID: 8, medalName: 'Pancake' }));

      expect(await picked('metric')).toBe('Medal');
      expect(await picked('medalID')).toBe('Pancake');
    });

    it('keeps the metric, the medal and the start of an event that has started', async () => {
      create('4');
      await loaded(event({ phase: 'Current', canDelete: false, metric: 'Medal', medalID: 7, medalName: 'Killing Spree' }));

      expect(disabled('metric')).toBeTrue();
      expect(disabled('medalID')).toBeTrue();
      expect(input('startsAt').disabled).toBeTrue();
      expect(input('endsAt').disabled).toBeFalse();
      expect(el().textContent).toContain('This event has started');

      (el().querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      const saved = http.expectOne('/api/late-league/events/4');
      expect(saved.request.body).toEqual(jasmine.objectContaining({ metric: 'Medal', medalID: 7, startsAt: '2026-12-01T20:00:00Z' }));
      saved.flush(event());
    });

    it('says when there is no such event', async () => {
      create('4');
      http.expectOne('/api/late-league/events/medals').flush([]);
      http.expectOne('/api/late-league/events/4').flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
      await fixture.whenStable();
      fixture.detectChanges();

      expect(el().textContent).toContain('There is no such event.');
      expect(el().querySelector('form')).toBeNull();
    });

    it('says when it failed to load', async () => {
      create('4');
      http.expectOne('/api/late-league/events/medals').flush([]);
      http.expectOne('/api/late-league/events/4').flush('x', { status: 500, statusText: 'Server Error' });
      await fixture.whenStable();
      fixture.detectChanges();

      expect(el().querySelector('[role="alert"]')!.textContent).toContain('Failed to load the event');
    });
  });
});

describe('optionalID', () => {
  it('reads the route\'s event ID: none on the new event\'s route, a number otherwise', () => {
    expect(optionalID(undefined)).toBeUndefined();
    expect(optionalID('4')).toBe(4);
    expect(optionalID(4)).toBe(4);
  });
});

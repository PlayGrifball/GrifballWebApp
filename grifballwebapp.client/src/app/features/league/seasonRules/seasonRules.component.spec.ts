import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { SeasonSummaryDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { LiveService } from '@core/live/live.service';
import { of } from 'rxjs';
import { SeasonSummaryService } from '../season/seasonSummary';
import { describeSeasonRules, SeasonRulesComponent } from './seasonRules.component';

const rulesDocument = JSON.stringify({ type: 'doc', content: [
  { type: 'heading', attrs: { level: 1 }, content: [{ type: 'text', text: 'Test section' }] },
  { type: 'paragraph', content: [{ type: 'text', text: 'Test text' }] },
] });

describe('SeasonRulesComponent', () => {
  let fixture: ComponentFixture<SeasonRulesComponent>;
  let http: HttpTestingController;
  const staff = signal(false);

  beforeEach(() => {
    staff.set(false);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
        { provide: AccountService, useValue: { personID: signal(null), isEventOrganizer: staff } },
        { provide: SeasonSummaryService, useValue: { get: () => of({ seasonID: 12, seasonName: 'Test season', leagueName: 'Test league', playerStatCount: 1, hasRules: true } as SeasonSummaryDto) } },
        { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SeasonRulesComponent);
    fixture.componentRef.setInput('seasonID', 12);
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;

  async function answer(body: object | null, status = 200): Promise<void> {
    fixture.detectChanges();
    const request = http.expectOne('/api/seasons/12/rules');
    if (body === null)
      request.flush('', { status, statusText: 'Not Found' });
    else
      request.flush(body);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('draws the published rules with a link on each heading, and the Rules tab as the current page', async () => {
    await answer({ seasonID: 12, isPublished: true, publishedAt: '2026-10-01T12:00:00Z', content: rulesDocument });

    expect(el().querySelector('app-rich-text-content')!.classList.contains('list-markers')).withContext('lists show their bullets and numbers: rule 3 has a 3').toBeTrue();
    expect(el().querySelector('app-rich-text-content h2')!.id).toBe('section-test-section');
    expect(el().querySelector('app-rich-text-content a.anchor')!.getAttribute('href')).toContain('#section-test-section');
    expect(el().textContent).toContain('Test text');
    expect(el().textContent).toContain('Published');
    expect(el().querySelector('.hud-tab--active')!.textContent).toContain('Rules');
    expect(el().querySelector('app-data-notice')).toBeNull();
    expect(el().querySelector('.hud-actions')).toBeNull();
  });

  it('says so, clearly, when there are no rules yet', async () => {
    await answer({ seasonID: 12, isPublished: false });

    expect(el().querySelector('.hud-empty')!.textContent).toContain('No rules have been published for this season yet.');
    expect(el().querySelector('app-rich-text-content')).toBeNull();
  });

  it('tells staff a draft is one, and links the editor', async () => {
    staff.set(true);
    await answer({ seasonID: 12, isPublished: false, content: rulesDocument });

    expect(el().querySelector('app-data-notice')!.textContent).toContain('a draft');
    const edit = el().querySelector<HTMLAnchorElement>('.hud-actions a')!;
    expect(edit.getAttribute('href')).toBe('/seasonRulesEdit/12');
    expect(edit.textContent).toContain('Edit the rules');
  });

  it('offers staff to write them when there are none', async () => {
    staff.set(true);
    await answer({ seasonID: 12, isPublished: false });

    expect(el().querySelector('.hud-actions a')!.textContent).toContain('Write the rules');
  });

  it('says there is no such season for a season it does not find, and that it failed when it did', async () => {
    await answer(null, 404);
    expect(el().textContent).toContain('There is no such season.');
  });

  it('says it could not load them when the request fails', async () => {
    fixture.detectChanges();
    http.expectOne('/api/seasons/12/rules').flush('', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el().querySelector('[role="alert"]')!.textContent).toContain("couldn't be loaded");
  });

  it('describes the page for link previews', () => {
    expect(describeSeasonRules({ seasonID: 12, seasonName: 'Test season', division: 'Pro', leagueName: 'Test league' } as SeasonSummaryDto))
      .toEqual({ title: 'Test season – Pro · Rules', description: 'The rules Test season – Pro (Test league) is played under.', path: '/season/12/rules' });
  });
});

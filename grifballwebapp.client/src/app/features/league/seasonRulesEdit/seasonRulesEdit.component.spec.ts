import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { LiveService } from '@core/live/live.service';
import type { SeasonDto, SeasonRulesDto } from '@api/models';
import { chooseOption, optionLabels } from '@shared/testing/matSelect';
import { SeasonRulesEditComponent } from './seasonRulesEdit.component';

const text = (words: string) => JSON.stringify({ type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: words }] }] });
const season = (seasonID: number, seasonName: string) => ({ seasonID, seasonName }) as SeasonDto;
const none: SeasonRulesDto = { seasonID: 12, isPublished: false, content: null, publishedAt: null, version: null };
const draft: SeasonRulesDto = { ...none, content: text('Test draft'), version: 'v1' };
const published: SeasonRulesDto = { ...draft, isPublished: true, publishedAt: '2026-10-01T12:00:00Z', version: 'v2' };

describe('SeasonRulesEditComponent', () => {
  let fixture: ComponentFixture<SeasonRulesEditComponent>;
  let component: SeasonRulesEditComponent;
  let http: HttpTestingController;
  const element = () => fixture.nativeElement as HTMLElement;
  const buttons = () => Array.from(element().querySelectorAll('.hud-actions button, .hud-actions a'), b => b.textContent!.trim());

  async function open(rules: SeasonRulesDto | null): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]), { provide: LiveService, useValue: { watch: () => () => undefined } }] });
    fixture = TestBed.createComponent(SeasonRulesEditComponent);
    fixture.componentRef.setInput('seasonID', 12);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    if (rules === null)
      http.expectOne('/api/seasons/12/rules').flush('', { status: 404, statusText: 'Not Found' });
    else
      http.expectOne('/api/seasons/12/rules').flush(rules);
    http.expectOne('/api/seasons/12/settings').flush(season(12, 'Test season'));
    http.expectOne('/api/seasons/settings').flush([season(12, 'Test season'), season(9, 'Older season')]);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  afterEach(() => http.verify());

  it('starts a season with none from nothing, offering to write or to copy', async () => {
    await open(none);

    expect(element().querySelector('h1')!.textContent).toContain('Season rules');
    expect(element().querySelector('.rules-status')!.textContent).toContain('Nothing is written yet');
    expect(buttons()).toEqual(['Publish', 'Save draft', 'Preview']);
  });

  it('shows a draft with its text, and saves changes to it', async () => {
    await open(draft);
    expect(element().querySelector('.ProseMirror')!.textContent).toBe('Test draft');
    expect(element().querySelector('.rules-status')!.textContent).toContain('A draft');

    component.contentChanged(text('Changed'));
    component.save();
    const request = http.expectOne('/api/seasons/12/rules');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ content: text('Changed'), version: 'v1' });
    request.flush({ ...draft, content: text('Changed'), version: 'v3' });

    expect(component.unsaved()).toBeFalse();
  });

  it('saves then publishes, and then offers to unpublish them', async () => {
    await open(draft);

    component.publish();
    http.expectOne('/api/seasons/12/rules').flush({ ...draft, version: 'v3' });
    const publish = http.expectOne('/api/seasons/12/rules/publish');
    expect(publish.request.body).toEqual({ version: 'v3' });
    publish.flush(published);
    fixture.detectChanges();

    expect(buttons()).toEqual(['Save changes', 'View', 'Unpublish']);
    expect(element().querySelector('.rules-status')!.textContent).toContain('Published');
  });

  it('takes published rules back to a draft', async () => {
    await open(published);

    component.unpublish();
    const unpublish = http.expectOne('/api/seasons/12/rules/unpublish');
    expect(unpublish.request.body).toEqual({ version: 'v2' });
    unpublish.flush(draft);
    fixture.detectChanges();

    expect(buttons()).toEqual(['Publish', 'Save draft', 'Preview']);
  });

  it("copies another season's rules, offered by name without this season, and starts the editor from them", async () => {
    await open(none);
    const select = element().querySelector('mat-select')!;
    expect(optionLabels(fixture, select)).toEqual(['None', 'Older season']);

    chooseOption(fixture, select, 'Older season');
    component.copy();
    const request = http.expectOne('/api/seasons/12/rules/copy');
    expect(request.request.body).toEqual({ fromSeasonID: 9, version: null });
    request.flush({ ...none, content: text('From the older season'), version: 'v9' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.ProseMirror')!.textContent).toBe('From the older season');
  });

  it("says why a save was refused, in place, and keeps the writing unsaved", async () => {
    await open(draft);
    component.contentChanged(text('Changed'));

    component.save();
    http.expectOne('/api/seasons/12/rules').flush({ title: 'Request refused', detail: 'The text is too long.' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')!.textContent).toContain('The text is too long.');
    expect(component.unsaved()).toBeTrue();
  });

  it('says when someone else changed the rules under it, keeps the typed text, and lets the writer choose', async () => {
    await open(draft);
    component.contentChanged(text('My changes'));

    component.save();
    http.expectOne('/api/seasons/12/rules').flush({ title: 'Conflict', detail: 'Someone else changed these rules.' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    // The page reads what is there now
    http.expectOne('/api/seasons/12/rules').flush({ ...draft, content: text('Their text'), version: 'v7' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.rules-changed')!.textContent).toContain('Someone else changed these rules');
    expect(component.unsaved()).toBeTrue();
    expect(buttons().slice(2)).toEqual(['Publish', 'Save draft', 'Preview']);
    expect(Array.from(element().querySelectorAll<HTMLButtonElement>('.hud-actions button')).slice(2).every(b => b.disabled)).toBeTrue();

    component.keepMine();
    fixture.detectChanges();
    expect(element().querySelector('.rules-changed')).toBeNull();
    component.save();
    expect(http.expectOne('/api/seasons/12/rules').request.body).toEqual({ content: text('My changes'), version: 'v7' });
  });

  it("takes their version in place of the written text when the writer chooses it", async () => {
    await open(draft);
    component.contentChanged(text('My changes'));
    component.save();
    http.expectOne('/api/seasons/12/rules').flush({ detail: 'x' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    http.expectOne('/api/seasons/12/rules').flush({ ...draft, content: text('Their text'), version: 'v7' });
    await fixture.whenStable();
    fixture.detectChanges();

    component.useTheirs();
    fixture.detectChanges();

    expect(element().querySelector('.ProseMirror')!.textContent).toBe('Their text');
    expect(component.unsaved()).toBeFalse();
    expect(element().querySelector('.rules-changed')).toBeNull();
  });

  it('says there is no such season for one that is not there', async () => {
    await open(null);

    expect(element().textContent).toContain('There is no such season.');
  });

  it('asks before leaving with unsaved writing', async () => {
    await open(draft);
    const confirm = spyOn(window, 'confirm').and.returnValue(false);

    expect(component.canLeave()).toBeTrue();
    component.contentChanged(text('Changed'));

    expect(component.canLeave()).toBeFalse();
    expect(confirm).toHaveBeenCalledTimes(1);
  });

  it('asks before a copy replaces the text written here, and copies when the writer agrees', async () => {
    await open(draft);
    chooseOption(fixture, element().querySelector('mat-select')!, 'Older season');
    const confirm = spyOn(window, 'confirm').and.returnValues(false, true);

    component.copy();
    http.expectNone('/api/seasons/12/rules/copy');
    component.copy();
    http.expectOne('/api/seasons/12/rules/copy').flush({ ...draft, content: text('Copied'), version: 'v8' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(confirm).toHaveBeenCalledTimes(2);
    expect(element().querySelector('.ProseMirror')!.textContent).toBe('Copied');
  });

  it('copies nothing until a season to copy from is chosen', async () => {
    await open(none);

    component.copy();

    expect(http.match('/api/seasons/12/rules/copy')).toEqual([]);
  });

  it('starts over when the route moves to another season', async () => {
    await open(draft);
    component.contentChanged(text('Changed'));
    expect(component.unsaved()).toBeTrue();

    fixture.componentRef.setInput('seasonID', 9);
    fixture.detectChanges();
    http.expectOne('/api/seasons/9/rules').flush({ ...none, seasonID: 9 });
    http.expectOne('/api/seasons/9/settings').flush(season(9, 'Older season'));
    http.expectOne('/api/seasons/settings').flush([season(12, 'Test season'), season(9, 'Older season')]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.unsaved()).toBeFalse();
    expect(element().querySelector('.rules-status')!.textContent).toContain('Nothing is written yet');
  });

  it('stops the tab from closing over unsaved writing, and lets it close otherwise', async () => {
    await open(draft);
    const event = new Event('beforeunload', { cancelable: true }) as BeforeUnloadEvent;

    component.beforeUnload(event);
    expect(event.defaultPrevented).toBeFalse();
    component.contentChanged(text('Changed'));
    component.beforeUnload(event);

    expect(event.defaultPrevented).toBeTrue();
  });

  it('leaves when the writer says so, even with unsaved writing', async () => {
    await open(draft);
    component.contentChanged(text('Changed'));
    spyOn(window, 'confirm').and.returnValue(true);

    expect(component.canLeave()).toBeTrue();
  });
});

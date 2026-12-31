import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideLuxonDatetimeAdapter } from '@ng-matero/extensions-luxon-adapter';
import { DateTime } from 'luxon';
import { HttpErrorResponse } from '@angular/common/http';
import { of, Subject, throwError } from 'rxjs';
import { SeasonEditComponent } from './seasonEdit.component';
import { EventOrganizerService } from '@api/services/event-organizer.service';
import { SeasonRulesService } from '@api/services/season-rules.service';
import type { SeasonRulesDto } from '@api/models';
import { SeasonSettingsApiService } from '../api/seasonSettingsApi.service';
import { SeasonSettings } from '../api/seasonSettings';
import { BidDraftService } from '@api/services/bid-draft.service';

describe('SeasonEditComponent', () => {
  let fixture: ComponentFixture<SeasonEditComponent>;
  let component: SeasonEditComponent;
  let eventOrganizer: jasmine.SpyObj<EventOrganizerService>;
  let api: jasmine.SpyObj<SeasonSettingsApiService>;
  let drafts: jasmine.SpyObj<BidDraftService>;
  let rules: jasmine.SpyObj<SeasonRulesService>;
  const noRules: SeasonRulesDto = { seasonID: 0, isPublished: false, content: null, publishedAt: null, version: null };
  const someRules = (seasonID: number): SeasonRulesDto => ({ ...noRules, seasonID, content: '{"type":"doc"}', version: 'v1' });

  const t = DateTime.fromISO('2026-05-01T19:00:00');
  const season = (overrides: Partial<SeasonSettings> = {}): SeasonSettings => Object.assign(new SeasonSettings(), {
    seasonID: 4, seasonName: 'Season 4', gameVersionID: 6, leagueID: 1,
    signupsOpen: t, signupsClose: t, draftStart: t, seasonStart: t, seasonEnd: t,
    ...overrides
  });

  beforeEach(async () => {
    eventOrganizer = jasmine.createSpyObj<EventOrganizerService>('EventOrganizerService', ['getGameVersions', 'getLeagues']);
    api = jasmine.createSpyObj<SeasonSettingsApiService>('SeasonSettingsApiService', ['getSeason', 'getSeasons', 'upsertSeason']);
    rules = jasmine.createSpyObj<SeasonRulesService>('SeasonRulesService', ['getSeasonRules']);
    rules.getSeasonRules.and.callFake(({ seasonID }) => of({ ...noRules, seasonID }));
    eventOrganizer.getGameVersions.and.returnValue(of([{ gameVersionID: 1, name: 'Halo 3' }, { gameVersionID: 6, name: 'Halo Infinite' }]));
    eventOrganizer.getLeagues.and.returnValue(of([{ leagueID: 1, name: 'AGLA' }, { leagueID: 2, name: 'GWL' }]));
    api.getSeason.and.returnValue(of(season()));
    api.getSeasons.and.returnValue(of([season({ seasonID: 3, seasonName: 'Season 3' }), season()]));

    drafts = jasmine.createSpyObj<BidDraftService>('BidDraftService', ['getDraftSettings', 'setDraftSettings']);
    drafts.getDraftSettings.and.returnValue(of({ draftType: 'Snake', budget: 600, teamSize: 4, minimumBid: 10, minimumRaise: 10, bidSeconds: 300 }));
    drafts.setDraftSettings.and.returnValue(of(undefined));

    await TestBed.configureTestingModule({
      imports: [SeasonEditComponent],
      providers: [
        { provide: BidDraftService, useValue: drafts },
        provideRouter([]),
        provideLuxonDatetimeAdapter(),
        { provide: EventOrganizerService, useValue: eventOrganizer },
        { provide: SeasonSettingsApiService, useValue: api },
        { provide: SeasonRulesService, useValue: rules },
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(SeasonEditComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('seasonID', '4');
  });

  async function render(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  const saveButton = () => el().querySelector('form button[mat-flat-button]') as HTMLButtonElement;

  /** Opens a select and lists its options. */
  async function openSelect(name: string): Promise<string[]> {
    (el().querySelector(`mat-select[name="${name}"] .mat-mdc-select-trigger`) as HTMLElement).click();
    await fixture.whenStable();
    return Array.from(document.querySelectorAll('mat-option')).map(o => o.textContent!.trim());
  }

  /** Opens a select and picks the option with this text. */
  async function pick(name: string, text: string): Promise<void> {
    await openSelect(name);
    const option = Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === text)!;
    option.click();
    await fixture.whenStable();
  }

  /** Opens "Copy from" and picks the season with this name. */
  const pickCopyFrom = (name: string) => pick('copyFromSeasonID', name);

  it('starts a new, invalid season when the id is 0', async () => {
    fixture.componentRef.setInput('seasonID', '0');
    await render();

    expect(api.getSeason).not.toHaveBeenCalled();
    expect(saveButton().textContent).toContain('Create New Season');
    expect(saveButton().disabled).toBeTrue();
    expect(el().textContent).not.toContain('Edit Availability');
  });

  it('loads an existing season and offers to save and edit availability', async () => {
    await render();

    expect(api.getSeason).toHaveBeenCalledWith(4);
    expect(component.model().seasonName).toBe('Season 4');
    expect(saveButton().textContent).toContain('Save Season');
    expect(saveButton().disabled).toBeFalse();
    const availability = Array.from(el().querySelectorAll('a')).find(a => a.textContent!.includes('Edit Availability'))!;
    expect(availability.getAttribute('href')).toBe('/seasonAvailability/4');
  });

  for (const width of [390, 700])
    it(`keeps each hint within its field at ${width} px`, async () => {
      el().style.display = 'block';
      el().style.width = `${width}px`;
      await render();

      const spilled = Array.from(el().querySelectorAll('mat-form-field'))
        .filter(field => {
          const hint = field.querySelector('mat-hint');
          return hint && hint.getBoundingClientRect().bottom > field.getBoundingClientRect().bottom + 1;
        })
        .map(field => field.querySelector('mat-label')!.textContent);
      expect(spilled).toEqual([]);
    });

  it('only shows the copy options when copying from another season', async () => {
    await render();
    expect(el().querySelectorAll('mat-checkbox')).toHaveSize(0);

    component.model.update(model => ({ ...model, copyFromSeasonID: 3 }));
    await render();
    expect(el().querySelectorAll('mat-checkbox')).toHaveSize(4);
  });

  it('does not save an invalid form', async () => {
    fixture.componentRef.setInput('seasonID', '0');
    await render();
    component.onSubmit();
    expect(api.upsertSeason).not.toHaveBeenCalled();
  });

  it('saves a valid season and keeps the returned id', async () => {
    fixture.componentRef.setInput('seasonID', '0');
    api.getSeason.and.returnValue(of(season()));
    await render();
    component.model.set(season({ seasonID: 0 }));
    await render();
    api.upsertSeason.and.returnValue(of(12));
    const submitted = component.model();

    component.onSubmit();

    expect(api.upsertSeason).toHaveBeenCalledWith(submitted);
    expect(component.model().seasonID).toBe(12);
  });

  it('logs a failed save', async () => {
    await render();
    const log = spyOn(console, 'error');
    api.upsertSeason.and.returnValue(throwError(() => 'nope'));

    component.onSubmit();
    expect(log).toHaveBeenCalledWith('Failed to save the season', 'nope');
    expect(component.model().seasonID).toBe(4);
  });

  it('fills the form once the season arrives, without a manual detectChanges', async () => {
    const loaded = new Subject<SeasonSettings>();
    api.getSeason.and.returnValue(loaded);
    // Not whenStable before the answer: a resource still loading keeps the app unstable
    fixture.detectChanges();
    expect(el().textContent).not.toContain('Edit Availability');
    expect(el().querySelector('app-skeleton')).withContext('the form held by a skeleton').not.toBeNull();

    loaded.next(season({ seasonName: 'Arrived Later' }));
    loaded.complete();
    await fixture.whenStable();

    expect(el().querySelector<HTMLInputElement>('input[name="seasonName"]')?.value).toBe('Arrived Later');
    expect(el().querySelector('app-skeleton')).toBeNull();
    expect(el().textContent).toContain('Edit Availability');
  });

  it('allows season names up to the 100 characters the database holds', async () => {
    await render();
    const name = el().querySelector<HTMLInputElement>('input[name="seasonName"]')!;
    name.value = 'x'.repeat(100);
    name.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(name.classList).toContain('ng-valid');

    name.value = 'x'.repeat(101);
    name.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(name.classList).toContain('ng-invalid');
  });

  it('replaces the model on form edits instead of mutating the loaded season', async () => {
    await render();
    const loaded = component.model();
    const name = el().querySelector<HTMLInputElement>('input[name="seasonName"]')!;
    name.value = 'Renamed';
    name.dispatchEvent(new Event('input'));
    await pickCopyFrom('Season 3');

    expect(component.model()).not.toBe(loaded);
    expect(component.model().seasonName).toBe('Renamed');
    expect(loaded.seasonName).toBe('Season 4');
    expect(component.model().copyFromSeasonID).toBe(3);
    expect(el().querySelectorAll('mat-checkbox')).toHaveSize(4);
  });

  it('offers the other seasons to copy from, by name, and copying nothing', async () => {
    await render();
    const options = await openSelect('copyFromSeasonID');
    // Not the season being edited (Season 4) itself
    expect(options).toEqual(['Nothing (start empty)', 'Season 3']);
    (document.querySelectorAll('mat-option')[0] as HTMLElement).click();
    await fixture.whenStable();
    expect(component.model().copyFromSeasonID).toBeNull();
    expect(el().querySelectorAll('mat-checkbox')).toHaveSize(0);
  });

  it('still works when the season list fails to load', async () => {
    const err = spyOn(console, 'error');
    api.getSeasons.and.returnValue(throwError(() => 'down'));
    await render();
    expect(err).toHaveBeenCalledWith('Failed to load the seasons to copy from', 'down');
    expect(component.copyableSeasons()).toEqual([]);
    expect(saveButton().disabled).toBeFalse();
  });

  it('labels its fields for people, not with the field names', async () => {
    await render();
    const labels = Array.from(el().querySelectorAll('mat-label')).map(l => l.textContent!.trim());
    expect(labels).toEqual(['Season name', 'Game', 'League', 'Division', 'Format', 'Public from', 'Signups open', 'Signups close', 'Draft start', 'Season start', 'Season end', 'Draft type', 'Copy from']);
  });

  it('keeps a new season unannounced until a time is set', async () => {
    fixture.componentRef.setInput('seasonID', '0');
    await render();
    expect(component.model().publicAt ?? null).toBeNull();
    expect(el().querySelector<HTMLInputElement>('input[name="publicAt"]')!.required).toBeFalse();
  });

  it('shows and saves when a season is public from', async () => {
    const publicAt = DateTime.fromISO('2026-04-01T12:00:00');
    api.getSeason.and.returnValue(of(season({ publicAt })));
    api.upsertSeason.and.returnValue(of(4));
    await render();

    component.onSubmit();

    expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ publicAt }));
  });

  it('resets the form to the new season when the route moves to another season', async () => {
    api.getSeason.and.callFake((id: number) => of(season({ seasonID: id, seasonName: `Season ${id}` })));
    await render();
    component.patch({ seasonName: 'Unsaved edit' });

    fixture.componentRef.setInput('seasonID', '7');
    await render();

    expect(api.getSeason).toHaveBeenCalledWith(7);
    expect(component.model().seasonID).toBe(7);
    expect(el().querySelector<HTMLInputElement>('input[name="seasonName"]')!.value).toBe('Season 7');
    const availability = Array.from(el().querySelectorAll('a')).find(a => a.textContent!.includes('Edit Availability'))!;
    expect(availability.getAttribute('href')).toBe('/seasonAvailability/7');
  });

  it('empties the form for a new season, and drops the previous season when it arrives late', () => {
    const late = new Subject<SeasonSettings>();
    api.getSeason.and.returnValue(late);
    fixture.detectChanges();

    fixture.componentRef.setInput('seasonID', '0');
    // Synchronous: right after a canceled load, whenStable would wait on it
    fixture.detectChanges();
    late.next(season());
    fixture.detectChanges();

    expect(component.model().seasonID).toBeUndefined();
    expect(component.model().seasonName).toBeUndefined();
    expect(saveButton().textContent).toContain('Create New Season');
  });

  it('says a season that fails to load could not be, with no form to save a copy from', async () => {
    spyOn(console, 'error');
    api.getSeason.and.returnValue(throwError(() => new Error('down')));
    await render();
    expect(el().querySelector('[role="alert"]')!.textContent).toContain("The season couldn't be loaded.");
    expect(el().querySelector('form')).toBeNull();
  });

  it('keeps the empty form for a season that does not exist', async () => {
    api.getSeason.and.returnValue(of(null));
    await render();
    expect(el().querySelector<HTMLInputElement>('input[name="seasonName"]')!.value).toBe('');
  });

  describe('game, league and division', () => {
    it('starts a new season in the main league, with no game or division, and needs a game to save', async () => {
      fixture.componentRef.setInput('seasonID', '0');
      await render();
      expect(component.model().leagueID).toBe(1);
      expect(component.model().gameVersionID).toBeNull();
      expect(component.model().division).toBeNull();
      expect(component.model().format).toBe('LeagueSeason');

      component.model.set(season({ seasonID: 0, gameVersionID: null }));
      await render();
      expect(saveButton().disabled).withContext('no game yet').toBeTrue();
      component.onSubmit();
      expect(api.upsertSeason).not.toHaveBeenCalled();

      await pick('gameVersionID', 'Halo 3');
      fixture.detectChanges();
      expect(component.model().gameVersionID).toBe(1);
      expect(saveButton().disabled).toBeFalse();
    });

    it('offers the games there are', async () => {
      await render();
      expect(await openSelect('gameVersionID')).toEqual(['Halo 3', 'Halo Infinite']);
    });

    it('offers the leagues there are, and saves the one picked with the game', async () => {
      api.upsertSeason.and.returnValue(of(4));
      await render();
      expect(await openSelect('leagueID')).toEqual(['AGLA', 'GWL']);
      (Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === 'GWL')!).click();
      await fixture.whenStable();

      component.onSubmit();
      expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ gameVersionID: 6, leagueID: 2 }));
    });

    it('offers the formats, and saves the one picked', async () => {
      api.upsertSeason.and.returnValue(of(4));
      await render();
      expect(await openSelect('format')).toEqual(['League season', 'Tournament']);
      (Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === 'Tournament')!).click();
      await fixture.whenStable();

      component.onSubmit();
      expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ format: 'Tournament' }));
    });

    it('saves a division, at most 50 characters, and none when cleared', async () => {
      await render();
      const division = el().querySelector<HTMLInputElement>('input[name="division"]')!;
      division.value = 'Pro';
      division.dispatchEvent(new Event('input'));
      await fixture.whenStable();
      expect(component.model().division).toBe('Pro');

      division.value = 'x'.repeat(51);
      division.dispatchEvent(new Event('input'));
      await fixture.whenStable();
      fixture.detectChanges();
      expect(division.classList).toContain('ng-invalid');

      division.value = '';
      division.dispatchEvent(new Event('input'));
      await fixture.whenStable();
      expect(component.model().division).toBeNull();
    });

    it('still works when the games and leagues fail to load', async () => {
      const err = spyOn(console, 'error');
      eventOrganizer.getGameVersions.and.returnValue(throwError(() => 'no games'));
      eventOrganizer.getLeagues.and.returnValue(throwError(() => 'no leagues'));
      await render();
      expect(err).toHaveBeenCalledWith('Failed to load the game versions', 'no games');
      expect(err).toHaveBeenCalledWith('Failed to load the leagues', 'no leagues');
      expect(component.gameVersions()).toEqual([]);
      expect(saveButton().disabled).toBeFalse();
    });
  });

  it("copies from a season by its ID, saying which league a name that several seasons share is in", async () => {
    api.getSeasons.and.returnValue(of([
      season({ seasonID: 3, seasonName: 'Season 3', leagueID: 1 }),
      season({ seasonID: 7, seasonName: 'Season 3', leagueID: 2 }),
      season({ seasonID: 8, seasonName: 'Season 3', leagueID: 9 }),
      season({ seasonID: 5, seasonName: 'Summer', leagueID: 2 }),
      season(),
    ]));
    api.upsertSeason.and.returnValue(of(4));
    await render();
    expect(await openSelect('copyFromSeasonID')).toEqual(['Nothing (start empty)', 'Season 3 (AGLA)', 'Season 3 (GWL)', 'Season 3 (League 9)', 'Summer']);
    (Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === 'Season 3 (GWL)')!).click();
    await fixture.whenStable();
    expect(component.model().copyFromSeasonID).toBe(7);

    component.onSubmit();
    expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ copyFromSeasonID: 7 }));
  });

  it("saves the season's draft once the season is saved, when it was changed", async () => {
    api.upsertSeason.and.returnValue(of(4));
    await render();
    saveButton().click();
    expect(drafts.setDraftSettings).not.toHaveBeenCalled();

    await pick('draftType', 'Bid: the captains bid on the players');
    await render();
    saveButton().click();

    expect(drafts.setDraftSettings).toHaveBeenCalledOnceWith({ seasonID: 4, body: jasmine.objectContaining({ draftType: 'Bid', budget: 600 }) });
  });

  describe('Copy Rules', () => {
    const checkbox = (name: string) => el().querySelector<HTMLInputElement>(`mat-checkbox[name="${name}"] input`);

    async function copyFrom(seasonID: number): Promise<void> {
      await render();
      component.patch({ copyFromSeasonID: seasonID });
      await render();
    }

    it('is off, with a note, for a season that has no rules to copy, and the save asks for none', async () => {
      api.upsertSeason.and.returnValue(of(4));
      await copyFrom(3);

      expect(checkbox('copyRules')!.disabled).toBeTrue();
      expect(el().textContent).toContain('That season has no rules to copy.');
      component.patch({ copyRules: true });
      component.onSubmit();
      expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ copyRules: false, replaceRules: false }));
    });

    it('is on for a season with rules, and a season with none of its own is copied into without a warning', async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(seasonID === 3 ? someRules(3) : { ...noRules, seasonID }));
      api.upsertSeason.and.returnValue(of(4));
      await copyFrom(3);

      expect(checkbox('copyRules')!.disabled).toBeFalse();
      component.patch({ copyRules: true });
      await render();
      expect(el().querySelector('.copy-rules-warning')).toBeNull();
      component.onSubmit();
      expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ copyRules: true, replaceRules: false }));
    });

    it("warns that a season's own rules would be replaced, and does not save until the editor says to replace them", async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(someRules(seasonID)));
      api.upsertSeason.and.returnValue(of(4));
      await copyFrom(3);

      component.patch({ copyRules: true });
      await render();

      expect(el().querySelector('.copy-rules-warning')!.textContent).toContain('already has rules');
      expect(saveButton().disabled).toBeTrue();
      component.onSubmit();
      expect(api.upsertSeason).not.toHaveBeenCalled();

      component.patch({ replaceRules: true });
      await render();
      expect(saveButton().disabled).toBeFalse();
      component.onSubmit();
      expect(api.upsertSeason).toHaveBeenCalledWith(jasmine.objectContaining({ copyRules: true, replaceRules: true }));
    });

    it('copies the rules once: a second save of the form copies nothing again', async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(someRules(seasonID)));
      api.upsertSeason.and.returnValue(of(4));
      await copyFrom(3);
      component.patch({ copyRules: true, replaceRules: true });

      component.onSubmit();
      await render();
      component.onSubmit();

      expect(api.upsertSeason.calls.argsFor(0)[0]).toEqual(jasmine.objectContaining({ copyRules: true, replaceRules: true }));
      expect(api.upsertSeason.calls.argsFor(1)[0]).toEqual(jasmine.objectContaining({ copyRules: false, replaceRules: false }));
    });

    it("reads the season's own rules again after a save, so the next copy is asked about what is there now", async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(someRules(seasonID)));
      api.upsertSeason.and.returnValue(of(4));
      await copyFrom(3);
      const reads = () => rules.getSeasonRules.calls.allArgs().filter(([request]) => request.seasonID === 4).length;
      const before = reads();

      component.patch({ copyRules: true, replaceRules: true });
      component.onSubmit();
      await render();

      expect(reads()).toBeGreaterThan(before);
    });

    it("reads a new season's own rules once it has an ID, so a second save knows whether it has rules", async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(seasonID === 3 ? someRules(3) : { ...noRules, seasonID }));
      fixture.componentRef.setInput('seasonID', '0');
      await render();
      component.model.set(season({ seasonID: 0 }));
      await render();
      component.patch({ copyFromSeasonID: 3 });
      await render();
      component.patch({ copyRules: true });
      api.upsertSeason.and.returnValue(of(12));

      component.onSubmit();
      await render();

      expect(rules.getSeasonRules).toHaveBeenCalledWith({ seasonID: 12 });
    });

    it("says why a refused save was, and reads the season's own rules again: rules written meanwhile bring up the warning and the Replace box", async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(seasonID === 3 ? someRules(3) : { ...noRules, seasonID }));
      await copyFrom(3);
      component.patch({ copyRules: true });
      await render();
      expect(checkbox('replaceRules')).toBeNull();
      // Someone writes this season's first rules while the form is open; the server then refuses
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(someRules(seasonID)));
      api.upsertSeason.and.returnValue(throwError(() => new HttpErrorResponse({ status: 400, error: { detail: 'This season already has rules, and copying replaces them with a draft.' } })));
      spyOn(console, 'error');

      component.onSubmit();
      await render();

      expect(el().querySelector('.save-error')!.textContent).toContain('already has rules');
      expect(el().querySelector('.copy-rules-warning')).not.toBeNull();
      expect(checkbox('replaceRules')).not.toBeNull();
    });

    it('forgets the replace choice when another season is copied from', async () => {
      rules.getSeasonRules.and.callFake(({ seasonID }) => of(someRules(seasonID)));
      await copyFrom(3);
      component.patch({ copyRules: true, replaceRules: true });

      component.patch({ copyFromSeasonID: 2 });

      expect([component.model().copyRules, component.model().replaceRules]).toEqual([false, false]);
    });
  });
});

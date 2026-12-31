import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import type { TeamPagePlayerDto } from '@api/models';
import { chooseOption, optionLabels } from '@shared/testing/matSelect';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { DateTime } from 'luxon';
import { ChangeRosterDialogComponent } from './changeRosterDialog.component';
import { SEARCH_WAIT_MS } from './changeRosterDialog.store';

describe('ChangeRosterDialogComponent', () => {
  let fixture: ComponentFixture<ChangeRosterDialogComponent>;
  let component: ChangeRosterDialogComponent;
  let http: HttpTestingController;
  let dialogRef: jasmine.SpyObj<MatDialogRef<ChangeRosterDialogComponent, boolean>>;
  const el = () => fixture.nativeElement as HTMLElement;
  const save = () => Array.from(el().querySelectorAll('button')).at(-1)!;
  const selects = () => Array.from(el().querySelectorAll('mat-select'));

  const player = (userID: number, gamertag: string, isCaptain = false): TeamPagePlayerDto =>
    ({ teamPlayerID: userID, userID, gamertag, draftCaptainOrder: null, draftRound: null, isCaptain, region: null, joinedAt: null, joinedBy: null });

  beforeEach(async () => {
    dialogRef = jasmine.createSpyObj('MatDialogRef', ['close']);
    await TestBed.configureTestingModule({
      imports: [ChangeRosterDialogComponent],
      providers: [
        provideHttpClient(withXhr()), provideHttpClientTesting(), noMaterialAnimations,
        { provide: MatDialogRef, useValue: dialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { teamID: 7, seasonID: 2, teamName: 'Reds', seasonStart: '2026-01-01T00:00:00Z', players: [player(1, 'Grif', true), player(2, 'Simmons')] } },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ChangeRosterDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    http.expectOne('/api/seasons/2/draft/player-pool').flush([{ personID: 6, name: 'Tucker' }, { personID: 5, name: 'Church' }]);
    await settle();
  });

  afterEach(() => http.verify());

  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('adds a player who signed up and is on no team', () => {
    expect(save().disabled).toBeTrue();
    expect(optionLabels(fixture, selects()[0])).toEqual(['Church', 'Tucker']);
    chooseOption(fixture, selects()[0], 'Tucker');
    save().click();

    const sent = http.expectOne('/api/teams/7/roster');
    expect([sent.request.method, sent.request.body]).toEqual(['POST', { userID: 6, joinedAt: null }]);
    sent.flush(null);
    expect(dialogRef.close).toHaveBeenCalledOnceWith(true);
  });

  it('sends when the player joined, in UTC', () => {
    chooseOption(fixture, selects()[0], 'Tucker');
    const input = el().querySelector<HTMLInputElement>('input[type="datetime-local"]')!;
    expect(input.min).toBe(DateTime.fromISO('2025-12-31T00:00:00Z').toLocal().toFormat("yyyy-MM-dd'T'HH:mm"));
    input.value = '2026-02-01T18:30';
    input.dispatchEvent(new Event('input'));
    save().click();

    const sent = http.expectOne('/api/teams/7/roster');
    expect(sent.request.body).toEqual({ userID: 6, joinedAt: DateTime.fromISO('2026-02-01T18:30').toUTC().toISO() });
    sent.flush(null);
  });

  it('finds any other player by name, but none of the team already', async () => {
    component.find(' sar ');
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve, SEARCH_WAIT_MS + 50));
    http.expectOne('/api/search?q=sar').flush({ players: [{ userID: 2, name: 'Simmons' }, { userID: 9, name: 'Sarge' }], teams: [], seasons: [] });
    await settle();

    expect(component.found().map(p => p.name)).toEqual(['Sarge']);
    component.userID.set(9);
    component.find('');
    expect(component.userID()).withContext('a choice of the last search').toBeNull();
    await settle();
    expect(component.signedUp().map(p => p.name)).toEqual(['Church', 'Tucker']);
  });

  it('offers those who signed up first, then a search of all players', () => {
    const labels = Array.from(el().querySelectorAll('mat-label')).map(l => l.textContent!.trim());

    expect(labels.slice(0, 2)).toEqual(['Signed up, without a team', 'Search all players']);
  });

  it('says so, and still adds, a player who did not sign up', async () => {
    expect(el().querySelector('.cr-note')).withContext('nobody picked').toBeNull();
    chooseOption(fixture, selects()[0], 'Tucker');
    expect(el().querySelector('.cr-note')).withContext('one who signed up').toBeNull();

    component.find('sar');
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve, SEARCH_WAIT_MS + 50));
    http.expectOne('/api/search?q=sar').flush({ players: [{ userID: 9, name: 'Sarge' }], teams: [], seasons: [] });
    await settle();
    chooseOption(fixture, selects()[1], 'Sarge');
    fixture.detectChanges();
    expect(el().querySelector('.cr-note')!.textContent).toContain("didn't sign up for this season");
    save().click();

    const sent = http.expectOne('/api/teams/7/roster');
    expect(sent.request.body).toEqual({ userID: 9, joinedAt: null });
    sent.flush(null);
  });

  it('takes a player off with a reason, never the captain', () => {
    component.pickAction('remove');
    fixture.detectChanges();
    expect(optionLabels(fixture, selects()[0])).toEqual(['Simmons']);
    chooseOption(fixture, selects()[0], 'Simmons');
    component.save();
    http.expectNone('/api/teams/7/roster/remove');
    chooseOption(fixture, selects()[1], 'Quit the season early');
    save().click();

    const sent = http.expectOne('/api/teams/7/roster/remove');
    expect(sent.request.body).toEqual({ userID: 2, reason: 'QuitSeasonEarly', leftAt: null });
    sent.flush(null);
    expect(dialogRef.close).toHaveBeenCalledOnceWith(true);
  });

  it('sends when the player left, in UTC, and forgets a time given for another action', () => {
    component.at.set('2026-02-01T18:30');
    component.pickAction('remove');
    expect(component.at()).toBe('');
    fixture.detectChanges();
    chooseOption(fixture, selects()[0], 'Simmons');
    chooseOption(fixture, selects()[1], 'Banned');
    const input = el().querySelector<HTMLInputElement>('input[type="datetime-local"]')!;
    input.value = '2026-02-02T18:30';
    input.dispatchEvent(new Event('input'));
    save().click();

    const sent = http.expectOne('/api/teams/7/roster/remove');
    expect(sent.request.body).toEqual({ userID: 2, reason: 'Banned', leftAt: DateTime.fromISO('2026-02-02T18:30').toUTC().toISO() });
    sent.flush(null);
  });

  it('changes the captain, and stays open with the reason when refused', () => {
    component.pickAction('captain');
    fixture.detectChanges();
    chooseOption(fixture, selects()[0], 'Simmons');
    save().click();
    expect(component.saving()).toBeTrue();

    http.expectOne('/api/teams/7/roster/captain').flush({ detail: 'The season is over' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(el().querySelector('[role="alert"]')!.textContent).toContain('The season is over');
    expect(component.saving()).toBeFalse();
    expect(dialogRef.close).not.toHaveBeenCalled();

    component.cancel();
    expect(dialogRef.close).toHaveBeenCalledOnceWith(false);
  });
});

describe('ChangeRosterDialogComponent, while the draft still has players without a team', () => {
  let fixture: ComponentFixture<ChangeRosterDialogComponent>;
  const el = () => fixture.nativeElement as HTMLElement;

  async function open(draftOpen: boolean): Promise<void> {
    await TestBed.configureTestingModule({
      imports: [ChangeRosterDialogComponent],
      providers: [
        provideHttpClient(withXhr()), provideHttpClientTesting(), noMaterialAnimations,
        { provide: MatDialogRef, useValue: jasmine.createSpyObj('MatDialogRef', ['close']) },
        { provide: MAT_DIALOG_DATA, useValue: { teamID: 7, seasonID: 2, teamName: 'Reds', seasonStart: '2026-01-01T00:00:00Z', draftOpen, players: [] } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(ChangeRosterDialogComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/seasons/2/draft/player-pool').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('says, before saving, that changing the roster closes the draft board for good', async () => {
    await open(true);

    expect(el().querySelector('.cr-warning')!.textContent).toContain('closes the draft board for good');
    expect(el().querySelector('.cr-warning')!.textContent).withContext('players may or may not be waiting').not.toContain('waiting');
  });

  it('says nothing of it once the draft is over', async () => {
    await open(false);

    expect(el().querySelector('.cr-warning')).toBeNull();
  });
});

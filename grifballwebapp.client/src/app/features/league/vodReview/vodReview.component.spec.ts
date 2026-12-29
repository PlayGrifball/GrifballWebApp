import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, Subject, throwError } from 'rxjs';
import { VodService } from '@api/services/vod.service';
import type { VodReviewDto } from '@api/models';
import { suggestion, VodReviewComponent } from './vodReview.component';
import { chooseOption, optionLabels, selectedText } from '@shared/testing/matSelect';

function review(id: number, changes: Partial<VodReviewDto> = {}): VodReviewDto {
  return {
    vodID: id, youTubeVideoID: 'Hb2JmxJhQd8', title: `VOD ${id}`, publishedAt: '2026-10-16T00:00:00Z', durationSeconds: 6601,
    seasonID: 5, seasonName: 'Summer League 2026', seasonMatchID: null, teams: [{ teamID: 31, teamName: 'Low IQ' }],
    description: null, publishedAtIsApproximate: true, matchStatus: 'NeedsReview', matchNote: 'Only Low IQ found in Summer League 2026', ...changes,
  };
}

describe('VodReviewComponent', () => {
  let fixture: ComponentFixture<VodReviewComponent>;
  let api: jasmine.SpyObj<VodService>;
  let snackBar: jasmine.SpyObj<MatSnackBar>;
  const el = () => fixture.nativeElement as HTMLElement;
  const button = (label: string) => el().querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;
  const byText = (text: string) => Array.from(el().querySelectorAll<HTMLButtonElement>('button')).find(b => b.textContent!.trim() === text)!;

  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(rows: VodReviewDto[]): Promise<void> {
    api.getVodReview.and.returnValue(of(rows));
    fixture = TestBed.createComponent(VodReviewComponent);
    fixture.detectChanges();
    await settle();
  }

  beforeEach(() => {
    api = jasmine.createSpyObj<VodService>('VodService', ['getVodReview', 'getVodLinkSeasons', 'getVodLinkOptions', 'linkVod', 'dismissVod']);
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    api.linkVod.and.returnValue(of(undefined));
    api.dismissVod.and.returnValue(of(undefined));
    api.getVodLinkSeasons.and.returnValue(of([{ seasonID: 5, seasonName: 'Summer League 2026' }, { seasonID: 6, seasonName: 'Fall League 2026' }]));
    api.getVodLinkOptions.and.callFake(p => of(p.seasonID === 6
      ? { teams: [], matches: [] }
      : {
          teams: [{ teamID: 31, teamName: 'Low IQ' }, { teamID: 32, teamName: 'Reach for the Balls' }],
          matches: [{ seasonMatchID: 90, label: 'Low IQ vs Reach for the Balls · Oct 3, 2026', teamIDs: [31, 32] }],
        }));
    TestBed.configureTestingModule({
      imports: [VodReviewComponent],
      providers: [{ provide: VodService, useValue: api }, { provide: MatSnackBar, useValue: snackBar }],
    });
  });

  it('says when there is nothing to review', async () => {
    await create([]);
    expect(el().textContent).toContain('Nothing to review.');
  });

  it('says when the list could not be loaded', async () => {
    api.getVodReview.and.returnValue(throwError(() => new Error('down')));
    fixture = TestBed.createComponent(VodReviewComponent);
    fixture.detectChanges();
    await settle();
    expect(el().querySelector('[role=alert]')!.textContent).toContain("couldn't be loaded");
  });

  it('lists each VOD with its link, date, suggestion and note', async () => {
    await create([review(1), review(2, { seasonID: null, seasonName: null, teams: [], matchNote: null, publishedAtIsApproximate: false })]);

    const items = el().querySelectorAll('.vr-item');
    expect(items).toHaveSize(2);
    expect(items[0].querySelector<HTMLAnchorElement>('.vr-title')!.href).toBe('https://www.youtube.com/watch?v=Hb2JmxJhQd8');
    expect(items[0].textContent).toContain('(about)');
    expect(items[0].textContent).toContain('Suggested: Summer League 2026 · Low IQ');
    expect(items[0].textContent).toContain('Only Low IQ found');
    expect(items[1].textContent).toContain('Suggested: nothing');
    expect(items[1].textContent).not.toContain('(about)');
    expect(button('Accept the suggestion for VOD 2')).withContext('Nothing to accept').toBeNull();
  });

  it("accepts the matcher's suggestion", async () => {
    await create([review(1, { seasonMatchID: 90, teams: [{ teamID: 31, teamName: 'Low IQ' }, { teamID: 32, teamName: 'Reach for the Balls' }] })]);
    api.getVodReview.and.returnValue(of([]));

    button('Accept the suggestion for VOD 1').click();
    await settle();

    expect(api.linkVod).toHaveBeenCalledWith({ vodID: 1, body: { seasonID: 5, seasonMatchID: 90, teamIDs: [31, 32] } });
    expect(el().textContent).toContain('Nothing to review.');
  });

  it('dismisses a VOD', async () => {
    await create([review(1)]);
    api.getVodReview.and.returnValue(of([]));

    button('Dismiss VOD 1').click();
    await settle();

    expect(api.dismissVod).toHaveBeenCalledWith({ vodID: 1 });
    expect(el().textContent).toContain('Nothing to review.');
  });

  it('links a VOD by hand: a season, its match (which brings its teams) and teams', async () => {
    await create([review(1)]);

    button('Link VOD 1').click();
    await settle();
    expect(api.getVodLinkSeasons).toHaveBeenCalled();
    const season = el().querySelector('#vr-season')!;
    expect(season.closest('mat-form-field')!.querySelector('mat-label')!.textContent!.trim()).toBe('Season');
    expect(await selectedText(fixture, season)).withContext('The suggestion preselected').toBe('Summer League 2026');
    expect(optionLabels(fixture, season)).toEqual(['Choose a season', 'Summer League 2026', 'Fall League 2026']);
    const boxes = () => Array.from(el().querySelectorAll<HTMLInputElement>('.vr-team input'));
    expect(boxes().map(b => b.checked)).toEqual([true, false]);

    const match = el().querySelector('#vr-match')!;
    expect(await selectedText(fixture, match)).toBe('No match');
    chooseOption(fixture, match, 'Low IQ vs Reach for the Balls · Oct 3, 2026');
    await settle();
    expect(boxes().map(b => b.checked)).toEqual([true, true]);

    boxes()[0].click();
    await settle();
    chooseOption(fixture, match, 'No match');
    expect(fixture.componentInstance.seasonMatchID()).toBeNull();
    chooseOption(fixture, match, 'Low IQ vs Reach for the Balls · Oct 3, 2026');
    await settle();
    boxes()[0].click();
    await settle();
    byText('Save link').click();
    await settle();

    expect(api.linkVod).toHaveBeenCalledWith({ vodID: 1, body: { seasonID: 5, seasonMatchID: 90, teamIDs: [32] } });
    expect(el().querySelector('.vr-editor')).toBeNull();
  });

  it('starts over when another season is chosen, and cancels', async () => {
    await create([review(1, { seasonID: null, seasonName: null, teams: [] })]);

    button('Link VOD 1').click();
    await settle();
    expect(byText('Save link').disabled).toBeTrue();
    expect(el().querySelector('#vr-match')).withContext('No season yet').toBeNull();

    const season = el().querySelector('#vr-season')!;
    expect(await selectedText(fixture, season)).toBe('Choose a season');
    chooseOption(fixture, season, 'Fall League 2026');
    await settle();
    expect(api.getVodLinkOptions).toHaveBeenCalledWith({ seasonID: 6 });
    expect(el().querySelector('.vr-teams')!.textContent).toContain('This season has no teams.');
    expect(byText('Save link').disabled).toBeFalse();

    chooseOption(fixture, season, 'Choose a season');
    await settle();
    expect(fixture.componentInstance.seasonID()).toBeNull();
    fixture.componentInstance.save();
    expect(api.linkVod).not.toHaveBeenCalled();

    byText('Cancel').click();
    await settle();
    expect(el().querySelector('.vr-editor')).toBeNull();
  });

  it('says why a decision failed, and keeps the VOD', async () => {
    await create([review(1)]);
    const failure = new Subject<void>();
    api.dismissVod.and.returnValue(failure);

    button('Dismiss VOD 1').click();
    await settle();
    expect(button('Dismiss VOD 1').disabled).toBeTrue();
    failure.error(new HttpErrorResponse({ status: 404, error: 'gone' }));
    await settle();

    expect(snackBar.open).toHaveBeenCalled();
    expect(button('Dismiss VOD 1').disabled).toBeFalse();
    expect(el().querySelectorAll('.vr-item')).toHaveSize(1);
  });

  it('describes a suggestion', () => {
    expect(suggestion(review(1, { seasonMatchID: 9 }))).toBe('Summer League 2026 · Low IQ · their match');
    expect(suggestion(review(1, { teams: [] }))).toBe('Summer League 2026');
    expect(suggestion(review(1, { seasonID: null }))).toBeNull();
  });
});

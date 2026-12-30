import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ChangeDetectionStrategy, Component, signal, viewChild } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { DraftSettingsDto } from '@api/models';
import { chooseOption } from '@shared/testing/matSelect';
import { DraftSettingsComponent } from './draftSettings.component';

@Component({
  selector: 'app-season-form',
  imports: [FormsModule, DraftSettingsComponent],
  template: '<form><app-draft-settings [seasonID]="seasonID()" /></form>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class SeasonFormComponent {
  readonly seasonID = signal(5);
  readonly draft = viewChild.required(DraftSettingsComponent);
}

describe('DraftSettingsComponent', () => {
  let fixture: ComponentFixture<SeasonFormComponent>;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;
  const saved: DraftSettingsDto = { draftType: 'Bid', budget: 400, teamSize: 5, minimumBid: 20, minimumRaise: 5, bidSeconds: 30, extraPicks: 0 };

  beforeEach(() => {
    snackBar = jasmine.createSpyObj<MatSnackBar>('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      imports: [SeasonFormComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }],
    });
    fixture = TestBed.createComponent(SeasonFormComponent);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(settings?: DraftSettingsDto): Promise<void> {
    fixture.detectChanges();
    if (settings)
      http.expectOne('/api/seasons/5/draft/settings').flush(settings);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const input = (name: string) => (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>(`input[name="${name}"]`);
  const draftType = () => (fixture.nativeElement as HTMLElement).querySelector('mat-select')!;

  it("shows the season's draft, and saves it only once changed", async () => {
    await render(saved);
    expect(input('budget')!.value).toBe('400');
    expect(input('bidMinutes')!.value).toBe('0.5');
    fixture.componentInstance.draft().save(5);

    input('budget')!.value = '450';
    input('budget')!.dispatchEvent(new Event('input'));
    input('bidMinutes')!.value = '1.5';
    input('bidMinutes')!.dispatchEvent(new Event('input'));
    fixture.componentInstance.draft().save(5);

    const request = http.expectOne('/api/seasons/5/draft/settings');
    expect(request.request.body).toEqual({ ...saved, budget: 450, bidSeconds: 90 });
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.componentInstance.draft().save(5);
  });

  it("says a season's settings couldn't be loaded, and saves none in their place", async () => {
    fixture.detectChanges();
    http.expectOne('/api/seasons/5/draft/settings').flush(null, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    const form = fixture.nativeElement as HTMLElement;
    expect(form.querySelector('[role="alert"]')!.textContent).toContain("The draft settings couldn't be loaded");
    expect(form.querySelector('mat-select')).toBeNull();
    fixture.componentInstance.draft().patch({ draftType: 'Bid' });
    fixture.componentInstance.draft().save(5);
    http.expectNone('/api/seasons/5/draft/settings');
  });

  it('starts a new season as a snake draft, with the rules of a bid draft to set once chosen', async () => {
    fixture.componentInstance.seasonID.set(0);
    await render();
    expect(input('budget')).toBeNull();

    chooseOption(fixture, draftType(), 'Bid: the captains bid on the players');
    await render();
    expect(input('budget')!.value).toBe('600');
    expect(input('bidMinutes')!.value).toBe('5');
    fixture.componentInstance.draft().save(8);

    http.expectOne('/api/seasons/8/draft/settings').flush({ detail: "The draft has started: its type can't change now" }, { status: 400, statusText: 'Bad Request' });
    expect(snackBar.open).toHaveBeenCalledWith("Draft settings not saved: The draft has started: its type can't change now", 'Close');
  });
});

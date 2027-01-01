import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { SeasonDraftAwardsComponent } from './seasonDraftAwards.component';

describe('SeasonDraftAwardsComponent', () => {
  let http: HttpTestingController;
  const staff = signal(false);

  function create(): ComponentFixture<SeasonDraftAwardsComponent> {
    const fixture = TestBed.createComponent(SeasonDraftAwardsComponent);
    fixture.componentRef.setInput('seasonID', 12);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => {
    staff.set(false);
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(withXhr()), provideHttpClientTesting(),
        { provide: AccountService, useValue: { isEventOrganizer: staff, isSysAdmin: signal(false) } }],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('shows nothing, and asks for nothing, to anyone but staff', () => {
    const fixture = create();
    http.expectNone('/api/seasons/12/awards/staff');
    expect((fixture.nativeElement as HTMLElement).textContent!.trim()).toBe('');
  });

  it('shows nothing when the drafts could not be read', async () => {
    staff.set(true);
    const fixture = create();
    http.expectOne('/api/seasons/12/awards/staff').flush(null, { status: 500, statusText: 'Error' });
    await TestBed.inject(ApplicationRef).whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent!.trim()).toBe('');
  });

  it("shows staff the awards not published yet, and only those", async () => {
    staff.set(true);
    const fixture = create();
    http.expectOne('/api/seasons/12/awards/staff').flush([
      { name: 'MVP', isPublished: true, givenByStaff: true, winners: [{ userID: 7, teamID: null, name: 'Pete', teamName: null, value: null }] },
      { name: 'Best Duo', isPublished: false, givenByStaff: true, winners: [{ userID: 8, teamID: null, name: 'Bri', teamName: null, value: null }] },
      { name: 'Archive', isPublished: false, givenByStaff: false, winners: [{ userID: 9, teamID: null, name: 'Old', teamName: null, value: null }] },
    ]);
    await TestBed.inject(ApplicationRef).whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(Array.from(el.querySelectorAll('.award__name')).map(n => n.textContent!.trim())).toEqual(['Best Duo']);
    expect(el.querySelector('h2')!.textContent).toContain('not published yet');
    expect(el.querySelector('a[href="/seasonAwardsEdit/12"]')).not.toBeNull();
  });
});

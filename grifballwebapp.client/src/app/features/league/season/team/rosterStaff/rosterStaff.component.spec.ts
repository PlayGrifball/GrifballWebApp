import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import type { RosterChangeDto } from '@api/models';
import { Subject } from 'rxjs';
import { RosterStaffComponent } from './rosterStaff.component';

describe('RosterStaffComponent', () => {
  let fixture: ComponentFixture<RosterStaffComponent>;
  let http: HttpTestingController;
  let closed: Subject<boolean | undefined>;
  let dialog: jasmine.SpyObj<MatDialog>;
  const el = () => fixture.nativeElement as HTMLElement;
  const changes: RosterChangeDto[] = [
    { teamID: 7, teamName: 'Reds', userID: 9, gamertag: 'Tucker', at: '2026-02-03T12:00:00Z', joinedBy: null, leftBecause: 'Banned' },
  ];

  beforeEach(() => {
    closed = new Subject();
    dialog = jasmine.createSpyObj<MatDialog>('MatDialog', ['open']);
    dialog.open.and.returnValue({ afterClosed: () => closed } as unknown as ReturnType<MatDialog['open']>);
    TestBed.configureTestingModule({
      imports: [RosterStaffComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatDialog, useValue: dialog }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RosterStaffComponent);
    fixture.componentRef.setInput('teamID', 7);
    fixture.componentRef.setInput('seasonID', 2);
    fixture.componentRef.setInput('teamName', 'Reds');
    fixture.componentRef.setInput('seasonStart', '2026-01-01T00:00:00Z');
    fixture.componentRef.setInput('draftOpen', true);
    fixture.componentRef.setInput('players', []);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('shows the changes with why each player left, a skeleton until they are in', async () => {
    expect(el().querySelector('app-skeleton')).not.toBeNull();
    http.expectOne('/api/teams/7/roster/changes').flush(changes);
    await settle();

    expect(el().querySelector('app-skeleton')).toBeNull();
    expect(Array.from(el().querySelectorAll('li > span')).map(s => s.textContent!.trim())).toEqual(['Tucker left: banned', 'Feb 3, 2026']);
  });

  it('says there are none, or that they could not be loaded', async () => {
    http.expectOne('/api/teams/7/roster/changes').flush([]);
    await settle();
    expect(el().textContent).toContain('None since the draft.');

    fixture.componentRef.setInput('teamID', 8);
    fixture.detectChanges();
    http.expectOne('/api/teams/8/roster/changes').flush(null, { status: 500, statusText: 'Error' });
    await settle();
    expect(el().querySelector('[role="alert"]')).not.toBeNull();
  });

  it('opens the dialog for the team, and reads the changes again once saved', async () => {
    http.expectOne('/api/teams/7/roster/changes').flush([]);
    await settle();
    const changed = jasmine.createSpy('changed');
    fixture.componentInstance.changed.subscribe(changed);

    el().querySelector('button')!.click();
    expect(dialog.open.calls.mostRecent().args[1]!.data).toEqual({ teamID: 7, seasonID: 2, teamName: 'Reds', seasonStart: '2026-01-01T00:00:00Z', draftOpen: true, players: [] });
    closed.next(false);
    expect(changed).not.toHaveBeenCalled();

    closed.next(true);
    expect(changed).toHaveBeenCalledTimes(1);
    fixture.detectChanges();
    http.expectOne('/api/teams/7/roster/changes').flush(changes);
    await settle();
    expect(el().querySelectorAll('li')).toHaveSize(1);
  });
});

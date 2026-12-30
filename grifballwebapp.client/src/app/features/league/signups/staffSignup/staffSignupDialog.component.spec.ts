import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import type { SignupResponseDto } from '@api/models';
import { LeaderboardsService } from '@api/services/leaderboards.service';
import { SignupsService } from '@api/services/signups.service';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { AvailabilityService } from '../../availability.service';
import { StaffSignupDialogComponent, type StaffSignupDialogData } from './staffSignupDialog.component';

describe('StaffSignupDialogComponent', () => {
  let fixture: ComponentFixture<StaffSignupDialogComponent>;
  let component: StaffSignupDialogComponent;
  let api: jasmine.SpyObj<SignupsService>;
  let dialogRef: jasmine.SpyObj<MatDialogRef<StaffSignupDialogComponent>>;

  const response: SignupResponseDto = {
    seasonID: 3, userID: 7, personName: 'Ana', timestamp: '2026-01-07T19:00:00Z', teamName: 'Reds', willCaptain: true,
    requiresAssistanceDrafting: false, region: null,
    timeslots: [{ optionID: 41, dayOfWeek: 'Monday', time: '19:00:00', isChecked: true, noLongerOffered: null }, { optionID: 42, dayOfWeek: 'Monday', time: '20:00:00', isChecked: false, noLongerOffered: null }],
  };

  function setup(data: StaffSignupDialogData, configure?: (api: jasmine.SpyObj<SignupsService>) => void): void {
    api = jasmine.createSpyObj<SignupsService>('SignupsService', ['getSignupForStaff', 'addSignupByStaff', 'changeSignupByStaff']);
    api.getSignupForStaff.and.returnValue(of(response));
    api.changeSignupByStaff.and.returnValue(of({ playerNotice: '' }));
    api.addSignupByStaff.and.returnValue(of({ playerNotice: '' }));
    configure?.(api);
    dialogRef = jasmine.createSpyObj('MatDialogRef', ['close']);
    const availability = jasmine.createSpyObj<AvailabilityService>('AvailabilityService', ['getDif', 'parseTime']);
    availability.DayOfWeek = 'Day Of Week';
    availability.getDif.and.returnValue(0);
    availability.parseTime.and.callFake((t: string) => t);
    TestBed.configureTestingModule({
      imports: [StaffSignupDialogComponent],
      providers: [
        noMaterialAnimations,
        { provide: SignupsService, useValue: api },
        { provide: LeaderboardsService, useValue: jasmine.createSpyObj<LeaderboardsService>('LeaderboardsService', ['searchPlayers']) },
        { provide: AvailabilityService, useValue: availability },
        { provide: MatDialogRef, useValue: dialogRef },
        { provide: MAT_DIALOG_DATA, useValue: data },
      ],
    });
    fixture = TestBed.createComponent(StaffSignupDialogComponent);
    component = fixture.componentInstance;
  }

  const text = () => (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

  async function render(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it("corrects a player's signup: the form is theirs, with the signup form's own fields and times", async () => {
    setup({ seasonID: 3, player: { userID: 7, name: 'Ana' } });
    await render();

    const el = fixture.nativeElement as HTMLElement;
    expect(text()).toContain('Correct a signup');
    expect(text()).toContain('Ana');
    expect(el.querySelector('app-signup-fields')).not.toBeNull();
    expect(el.querySelector<HTMLInputElement>('input[name="teamName"]')!.value).toBe('Reds');
    expect(el.querySelectorAll('app-availability-table tr.mat-mdc-row')).toHaveSize(1);
    expect(el.querySelector('#staffSignupPlayer')).toBeNull();
  });

  it('saves the correction and closes', async () => {
    setup({ seasonID: 3, player: { userID: 7, name: 'Ana' } });
    await render();

    component.save(true);

    expect(api.changeSignupByStaff).toHaveBeenCalledOnceWith({
      seasonID: 3, userID: 7,
      body: { teamName: 'Reds', willCaptain: true, requiresAssistanceDrafting: false, timeslots: response.timeslots },
    });
    expect(dialogRef.close).toHaveBeenCalledOnceWith({ playerNotice: '' });
  });

  it('adds a signup for a player searched for: the search shows until one is picked, and it is added, not corrected', async () => {
    setup({ seasonID: 3, player: null });
    await render();
    expect(text()).toContain('Add a signup');
    expect((fixture.nativeElement as HTMLElement).querySelector('#staffSignupPlayer')).not.toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('app-signup-fields')).toBeNull();

    component.pick({ userID: 7, name: 'Ana', kind: 'Xbox' } as never);
    await render();
    component.save(true);

    expect(api.getSignupForStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 7, offset: 0 });
    expect(api.addSignupByStaff).toHaveBeenCalledTimes(1);
    expect(api.changeSignupByStaff).not.toHaveBeenCalled();
  });

  it('saves nothing for an invalid form, or before a player is picked, and cancel closes without saving', async () => {
    setup({ seasonID: 3, player: null });
    await render();

    component.save(true);
    component.pick({ userID: 7, name: 'Ana' } as never);
    component.save(false);
    component.cancel();

    expect(api.addSignupByStaff).not.toHaveBeenCalled();
    expect(dialogRef.close).toHaveBeenCalledOnceWith(false);
  });

  it('searches for the player typed, picks one to add the signup for, and can pick another', async () => {
    setup({ seasonID: 3, player: null });
    const search = TestBed.inject(LeaderboardsService) as jasmine.SpyObj<LeaderboardsService>;
    search.searchPlayers.and.returnValue(of([{ userID: 7, name: 'Ana', pastGamertag: null, matchedName: null, kind: 'Xbox', years: null }]));
    jasmine.clock().install();
    try {
      await render();

      component.search('An');
      jasmine.clock().tick(300);
      expect(search.searchPlayers).toHaveBeenCalledOnceWith({ query: 'An' });
      expect(component.results().map(r => r.name)).toEqual(['Ana']);

      component.pick(component.results()[0]);
      expect(api.getSignupForStaff).toHaveBeenCalledWith(jasmine.objectContaining({ seasonID: 3, userID: 7 }));
      expect(component.picked()).toBeTrue();
      expect(component.query()).toBe('');

      component.unpick();
      expect(component.picked()).toBeFalse();
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('offers to correct the signup of a player already signed up, in place of adding a second', async () => {
    setup({ seasonID: 3, player: null, signedUp: [7] });
    await render();

    component.pick({ userID: 7, name: 'Ana', kind: 'Xbox' } as never);
    await render();
    component.save(true);

    expect(text()).toContain('Correct a signup');
    expect(text()).toContain('already signed up');
    expect(api.changeSignupByStaff).toHaveBeenCalledTimes(1);
    expect(api.addSignupByStaff).not.toHaveBeenCalled();
  });

  it('goes back to adding when another player is picked', async () => {
    setup({ seasonID: 3, player: null, signedUp: [7] });
    await render();
    component.pick({ userID: 7, name: 'Ana', kind: 'Xbox' } as never);
    await render();

    component.unpick();
    await render();

    expect(text()).toContain('Add a signup');
  });

  it("keeps the player when correcting a signup that can't be loaded, and tries again on request", async () => {
    setup({ seasonID: 3, player: { userID: 7, name: 'Ana' } }, a => a.getSignupForStaff.and.returnValues(throwError(() => new HttpErrorResponse({ status: 500 })), of(response)));
    await render();

    expect(text()).toContain("The player's signup could not be loaded.");
    expect(text()).toContain('Ana');
    expect((fixture.nativeElement as HTMLElement).querySelector('#staffSignupPlayer')).toBeNull();

    Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button')).find(b => b.textContent!.trim() === 'Try again')!.click();
    await render();

    expect(api.getSignupForStaff).toHaveBeenCalledTimes(2);
    expect(text()).toContain('Willing to captain');
  });

  it("lets staff save a captain's signup with no team name", async () => {
    setup({ seasonID: 3, player: { userID: 7, name: 'Ana' } }, a => a.getSignupForStaff.and.returnValue(of({ ...response, teamName: null })));
    await render();

    const form = (fixture.nativeElement as HTMLElement).querySelector('button[type="submit"]') as HTMLButtonElement;

    expect(form.disabled).toBeFalse();
  });

  it('says Add a signup again when the load of a signed-up player fails and the search shows', async () => {
    setup({ seasonID: 3, player: null, signedUp: [7] }, a => a.getSignupForStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 }))));
    await render();

    component.pick({ userID: 7, name: 'Ana', kind: 'Xbox' } as never);
    await render();

    expect(text()).toContain('Add a signup');
    expect(text()).not.toContain('Correct a signup');
    expect(text()).toContain('Add signup');
    expect((fixture.nativeElement as HTMLElement).querySelector('#staffSignupPlayer')).not.toBeNull();
  });
});

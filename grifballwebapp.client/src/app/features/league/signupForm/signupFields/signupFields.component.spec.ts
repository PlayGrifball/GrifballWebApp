import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormsModule, NgForm } from '@angular/forms';
import type { SignupBodyDto } from '@api/models';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { AvailabilityService } from '../../availability.service';
import { SignupFieldsComponent } from './signupFields.component';

@Component({
  imports: [FormsModule, SignupFieldsComponent],
  template: `<form #form="ngForm"><app-signup-fields [(value)]="signup" [teamNameRequired]="required()" /></form>`,
})
class HostComponent {
  readonly required = signal(true);
  readonly signup = signal<SignupBodyDto>({
    teamName: 'Reds', willCaptain: true, requiresAssistanceDrafting: false,
    timeslots: [{ optionID: 41, dayOfWeek: 'Monday', time: '19:00:00', isChecked: false, noLongerOffered: null }],
  });
}

describe('SignupFieldsComponent', () => {
  let fixture: ComponentFixture<HostComponent>;

  beforeEach(async () => {
    const availability = jasmine.createSpyObj<AvailabilityService>('AvailabilityService', ['parseTime']);
    availability.DayOfWeek = 'Day Of Week';
    availability.parseTime.and.callFake((t: string) => t);
    await TestBed.configureTestingModule({
      imports: [HostComponent],
      providers: [noMaterialAnimations, { provide: AvailabilityService, useValue: availability }],
    }).compileComponents();
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  });

  const el = () => fixture.nativeElement as HTMLElement;

  it("shows the signup's choices, and its fields are the form around it's controls", () => {
    const form = fixture.debugElement.children[0].injector.get(NgForm);

    expect(el().querySelector<HTMLInputElement>('input[name="teamName"]')!.value).toBe('Reds');
    expect(Object.keys(form.controls)).toEqual(jasmine.arrayContaining(['willCaptain', 'teamName', 'requiresAssistanceDrafting']));
    expect(el().querySelectorAll('app-availability-table tr.mat-mdc-row')).toHaveSize(1);
  });

  it('is invalid for a captain without a team name, and every edit replaces the signup', async () => {
    const form = fixture.debugElement.children[0].injector.get(NgForm);
    const team = el().querySelector<HTMLInputElement>('input[name="teamName"]')!;

    team.value = '';
    team.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(form.valid).toBeFalse();
    expect(fixture.componentInstance.signup().teamName).toBe('');

    el().querySelector<HTMLInputElement>('app-availability-table mat-checkbox input')!.click();
    await fixture.whenStable();
    expect(fixture.componentInstance.signup().timeslots[0].isChecked).toBeTrue();
  });

  it("asks a captain for a team name by default, as the player's own form does, and staff's form may leave it out", async () => {
    const form = fixture.debugElement.children[0].injector.get(NgForm);
    const host = fixture.componentInstance;
    host.signup.update(s => ({ ...s, teamName: null }));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(form.valid).toBeFalse();

    host.required.set(false);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(form.valid).toBeTrue();
  });
});

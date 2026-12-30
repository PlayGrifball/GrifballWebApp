import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { StaffWithdrawDialogComponent } from './staffWithdrawDialog.component';

describe('StaffWithdrawDialogComponent', () => {
  let fixture: ComponentFixture<StaffWithdrawDialogComponent>;
  let component: StaffWithdrawDialogComponent;
  let dialogRef: jasmine.SpyObj<MatDialogRef<StaffWithdrawDialogComponent>>;

  beforeEach(async () => {
    dialogRef = jasmine.createSpyObj('MatDialogRef', ['close']);
    await TestBed.configureTestingModule({
      imports: [StaffWithdrawDialogComponent],
      providers: [noMaterialAnimations, { provide: MatDialogRef, useValue: dialogRef }, { provide: MAT_DIALOG_DATA, useValue: { playerName: 'Ana' } }],
    }).compileComponents();
    fixture = TestBed.createComponent(StaffWithdrawDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  const text = () => (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

  it("names the player and offers both choices, they can't sign up again being the one picked", () => {
    expect(text()).toContain('Withdraw Ana');
    expect(text()).toContain('Can sign up again');
    expect(text()).toContain("Can't sign up again this season");
    expect(component.canSignUpAgain()).toBeFalse();
  });

  it('withdraws with the choice made, and closes without one when canceled', () => {
    component.canSignUpAgain.set(true);
    component.reason.set('  Left the league  ');

    component.confirm();
    component.cancel();

    expect(dialogRef.close.calls.allArgs()).toEqual([[{ canSignUpAgain: true, reason: 'Left the league' }], [undefined]]);
  });

  it('asks for an optional reason the player sees, of at most 300 characters, and gives none when it is left blank', () => {
    const el = fixture.nativeElement as HTMLElement;
    const box = el.querySelector('textarea')!;

    component.reason.set('   ');
    component.confirm();

    expect(box.getAttribute('maxlength')).toBe('300');
    expect(text()).toContain('the player sees');
    expect(dialogRef.close).toHaveBeenCalledOnceWith({ canSignUpAgain: false, reason: null });
  });
});

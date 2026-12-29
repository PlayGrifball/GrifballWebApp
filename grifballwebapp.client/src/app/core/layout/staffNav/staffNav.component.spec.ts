import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AccountService } from '../../auth/account.service';
import { StaffNavComponent } from './staffNav.component';

describe('StaffNavComponent', () => {
  const isSysAdmin = signal(false);
  let fixture: ComponentFixture<StaffNavComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const titles = () => Array.from(el().querySelectorAll('a')).map(a => a.textContent!.trim());

  beforeEach(() => {
    isSysAdmin.set(false);
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: AccountService, useValue: { isSysAdmin } }] });
    fixture = TestBed.createComponent(StaffNavComponent);
    fixture.detectChanges();
  });

  it("lists the staff's pages, a sysadmin's only to them", () => {
    expect(titles()).toEqual(['Dashboard', 'Seasons', 'Late League', 'Stat Flags', 'Audit Log', 'Court Models', 'Excel Exporter']);

    isSysAdmin.set(true);
    fixture.detectChanges();
    expect(titles().slice(-2)).toEqual(['User Management', 'SysAdmin']);
  });

  it('opens and closes with its button, and closes once a page is picked', () => {
    const button = el().querySelector('button')!;
    button.click();
    fixture.detectChanges();
    expect(button.getAttribute('aria-expanded')).toBe('true');
    expect(el().querySelector('.staff-nav__links--open')).not.toBeNull();

    el().querySelector('a')!.click();
    fixture.detectChanges();
    expect(button.getAttribute('aria-expanded')).toBe('false');
  });
});

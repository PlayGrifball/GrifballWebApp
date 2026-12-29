import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StaffNavComponent } from './staffNav.component';

describe('StaffNavComponent', () => {
  let fixture: ComponentFixture<StaffNavComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const titles = () => Array.from(el().querySelectorAll('a')).map(a => a.textContent!.trim());

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    fixture = TestBed.createComponent(StaffNavComponent);
    fixture.componentRef.setInput('area', 'commissioner');
    fixture.detectChanges();
  });

  it("lists the commissioners' pages, and none of the sysadmins'", () => {
    expect(titles()).toEqual(['Dashboard', 'Seasons', 'Late League', 'Stat Flags', 'VOD Review', 'Audit Log', 'Excel Exporter']);
    expect(el().querySelector('nav')!.getAttribute('aria-label')).toBe('Commissioner');
  });

  it("lists the sysadmins' pages on theirs, user management among them", () => {
    fixture.componentRef.setInput('area', 'sysadmin');
    fixture.detectChanges();
    expect(titles()).toEqual(['Overview', 'User Management', 'Historical Import', 'Jobs', 'Court Models', 'Telemetry', 'Infinite Client', 'Database Backup']);
    expect(el().querySelector('button')!.textContent).toContain('SysAdmin menu');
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

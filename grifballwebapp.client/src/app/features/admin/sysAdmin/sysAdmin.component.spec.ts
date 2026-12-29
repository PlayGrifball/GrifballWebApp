import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { SysAdminComponent } from './sysAdmin.component';

describe('SysAdminComponent', () => {
  let fixture: ComponentFixture<SysAdminComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SysAdminComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(SysAdminComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/gamertag-claims?status=Pending').flush([{}, {}, {}]);
    await fixture.whenStable();
  });

  it('says how many gamertag claims wait, on their card alone', () => {
    const waiting = [...(fixture.nativeElement as HTMLElement).querySelectorAll('.hud-label--accent')];
    expect(waiting.map(w => w.textContent)).toEqual(['3 to decide']);
    expect(waiting[0].closest('a')!.getAttribute('href')).toBe('/usermanagement/claims');
  });

  it('links to each sysadmin tool', () => {
    const links = [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLAnchorElement>('a.hud-card')];
    expect(links.map(a => [a.querySelector('.hud-card__title')?.textContent, a.getAttribute('href')])).toEqual([
      ['User Management', '/usermanagement'],
      ['Gamertag Claims', '/usermanagement/claims'],
      ['Historical Import', '/sysadmin/historicalimport'],
      ['Jobs', '/sysadmin/jobs'],
      ['Court Models', '/court-models'],
      ['Telemetry', '/sysadmin/telemetry'],
      ['Infinite Client', '/infiniteclient'],
      ['Database Backup', '/sysadmin/databasebackup'],
    ]);
  });
});

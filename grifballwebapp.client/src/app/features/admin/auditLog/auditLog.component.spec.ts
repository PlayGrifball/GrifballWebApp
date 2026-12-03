import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { StaffActionDto } from '@api/models';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { AuditLogComponent } from './auditLog.component';

describe('AuditLogComponent', () => {
  let fixture: ComponentFixture<AuditLogComponent>;
  let http: HttpTestingController;

  const entries: StaffActionDto[] = [
    { staffActionID: 2, occurredAt: '2026-12-02T18:30:00Z', actorUserID: 7, actorName: 'Commish', action: 'Season edited', summary: 'Winter', link: '/season/12' },
    { staffActionID: 1, occurredAt: '2026-12-02T18:00:00Z', actorUserID: 8, actorName: null, action: 'Match canceled', summary: 'Match 4', link: null },
  ];

  const el = () => fixture.nativeElement as HTMLElement;
  const rows = () => Array.from(el().querySelectorAll('tr[mat-row], tr.mat-mdc-row'));

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AuditLogComponent],
      providers: [noMaterialAnimations, provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AuditLogComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function answer(results: StaffActionDto[]): Promise<void> {
    http.expectOne(r => r.url === '/api/staff-actions').flush({ totalCount: results.length, results });
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('has the columns When, Who, Action and Summary', async () => {
    await answer([]);

    expect(Array.from(el().querySelectorAll('th')).map(th => th.textContent!.trim())).toEqual(['When', 'Who', 'Action', 'Summary']);
  });

  it('lists each entry, who linking to their profile', async () => {
    await answer(entries);

    const cells = rows().map(row => Array.from(row.querySelectorAll('td')));
    expect(cells).toHaveSize(2);
    expect(cells[0][1].textContent!.trim()).toBe('Commish');
    expect(cells[0][1].querySelector('a')!.getAttribute('href')).toBe('/profile/7');
    expect(cells[0][2].textContent!.trim()).toBe('Season edited');
    expect(cells[1][1].textContent!.trim()).toBe('User 8');
  });

  it('links the summary to the page of what changed, when it has one', async () => {
    await answer(entries);

    const [withLink, withoutLink] = rows().map(row => Array.from(row.querySelectorAll('td'))[3]);
    expect(withLink.querySelector('a')!.getAttribute('href')).toBe('/season/12');
    expect(withLink.textContent!.trim()).toBe('Winter');
    expect(withoutLink.querySelector('a')).toBeNull();
    expect(withoutLink.textContent!.trim()).toBe('Match 4');
  });

  it('shows the time of each entry', async () => {
    await answer(entries);

    expect(rows()[0].querySelector('td')!.textContent).toMatch(/\d{1,2}\/\d{1,2}\/26/);
  });

  it('reads each column of an entry as plain text too (the cell a template replaces)', async () => {
    await answer([]);
    const [entry, nameless] = entries;
    const cells = (row: StaffActionDto) => fixture.componentInstance.columns.map(column => column.cell(row));

    expect(cells(entry)).toEqual(['2026-12-02T18:30:00Z', 'Commish', 'Season edited', 'Winter']);
    expect(cells(nameless)[1]).toBe('User 8');
  });

  it('says so when the log is empty', async () => {
    await answer([]);

    expect(el().textContent).toContain('No results found.');
  });
});

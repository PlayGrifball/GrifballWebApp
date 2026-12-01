import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { MatDialog } from '@angular/material/dialog';
import { SourceButtonComponent } from './sourceButton.component';
import { SourceDialogComponent } from './sourceDialog.component';

describe('SourceButtonComponent', () => {
  let fixture: ComponentFixture<SourceButtonComponent>;
  let http: HttpTestingController;
  let dialog: jasmine.SpyObj<MatDialog>;

  beforeEach(() => {
    dialog = jasmine.createSpyObj<MatDialog>('MatDialog', ['open']);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatDialog, useValue: dialog }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SourceButtonComponent);
    fixture.componentRef.setInput('page', 'Team');
  });

  afterEach(() => http.verify());

  const button = () => (fixture.nativeElement as HTMLElement).querySelector('button');

  async function counted(key: number, answer: (request: TestRequest) => void): Promise<void> {
    fixture.componentRef.setInput('key', key);
    TestBed.tick();
    const request = http.expectOne(r => r.url === `/api/sources/Team/${key}`);
    expect(request.request.params.get('take')).toBe('0');
    answer(request);
    await fixture.whenStable();
  }

  it('shows when the page has sources, and opens them', async () => {
    await counted(7, r => r.flush({ total: 3, rows: [] }));

    expect(button()!.textContent!.trim()).toBe('View sources');
    expect(fixture.nativeElement.textContent).not.toContain('·');
    await fixture.componentInstance.open();
    expect(dialog.open).toHaveBeenCalledOnceWith(SourceDialogComponent, jasmine.objectContaining({ data: { page: 'Team', key: '7' } }));
  });

  it('opens one dialog however often it is clicked while that loads', async () => {
    await counted(7, r => r.flush({ total: 3, rows: [] }));

    await Promise.all([fixture.componentInstance.open(), fixture.componentInstance.open()]);

    expect(dialog.open).toHaveBeenCalledTimes(1);
  });

  it('opens nothing for a page left while the dialog loads', async () => {
    await counted(7, r => r.flush({ total: 3, rows: [] }));

    const opening = fixture.componentInstance.open();
    fixture.destroy();
    await opening;

    expect(dialog.open).not.toHaveBeenCalled();
  });

  it('stays away from a page with nothing recorded', async () => {
    await counted(7, r => r.flush({ total: 0, rows: [] }));

    expect(button()).toBeNull();
  });

  it('puts a dot before the link when asked to, and only with the link', async () => {
    fixture.componentRef.setInput('dot', true);
    await counted(7, r => r.flush({ total: 1, rows: [] }));
    expect(fixture.nativeElement.textContent).toContain('·');

    await counted(8, r => r.flush({ total: 0, rows: [] }));
    expect(fixture.nativeElement.textContent).not.toContain('·');
  });

  it('stays away when counting fails', async () => {
    await counted(7, r => r.flush('no', { status: 500, statusText: 'Error' }));

    expect(button()).toBeNull();
  });

  it('asks nothing while the page has no ID', async () => {
    fixture.componentRef.setInput('key', 0);
    await fixture.whenStable();
    await fixture.componentInstance.open();

    http.expectNone(() => true);
    expect(dialog.open).not.toHaveBeenCalled();
  });
});

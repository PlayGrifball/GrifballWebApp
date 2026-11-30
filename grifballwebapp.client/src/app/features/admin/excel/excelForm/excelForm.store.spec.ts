import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ExcelFormStore } from './excelForm.store';

const sheet = { name: 'League', spreadsheetID: 'abc', sheetName: 'Matches' };

describe('ExcelFormStore', () => {
  let store: ExcelFormStore;
  let http: HttpTestingController;
  let open: jasmine.Spy;

  beforeEach(() => {
    spyOn(console, 'info');
    spyOn(console, 'error');
    TestBed.configureTestingModule({ providers: [ExcelFormStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(ExcelFormStore);
    http = TestBed.inject(HttpTestingController);
    open = spyOn(TestBed.inject(MatSnackBar), 'open');
  });

  afterEach(() => http.verify());

  it('appends a match to the sheet, waiting until it answers, whatever it answers', () => {
    store.appendMatch('m-1', sheet);
    expect(store.submittingMatch()).toBeTrue();
    const append = http.expectOne({ method: 'POST', url: '/api/matches/m-1/append-to-sheet' });
    expect(append.request.body).toEqual(sheet);
    append.flush({});
    expect(store.submittingMatch()).toBeFalse();

    store.appendMatch('m-2', sheet);
    http.expectOne('/api/matches/m-2/append-to-sheet').flush('x', { status: 500, statusText: 'Server Error' });
    expect(store.submittingMatch()).toBeFalse();
  });

  it('says the match was appended', () => {
    store.appendMatch('m-1', sheet);
    expect(open).not.toHaveBeenCalled();
    http.expectOne('/api/matches/m-1/append-to-sheet').flush(null, { status: 204, statusText: 'No Content' });
    expect(open).toHaveBeenCalledOnceWith('Match appended to the sheet', 'Close', { duration: 4000 });
  });

  it('says why the match could not be appended', () => {
    store.appendMatch('m-1', sheet);
    http.expectOne('/api/matches/m-1/append-to-sheet').flush({ title: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    expect(open).toHaveBeenCalledOnceWith('Forbidden', 'Close');

    open.calls.reset();
    store.appendMatch('m-2', sheet);
    http.expectOne('/api/matches/m-2/append-to-sheet').flush(null, { status: 400, statusText: 'Bad Request' });
    expect(open).toHaveBeenCalledOnceWith("Couldn't append the match to the sheet", 'Close');
  });

  it("leaves a server error, and no answer, to the app's error notice", () => {
    store.appendMatch('m-1', sheet);
    http.expectOne('/api/matches/m-1/append-to-sheet').flush(null, { status: 500, statusText: 'Server Error' });
    store.appendMatch('m-2', sheet);
    http.expectOne('/api/matches/m-2/append-to-sheet').error(new ProgressEvent('error'));

    expect(open).not.toHaveBeenCalled();
  });
});

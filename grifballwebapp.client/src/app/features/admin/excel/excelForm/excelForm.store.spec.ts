import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ExcelFormStore } from './excelForm.store';

const sheet = { name: 'League', spreadsheetID: 'abc', sheetName: 'Matches' };

describe('ExcelFormStore', () => {
  let store: ExcelFormStore;
  let http: HttpTestingController;

  beforeEach(() => {
    spyOn(console, 'info');
    spyOn(console, 'error');
    TestBed.configureTestingModule({ providers: [ExcelFormStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(ExcelFormStore);
    http = TestBed.inject(HttpTestingController);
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
});

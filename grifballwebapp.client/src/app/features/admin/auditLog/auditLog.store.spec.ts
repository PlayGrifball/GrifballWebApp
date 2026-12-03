import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuditLogStore } from './auditLog.store';

describe('AuditLogStore', () => {
  let store: AuditLogStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [AuditLogStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(AuditLogStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('asks for the page of the log the table asks for', () => {
    store.request({ pageNumber: 3, pageSize: 20 }).subscribe();

    const page = http.expectOne(r => r.url === '/api/staff-actions');
    expect(page.request.params.get('pageNumber')).toBe('3');
    expect(page.request.params.get('pageSize')).toBe('20');
    page.flush({ totalCount: 0, results: [] });
  });
});

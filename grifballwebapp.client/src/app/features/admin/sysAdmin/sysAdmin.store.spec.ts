import { ApplicationRef } from '@angular/core';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SysAdminStore } from './sysAdmin.store';

describe('SysAdminStore', () => {
  const url = '/api/gamertag-claims?status=Pending';
  let store: SysAdminStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [SysAdminStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(SysAdminStore);
    http = TestBed.inject(HttpTestingController);
    TestBed.tick();
  });

  afterEach(() => http.verify());

  it('counts the gamertag claims to decide', async () => {
    expect(store.pendingClaims()).toBe(0);
    http.expectOne(url).flush([{}, {}]);
    await TestBed.inject(ApplicationRef).whenStable();
    expect(store.pendingClaims()).toBe(2);
  });

  it('counts none when they could not be read', async () => {
    http.expectOne(url).flush('x', { status: 500, statusText: 'Server Error' });
    await TestBed.inject(ApplicationRef).whenStable();
    expect(store.pendingClaims()).toBe(0);
  });
});

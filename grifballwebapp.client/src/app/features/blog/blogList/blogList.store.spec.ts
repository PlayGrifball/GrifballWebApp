import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AccountService } from '@core/auth/account.service';
import { BlogListStore } from './blogList.store';

describe('BlogListStore', () => {
  it('loads the posts again when someone else signs in', async () => {
    const personID = signal<number | null>(null);
    TestBed.configureTestingModule({
      providers: [BlogListStore, provideHttpClient(), provideHttpClientTesting(), { provide: AccountService, useValue: { personID } }],
    });
    const store = TestBed.inject(BlogListStore);
    const http = TestBed.inject(HttpTestingController);
    const app = TestBed.inject(ApplicationRef);
    app.tick();
    http.expectOne('/api/blog/posts').flush([]);
    await app.whenStable();

    personID.set(1);
    app.tick();

    http.expectOne('/api/blog/posts').flush([]);
    await app.whenStable();
    expect(store.posts()).toEqual([]);
    http.verify();
  });
});

import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AccountService } from '@core/auth/account.service';
import { BlogCommentsStore } from './blogComments.store';

describe('BlogCommentsStore', () => {
  let store: BlogCommentsStore;
  let http: HttpTestingController;
  let app: ApplicationRef;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [BlogCommentsStore, provideHttpClient(), provideHttpClientTesting(), { provide: AccountService, useValue: { personID: signal(null) } }],
    });
    store = TestBed.inject(BlogCommentsStore);
    http = TestBed.inject(HttpTestingController);
    app = TestBed.inject(ApplicationRef);
  });

  afterEach(() => http.verify());

  it('asks for nothing until it has the post', () => {
    app.tick();

    http.expectNone(() => true);
    expect(store.comments()).toEqual([]);
  });

  it('is busy while it deletes, and says when that failed', () => {
    store.blogPostID.use(signal(4));
    app.tick();
    http.expectOne('/api/blog/posts/4/comments').flush([]);

    store.remove(9);
    expect(store.busy()).toBeTrue();
    http.expectOne('/api/blog/comments/9/delete').flush(null, { status: 403, statusText: 'Forbidden' });

    expect(store.busy()).toBeFalse();
    expect(store.error()).toBe('Failed to delete the comment');
  });
});

import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AccountService } from '@core/auth/account.service';
import { BlogPostStore } from './blogPost.store';

describe('BlogPostStore', () => {
  it('asks for nothing until it has the post to show', async () => {
    TestBed.configureTestingModule({
      providers: [BlogPostStore, provideHttpClient(), provideHttpClientTesting(), { provide: AccountService, useValue: { personID: signal(null) } }],
    });
    const store = TestBed.inject(BlogPostStore);
    const http = TestBed.inject(HttpTestingController);
    const app = TestBed.inject(ApplicationRef);
    app.tick();
    http.expectNone(() => true);

    store.blogPostID.use(signal(7));
    app.tick();
    http.expectOne('/api/blog/posts/7').flush(null, { status: 404, statusText: 'Not Found' });
    await app.whenStable();

    expect(store.missing()).toBeTrue();
    expect(store.post()).toBeNull();
    http.verify();
  });
});

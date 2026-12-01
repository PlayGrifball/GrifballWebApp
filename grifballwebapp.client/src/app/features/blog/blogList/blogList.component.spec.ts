import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { BlogPostSummaryDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { BlogListComponent } from './blogList.component';

const posts: BlogPostSummaryDto[] = [
  { blogPostID: 2, title: 'Coming soon', excerpt: '', imageUrl: null, authorName: null, publishedAt: null },
  { blogPostID: 1, title: 'Interview', excerpt: 'We sat down', imageUrl: null, authorName: 'Spence', publishedAt: '2026-11-30T12:00:00Z' },
];

describe('BlogListComponent', () => {
  let fixture: ComponentFixture<BlogListComponent>;
  let http: HttpTestingController;
  const writer = signal(false);
  const element = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    writer.set(false);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: AccountService, useValue: { personID: signal(null), isBlogWriter: writer } },
      ],
    });
    fixture = TestBed.createComponent(BlogListComponent);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function answer(body: BlogPostSummaryDto[]): Promise<void> {
    http.expectOne('/api/blog/posts').flush(body);
    await fixture.whenStable();
  }

  it('shows a skeleton, then each post with its date or that it is a draft', async () => {
    expect(element().querySelector('app-skeleton')).not.toBeNull();

    await answer(posts);

    const articles = element().querySelectorAll('article');
    expect(element().querySelector('app-skeleton')).toBeNull();
    expect(articles).toHaveSize(2);
    expect(articles[0].textContent).toContain('Draft');
    expect(articles[1].textContent).toContain('Spence');
    expect(articles[1].querySelector('time')!.getAttribute('datetime')).toBe('2026-11-30T12:00:00Z');
    expect(articles[1].querySelector('a')!.getAttribute('href')).toBe('/blog/1');
  });

  it('offers a new post to writers alone', async () => {
    await answer([]);
    expect(element().textContent).toContain('No posts yet.');
    expect(element().querySelector('a[href="/blog/new"]')).toBeNull();

    writer.set(true);
    await fixture.whenStable();

    expect(element().querySelector('a[href="/blog/new"]')).not.toBeNull();
  });

  it('says when the posts failed to load', async () => {
    http.expectOne('/api/blog/posts').flush(null, { status: 500, statusText: 'Server error' });
    await fixture.whenStable();

    expect(element().textContent).toContain('Failed to load the blog posts');
  });
});

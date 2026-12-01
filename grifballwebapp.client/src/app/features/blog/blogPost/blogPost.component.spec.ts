import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import type { BlogPostDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { BlogPostComponent } from './blogPost.component';

const post: BlogPostDto = {
  blogPostID: 4, title: 'Interview', excerpt: 'We sat down', imageUrl: null, authorName: 'Spence', publishedAt: '2026-11-30T12:00:00Z',
  content: '{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"We sat down"}]}]}',
};

describe('BlogPostComponent', () => {
  let fixture: ComponentFixture<BlogPostComponent>;
  let http: HttpTestingController;
  const writer = signal(false);
  const element = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    writer.set(false);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: AccountService, useValue: { personID: signal(null), isBlogWriter: writer, isLoggedIn: signal(false) } },
      ],
    });
    fixture = TestBed.createComponent(BlogPostComponent);
    fixture.componentRef.setInput('blogPostID', '4');
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  // A published post asks for its comments too
  afterEach(() => {
    http.match(request => request.url.endsWith('/comments')).forEach(request => request.flush([]));
    http.verify();
  });

  it('shows the post and titles the page after it', async () => {
    http.expectOne('/api/blog/posts/4').flush(post);
    await fixture.whenStable();

    expect(element().querySelector('h1')!.textContent).toContain('Interview');
    expect(element().querySelector('app-blog-content')!.textContent).toContain('We sat down');
    expect(element().querySelector('a[href="/blog/4/edit"]')).toBeNull();
    expect(TestBed.inject(Title).getTitle()).toBe('Interview · Play Grifball');
  });

  it('marks a draft, and offers writers to edit', async () => {
    writer.set(true);
    http.expectOne('/api/blog/posts/4').flush({ ...post, publishedAt: null, authorName: null });
    await fixture.whenStable();

    expect(element().textContent).toContain('Draft');
    expect(element().querySelector('a[href="/blog/4/edit"]')).not.toBeNull();
  });

  it('says there is no such post', async () => {
    http.expectOne('/api/blog/posts/4').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(element().textContent).toContain('There is no such post.');
  });

  it('says when the post failed to load', async () => {
    http.expectOne('/api/blog/posts/4').flush(null, { status: 500, statusText: 'Server error' });
    await fixture.whenStable();

    expect(element().textContent).toContain('Failed to load the post');
  });

  it('describes a post without an excerpt by its title alone', async () => {
    http.expectOne('/api/blog/posts/4').flush({ ...post, excerpt: '' });
    await fixture.whenStable();

    expect(TestBed.inject(Title).getTitle()).toBe('Interview · Play Grifball');
    expect(document.head.querySelector('meta[name="description"]')?.getAttribute('content')).not.toBe('');
  });
});

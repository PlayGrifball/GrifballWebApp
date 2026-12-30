import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, input, numberAttribute, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import type { BlogPostDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { BlogCommentsComponent } from '../blogComments/blogComments.component';
import { BlogPostComponent } from './blogPost.component';

/** The comments, which have a spec of their own: not asked for here. */
@Component({ selector: 'app-blog-comments', template: '' })
class NoComments {
  readonly blogPostID = input.required<number, unknown>({ transform: numberAttribute });
}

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
    TestBed.overrideComponent(BlogPostComponent, { remove: { imports: [BlogCommentsComponent] }, add: { imports: [NoComments] } });
    fixture = TestBed.createComponent(BlogPostComponent);
    fixture.componentRef.setInput('blogPostID', '4');
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('shows the post and titles the page after it', async () => {
    http.expectOne('/api/blog/posts/4').flush(post);
    await fixture.whenStable();

    expect(element().querySelector('h1')!.textContent).toContain('Interview');
    expect(element().querySelector('app-rich-text-content')!.textContent).toContain('We sat down');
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

  it('shows the comments of a published post', async () => {
    http.expectOne('/api/blog/posts/4').flush(post);
    await fixture.whenStable();
    expect(element().querySelector('app-blog-comments')).not.toBeNull();
  });

  it('shows no comments on a draft', async () => {
    http.expectOne('/api/blog/posts/4').flush({ ...post, publishedAt: null });
    await fixture.whenStable();
    expect(element().querySelector('app-blog-comments')).toBeNull();
  });
});

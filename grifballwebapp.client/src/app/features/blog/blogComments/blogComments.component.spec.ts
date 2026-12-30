import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { BlogCommentDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { BlogCommentsComponent } from './blogComments.component';
import { visit } from '@core/auth/signIn.testing';

const mine: BlogCommentDto = { blogCommentID: 1, body: 'Great read\nTwo lines', authorName: 'Sarge', authorUserID: 7, createdAt: '2026-12-01T10:00:00Z', canDelete: true };
const theirs: BlogCommentDto = { blogCommentID: 2, body: 'Agreed', authorName: null, authorUserID: null, createdAt: '2026-12-01T11:00:00Z', canDelete: false };

describe('BlogCommentsComponent', () => {
  let fixture: ComponentFixture<BlogCommentsComponent>;
  let component: BlogCommentsComponent;
  let http: HttpTestingController;
  const signedIn = signal(true);
  const personID = signal<number | null>(7);
  const element = () => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    signedIn.set(true);
    personID.set(7);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AccountService, useValue: { isLoggedIn: signedIn, personID } }],
    });
    fixture = TestBed.createComponent(BlogCommentsComponent);
    fixture.componentRef.setInput('blogPostID', '4');
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function load(comments: BlogCommentDto[]): Promise<void> {
    http.expectOne('/api/blog/posts/4/comments').flush(comments);
    await fixture.whenStable();
  }

  it('shows a skeleton, then each comment with its writer, a former player by that name', async () => {
    expect(element().querySelector('app-skeleton')).not.toBeNull();

    await load([mine, theirs]);

    const articles = element().querySelectorAll('article');
    expect(articles).toHaveSize(2);
    expect(articles[0].querySelector('a')!.getAttribute('href')).toBe('/profile/7');
    expect(articles[0].querySelector('.body')!.textContent).toBe('Great read\nTwo lines');
    expect(articles[1].textContent).toContain('Former player');
    expect(articles[0].querySelector('button')).not.toBeNull();
    expect(articles[1].querySelector('button')).toBeNull();
  });

  it('says when there are none, and when they failed to load', async () => {
    await load([]);
    expect(element().textContent).toContain('No comments yet.');

    personID.set(8);
    TestBed.tick();
    http.expectOne('/api/blog/posts/4/comments').flush(null, { status: 500, statusText: 'Server error' });
    await fixture.whenStable();
    expect(element().textContent).toContain('Failed to load the comments');
  });

  it('posts a comment, clears the form and reads them again', async () => {
    await load([]);
    component.body.setValue('  Nice one  ');

    component.post();
    const request = http.expectOne('/api/blog/posts/4/comments');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ body: 'Nice one' });
    request.flush(mine);

    expect(component.body.value).toBe('');
    TestBed.tick();
    http.expectOne('/api/blog/posts/4/comments').flush([mine]);
    await fixture.whenStable();
  });

  it('posts nothing for a blank comment, and says why the server refused one', async () => {
    await load([]);
    component.body.setValue('   ');
    component.post();
    http.expectNone('/api/blog/posts/4/comments');

    component.body.setValue('Spam');
    component.post();
    http.expectOne('/api/blog/posts/4/comments').flush({ detail: 'You are commenting too fast: try again in a few minutes.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();

    expect(element().textContent).toContain('commenting too fast');
    expect(component.body.value).toBe('Spam');
  });

  it('deletes a comment once confirmed, then reads them again', async () => {
    await load([mine]);
    const confirm = spyOn(window, 'confirm').and.returnValues(false, true);

    component.remove(1);
    http.expectNone('/api/blog/comments/1/delete');
    component.remove(1);
    http.expectOne('/api/blog/comments/1/delete').flush(null);

    expect(confirm).toHaveBeenCalledTimes(2);
    TestBed.tick();
    http.expectOne('/api/blog/posts/4/comments').flush([]);
    await fixture.whenStable();
  });

  it('asks a visitor to sign in instead of showing the form', async () => {
    signedIn.set(false);
    await load([]);

    expect(element().querySelector('textarea')).toBeNull();
    expect(element().querySelector('a[href="/login"]')).not.toBeNull();
  });

  it('sends the visitor back to the post after signing in', async () => {
    signedIn.set(false);
    await load([]);
    await visit('/blog/4');
    fixture.detectChanges();

    expect(element().querySelector('a[href="/login?followUp=%2Fblog%2F4"]')).not.toBeNull();
  });
});

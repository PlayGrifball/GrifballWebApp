import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import type { BlogPostDto } from '@api/models';
import { BlogEditorComponent } from './blogEditor.component';

const content = '{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}';
const draft: BlogPostDto = { blogPostID: 4, title: 'News', excerpt: 'Hi', authorName: null, publishedAt: null, content };
const published: BlogPostDto = { ...draft, publishedAt: '2026-12-01T12:00:00Z' };

describe('BlogEditorComponent', () => {
  let fixture: ComponentFixture<BlogEditorComponent>;
  let component: BlogEditorComponent;
  let http: HttpTestingController;
  let navigate: jasmine.Spy;
  const element = () => fixture.nativeElement as HTMLElement;
  const buttons = () => Array.from(element().querySelectorAll('.hud-actions button, .hud-actions a'), b => b.textContent!.trim());

  function create(blogPostID?: string): void {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    fixture = TestBed.createComponent(BlogEditorComponent);
    if (blogPostID)
      fixture.componentRef.setInput('blogPostID', blogPostID);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture.detectChanges();
  }

  async function load(post: BlogPostDto): Promise<void> {
    create('4');
    http.expectOne('/api/blog/posts/4').flush(post);
    await fixture.whenStable();
  }

  afterEach(() => http.verify());

  it('starts a new post empty, and saving it opens its edit page', async () => {
    create();
    await fixture.whenStable();
    expect(buttons()).toEqual(['Publish', 'Save draft']);
    expect(component.unsaved()).toBeFalse();

    component.title.setValue('News');
    component.contentChanged(content);
    component.save();
    const request = http.expectOne('/api/blog/posts');
    expect(request.request.body).toEqual({ title: 'News', content });
    request.flush(draft);

    expect(component.unsaved()).toBeFalse();
    expect(navigate).toHaveBeenCalledOnceWith(['/blog', 4, 'edit'], { replaceUrl: true });
  });

  it('saves then publishes a new post, and shows it', async () => {
    create();
    await fixture.whenStable();

    component.publish();
    http.expectOne('/api/blog/posts').flush(draft);
    http.expectOne('/api/blog/posts/4/publish').flush(published);

    expect(navigate).toHaveBeenCalledOnceWith(['/blog', 4]);
  });

  it("edits a post from what it holds, keeping its text when only the title changes", async () => {
    await load(published);
    expect(component.title.value).toBe('News');
    expect(element().querySelector('.ProseMirror')!.textContent).toBe('Hi');
    expect(buttons()).toEqual(['Save changes', 'View', 'Unpublish', 'Delete']);

    component.title.setValue('Changed');
    component.save();
    const request = http.expectOne('/api/blog/posts/4');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ title: 'Changed', content });
    request.flush({ ...published, title: 'Changed' });

    expect(component.title.value).toBe('Changed');
    expect(component.unsaved()).toBeFalse();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('stays unsaved for a change made while saving', async () => {
    await load(draft);
    component.title.setValue('One');
    component.save();
    component.title.setValue('Two');

    http.expectOne('/api/blog/posts/4').flush({ ...draft, title: 'One' });

    expect(component.unsaved()).toBeTrue();
    expect(component.title.value).toBe('Two');
  });

  it('unpublishes a post', async () => {
    await load(published);

    component.unpublish(published);
    http.expectOne('/api/blog/posts/4/unpublish').flush(draft);
    await fixture.whenStable();

    expect(buttons()).toEqual(['Publish', 'Save draft', 'Delete']);
  });

  it("shows why the server refused", async () => {
    await load(draft);
    component.title.setValue('');

    component.save();
    http.expectOne('/api/blog/posts/4').flush({ detail: 'A post needs a title.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();

    expect(element().textContent).toContain('A post needs a title.');
    expect(component.unsaved()).toBeTrue();
  });

  it('deletes a post once confirmed', async () => {
    await load(draft);
    const confirm = spyOn(window, 'confirm').and.returnValues(false, true);

    component.delete(draft);
    http.expectNone('/api/blog/posts/4/delete');
    component.delete(draft);
    http.expectOne('/api/blog/posts/4/delete').flush(null);

    expect(confirm).toHaveBeenCalledTimes(2);
    expect(navigate).toHaveBeenCalledOnceWith(['/blog']);
  });

  it('asks before leaving unsaved writing', async () => {
    await load(draft);
    const confirm = spyOn(window, 'confirm').and.returnValue(false);
    const clean = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(clean);
    expect(component.canLeave()).toBeTrue();

    component.title.setValue('Changed');
    const dirty = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(dirty);

    expect(clean.defaultPrevented).toBeFalse();
    expect(dirty.defaultPrevented).toBeTrue();
    expect(component.canLeave()).toBeFalse();
    expect(confirm).toHaveBeenCalledTimes(1);
  });

  it("uploads an editor's image", async () => {
    await load(draft);
    let url = '';

    component.uploadImage(new File(['x'], 'a.png', { type: 'image/png' })).subscribe(answer => url = answer);
    const request = http.expectOne('/api/blog/images');
    expect(request.request.body instanceof FormData).toBeTrue();
    request.flush({ blogImageID: 2, url: '/api/blog/images/2' });

    expect(url).toBe('/api/blog/images/2');
  });

  it('says there is no such post', async () => {
    create('4');
    http.expectOne('/api/blog/posts/4').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(element().textContent).toContain('There is no such post.');
  });
});

import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BlogEditorStore } from './blogEditor.store';

describe('BlogEditorStore', () => {
  let store: BlogEditorStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [BlogEditorStore, provideHttpClient(), provideHttpClientTesting()] });
    store = TestBed.inject(BlogEditorStore);
    store.blogPostID.use(signal(undefined));
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  for (const [published, path, failure] of [[true, 'publish', 'Failed to publish the post'], [false, 'unpublish', 'Failed to unpublish the post']] as const)
    it(`is busy while it asks to ${path}, and says when that failed`, () => {
      store.setPublished(3, published);
      expect(store.busy()).toBeTrue();

      http.expectOne(`/api/blog/posts/3/${path}`).flush(null, { status: 500, statusText: 'Server error' });

      expect(store.busy()).toBeFalse();
      expect(store.error()).toBe(failure);
    });

  it('says when a delete failed', () => {
    const done = jasmine.createSpy('done');

    store.delete(3, done);
    http.expectOne('/api/blog/posts/3/delete').flush(null, { status: 500, statusText: 'Server error' });

    expect(done).not.toHaveBeenCalled();
    expect(store.error()).toBe('Failed to delete the post');
  });
});

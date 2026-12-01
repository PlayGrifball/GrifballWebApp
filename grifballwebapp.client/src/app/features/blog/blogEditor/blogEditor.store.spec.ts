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

  it('is busy while it unpublishes, and says when that failed', () => {
    store.unpublish(3);
    expect(store.busy()).toBeTrue();

    http.expectOne('/api/blog/posts/3/unpublish').flush(null, { status: 500, statusText: 'Server error' });

    expect(store.busy()).toBeFalse();
    expect(store.error()).toBe('Failed to unpublish the post');
  });

  for (const [step, failure] of [['save', 'Failed to save the post'], ['publish', 'Failed to publish the post']] as const)
    it(`says when the ${step} of publishing failed`, () => {
      const done = jasmine.createSpy('done');
      store.save({ title: 'News', content: '{}' }, true, () => undefined, done);
      const create = http.expectOne('/api/blog/posts');
      if (step === 'save')
        create.flush(null, { status: 500, statusText: 'Server error' });
      else {
        create.flush({ blogPostID: 3 });
        http.expectOne('/api/blog/posts/3/publish').flush(null, { status: 500, statusText: 'Server error' });
      }

      expect(done).not.toHaveBeenCalled();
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

import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { BlogPostDto, SaveBlogPostRequest } from '@api/models';
import { BlogService } from '@api/services/blog.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { finalize, map, Observable } from 'rxjs';

/** A post being written: loading it, saving, publishing and deleting it. One per page (the component provides it). */
@Injectable()
export class BlogEditorStore {
  private readonly api = inject(BlogService);
  private readonly log = inject(AppLog);

  /** The post being edited: the component's input; undefined for a new one. */
  readonly blogPostID = new StoreInput<number | undefined>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.blogPostID.value(),
    stream: ({ params }) => this.api.getBlogPost({ blogPostID: params }).pipe(nullWhenNotFound()),
  }), null);
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;
  readonly missing = computed(() => this.loaded.resolved() && this.loaded.value() === null);
  /** The post as the server has it; null for a new one until it is saved. */
  readonly post = this.loaded.value;

  private readonly _busy = signal(false);
  /** A change is on its way. */
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal('');
  /** Why the last change failed. */
  readonly error = this._error.asReadonly();

  /** Saves a new post, or the one being edited; `done` gets it as saved. */
  save(request: SaveBlogPostRequest, done: (post: BlogPostDto) => void): void {
    const blogPostID = this.blogPostID.value();
    const saving = blogPostID === undefined
      ? this.api.createBlogPost({ body: request })
      : this.api.editBlogPost({ blogPostID, body: request });
    this.change(saving, 'Failed to save the post', post => {
      if (blogPostID !== undefined)
        this.loaded.set(post);
      done(post);
    });
  }

  /** Publishes the post, or takes it back to a draft; `done` runs once it is. */
  setPublished(blogPostID: number, published: boolean, done?: () => void): void {
    const changing = published ? this.api.publishBlogPost({ blogPostID }) : this.api.unpublishBlogPost({ blogPostID });
    this.change(changing, published ? 'Failed to publish the post' : 'Failed to unpublish the post', post => {
      if (this.blogPostID.value() !== undefined)
        this.loaded.set(post);
      done?.();
    });
  }

  delete(blogPostID: number, done: () => void): void {
    this.change(this.api.deleteBlogPost({ blogPostID }), 'Failed to delete the post', done);
  }

  /** Uploads an image and answers where it is read from. */
  readonly uploadImage = (image: File): Observable<string> =>
    this.api.uploadBlogImage({ body: { image } }).pipe(map(uploaded => uploaded.url));

  private change<T>(call: Observable<T>, failure: string, done: (answer: T) => void): void {
    this._busy.set(true);
    this._error.set('');
    call.pipe(finalize(() => this._busy.set(false))).subscribe({
      next: done,
      error: (error: HttpErrorResponse) => {
        this._error.set(errorText(error, failure));
        this.log.error(failure, error);
      },
    });
  }
}

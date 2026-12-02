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
import { concatMap, finalize, map, Observable, of, tap } from 'rxjs';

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
  /** The post a new one became with its first save: every save after it is to that post. */
  private readonly created = signal<BlogPostDto | null>(null);
  /** The post as the server has it; null for a new one until it is saved. */
  readonly post = computed(() => this.blogPostID.value() === undefined ? this.created() : this.loaded.value());

  private readonly _busy = signal(false);
  /** A change is on its way. */
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal('');
  /** Why the last change failed. */
  readonly error = this._error.asReadonly();

  /**
   * Saves a new post, or the one being edited, then publishes it if asked to: busy until all of it is done. `saved` gets
   * the post once its text is saved, `done` once everything is.
   */
  save(request: SaveBlogPostRequest, publish: boolean, saved: () => void, done: (post: BlogPostDto) => void): void {
    const blogPostID = this.blogPostID.value() ?? this.created()?.blogPostID;
    const saving = blogPostID === undefined
      ? this.api.createBlogPost({ body: request })
      : this.api.editBlogPost({ blogPostID, body: request });
    let failure = 'Failed to save the post';
    const all = saving.pipe(
      tap(post => {
        this.keep(post);
        saved();
      }),
      concatMap(post => {
        if (!publish)
          return of(post);
        failure = 'Failed to publish the post';
        return this.api.publishBlogPost({ blogPostID: post.blogPostID }).pipe(tap(published => this.keep(published)));
      }),
    );
    this.change(all, () => failure, done);
  }

  /** Takes the post back to a draft. */
  unpublish(blogPostID: number): void {
    this.change(this.api.unpublishBlogPost({ blogPostID }), () => 'Failed to unpublish the post', post => this.keep(post));
  }

  delete(blogPostID: number, done: () => void): void {
    this.change(this.api.deleteBlogPost({ blogPostID }), () => 'Failed to delete the post', done);
  }

  /** Uploads an image and answers where it is read from. */
  readonly uploadImage = (image: File): Observable<string> =>
    this.api.uploadBlogImage({ body: { image } }).pipe(map(uploaded => uploaded.url));

  /** The server's answer is the post as it is now, if it is still the one shown. */
  private keep(post: BlogPostDto): void {
    const shown = this.blogPostID.value();
    if (shown === undefined)
      this.created.set(post);
    else if (shown === post.blogPostID)
      this.loaded.set(post);
  }

  private change<T>(call: Observable<T>, failure: () => string, done: (answer: T) => void): void {
    this._busy.set(true);
    this._error.set('');
    call.pipe(finalize(() => this._busy.set(false))).subscribe({
      next: done,
      error: (error: HttpErrorResponse) => {
        this._error.set(errorText(error, failure()));
        this.log.error(failure(), error);
      },
    });
  }
}

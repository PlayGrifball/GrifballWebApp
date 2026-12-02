import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { BlogCommentDto } from '@api/models';
import { BlogService } from '@api/services/blog.service';
import { AccountService } from '@core/auth/account.service';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { finalize, Observable } from 'rxjs';

/** A post's comments: reading, writing and deleting them. One per post shown (the component provides it). */
@Injectable()
export class BlogCommentsStore {
  private readonly api = inject(BlogService);
  private readonly account = inject(AccountService);
  private readonly log = inject(AppLog);

  readonly blogPostID = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    // Who is signed in decides which comments they may delete: another account reads them again
    params: () => {
      const blogPostID = this.blogPostID.value();
      return blogPostID === undefined ? undefined : { blogPostID, viewer: this.account.personID() };
    },
    stream: ({ params }) => this.api.getBlogComments({ blogPostID: params.blogPostID }),
  }), [] as BlogCommentDto[]);

  readonly comments = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;

  private readonly _busy = signal(false);
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal('');
  /** Why the last comment or deletion failed. */
  readonly error = this._error.asReadonly();

  /** Adds the signed-in user's comment, then reads them all again; `done` runs once it is in. */
  add(body: string, done: () => void): void {
    const blogPostID = this.blogPostID.value()!;
    this.change(this.api.writeBlogComment({ blogPostID, body: { body } }), 'Failed to post the comment', () => {
      this.loaded.reload();
      done();
    });
  }

  remove(blogCommentID: number): void {
    this.change(this.api.deleteBlogComment({ blogCommentID }), 'Failed to delete the comment', () => this.loaded.reload());
  }

  private change<T>(call: Observable<T>, failure: string, done: () => void): void {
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

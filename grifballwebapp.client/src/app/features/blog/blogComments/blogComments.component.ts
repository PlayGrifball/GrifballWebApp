import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, input, numberAttribute } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { BlogCommentsStore } from './blogComments.store';
import { SignInLink } from '@core/auth/signIn';

/** The longest a comment can be (BlogComment.BodyMaxLength). */
export const MAX_COMMENT_LENGTH = 2000;

/** What readers say about a published post, and a form to say it for those signed in. */
@Component({
  selector: 'app-blog-comments',
  imports: [DatePipe, ReactiveFormsModule, RouterLink, MatButtonModule, SkeletonComponent],
  templateUrl: './blogComments.component.html',
  styleUrl: './blogComments.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [BlogCommentsStore],
})
export class BlogCommentsComponent {
  private readonly store = inject(BlogCommentsStore);

  readonly blogPostID = input.required<number, unknown>({ transform: numberAttribute });

  readonly signedIn = inject(AccountService).isLoggedIn;
  protected readonly signIn = inject(SignInLink);
  readonly comments = this.store.comments;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly busy = this.store.busy;
  readonly error = this.store.error;
  readonly maxLength = MAX_COMMENT_LENGTH;

  readonly body = new FormControl('', { nonNullable: true });

  constructor() {
    this.store.blogPostID.use(this.blogPostID);
  }

  post(): void {
    const text = this.body.value.trim();
    if (text)
      this.store.add(text, () => this.body.setValue(''));
  }

  remove(blogCommentID: number): void {
    if (window.confirm('Delete this comment?'))
      this.store.remove(blogCommentID);
  }
}

import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, input, numberAttribute } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { describePage } from '@shared/pageMeta';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { BlogCommentsComponent } from '../blogComments/blogComments.component';
import { RichTextContentComponent } from '@shared/richText/richTextContent/richTextContent.component';
import { BlogPostStore } from './blogPost.store';

@Component({
  selector: 'app-blog-post',
  imports: [DatePipe, RouterLink, MatButtonModule, SkeletonComponent, RichTextContentComponent, BlogCommentsComponent],
  templateUrl: './blogPost.component.html',
  styleUrl: './blogPost.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [BlogPostStore],
})
export class BlogPostComponent {
  private readonly store = inject(BlogPostStore);
  private readonly account = inject(AccountService);

  readonly blogPostID = input.required<number, unknown>({ transform: numberAttribute });

  readonly post = this.store.post;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly missing = this.store.missing;
  /** The blog's writers: the Writer role, commissioners and sysadmins. */
  readonly canWrite = this.account.isBlogWriter;

  constructor() {
    this.store.blogPostID.use(this.blogPostID);
    describePage(() => {
      const post = this.post();
      return post ? { title: post.title, description: post.excerpt || undefined, image: post.imageUrl ?? undefined } : null;
    });
  }
}

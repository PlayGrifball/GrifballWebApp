import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { BlogPostSummaryDto } from '@api/models';
import { BlogService } from '@api/services/blog.service';
import { AccountService } from '@core/auth/account.service';
import { resourceView } from '@shared/resourceView';

/** The blog's posts. One per page (the component provides it). */
@Injectable()
export class BlogListStore {
  private readonly api = inject(BlogService);
  private readonly account = inject(AccountService);

  private readonly loaded = resourceView(rxResource({
    // Who is signed in decides whether the drafts come too: another account loads the list again
    params: () => ({ viewer: this.account.personID() }),
    stream: () => this.api.getBlogPosts(),
  }), [] as BlogPostSummaryDto[]);

  readonly posts = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;
}

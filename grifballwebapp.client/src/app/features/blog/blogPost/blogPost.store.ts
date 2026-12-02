import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { BlogService } from '@api/services/blog.service';
import { AccountService } from '@core/auth/account.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** One blog post. One per page (the component provides it). */
@Injectable()
export class BlogPostStore {
  private readonly api = inject(BlogService);
  private readonly account = inject(AccountService);

  /** The post: the component's input. */
  readonly blogPostID = new StoreInput<number>();

  private readonly shown = computed(() => {
    const blogPostID = this.blogPostID.value();
    // Who is signed in decides whether a draft can be read
    return blogPostID === undefined ? undefined : { blogPostID, viewer: this.account.personID() };
  });

  private readonly loaded = resourceView(rxResource({
    params: () => this.shown(),
    stream: ({ params }) => this.api.getBlogPost({ blogPostID: params.blogPostID }).pipe(nullWhenNotFound()),
  }), null);

  readonly post = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;
  /** The server answered that there is no such post (for this visitor). */
  readonly missing = computed(() => this.loaded.resolved() && this.loaded.value() === null);
}
